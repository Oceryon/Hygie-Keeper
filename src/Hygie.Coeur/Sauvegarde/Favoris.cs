using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Supervision;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Sauvegarde;

/// <summary>Un site, ou un dossier de sites.</summary>
/// <param name="Adresse">Nulle pour un dossier.</param>
public sealed record Favori(string Nom, string? Adresse, IReadOnlyList<Favori> Dedans)
{
    public int Sites => Adresse is null ? Dedans.Sum(f => f.Sites) : 1;
}

/// <param name="Profil">Le nom que l'utilisateur lui a donné ; vide s'il n'y en a qu'un.</param>
/// <param name="Date">Quand le navigateur les a écrits.</param>
public sealed record FavorisNavigateur(string Navigateur, string Profil, DateTime Date, IReadOnlyList<Favori> Racines)
{
    public int Sites => Racines.Sum(r => r.Sites);
    public string Titre => Profil.Length == 0 ? Navigateur : $"{Navigateur} - {Profil}";
    public override string ToString() => $"{Titre} : {Mots.Nombre(Sites, "favori")}";
}

/// <param name="Titre">« Chrome - Perso ».</param>
public sealed record FavorisSauves(string Titre, DateTime Date, string Fichier);

/// <summary>
/// Les favoris des navigateurs, copiés avec la sauvegarde dans le format que tous savent reprendre : une page web, qui
/// s'ouvre aussi sans eux. Hygie lit leurs fichiers et n'y écrit jamais ; ni mot de passe, ni historique.
/// </summary>
public static class Favoris
{
    public const string Dossier = "Favoris des navigateurs";

    /// <summary>Exemplaires gardés par navigateur : des favoris vidés par erreur ne doivent pas chasser les bons dès le lendemain.</summary>
    internal const int Gardes = 12;
    private const long TailleMaximale = 60L << 20;
    private const int Profondeur = 40;

    public static IReadOnlyList<FavorisNavigateur> Lister() => Lister(Releves.Chromium(), Releves.ProfilsFirefox);

    internal static IReadOnlyList<FavorisNavigateur> Lister(IEnumerable<(string Navigateur, string Profils)> chromium, string firefox)
    {
        var tous = new List<(string Navigateur, string Profil, DateTime Date, IReadOnlyList<Favori> Racines)>();
        foreach (var (navigateur, racine) in chromium.Where(c => Directory.Exists(c.Profils)))
            foreach (var profil in Directory.GetDirectories(racine))
                Essayer(navigateur, Path.Combine(profil, "Bookmarks"), f => (NomDuProfil(profil), DeChromium(Releves.Partage(f))));
        foreach (var profil in Directory.Exists(firefox) ? Directory.GetDirectories(firefox) : [])
            // Firefox garde ses favoris avec son historique ; il en fait chaque jour une copie à part, sans lui.
            if (Path.Combine(profil, "bookmarkbackups") is var copies && Directory.Exists(copies) && new DirectoryInfo(copies).GetFiles("bookmarks-*.jsonlz4").MaxBy(f => f.LastWriteTimeUtc) is { } copie)
                Essayer("Firefox", copie.FullName, f => (Path.GetFileName(profil).Split('.', 2)[^1], DeFirefox(File.ReadAllBytes(f))));
        // Le nom du profil ne sert qu'à distinguer : seul, il ne dirait rien.
        return tous.GroupBy(t => t.Navigateur).SelectMany(g => g.Select(t => new FavorisNavigateur(t.Navigateur, g.Count() == 1 ? "" : t.Profil, t.Date, t.Racines))).ToList();

        void Essayer(string navigateur, string fichier, Func<string, (string Profil, IReadOnlyList<Favori> Racines)> lire)
        {
            try
            {
                if (new FileInfo(fichier) is not { Exists: true, Length: > 0 and <= TailleMaximale } f)
                    return;
                var (profil, racines) = lire(fichier);
                if (racines.Any(r => r.Sites > 0))
                    tous.Add((navigateur, profil, f.LastWriteTime, racines));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or InvalidOperationException or KeyNotFoundException) { Suivi.NoterErreur($"favoris ({navigateur})", e); }
        }
    }

    /// <summary>« Default », « Profile 1 » ne disent rien : le nom affiché en haut du navigateur est dans ses réglages.</summary>
    private static string NomDuProfil(string profil)
    {
        try
        {
            using var json = JsonDocument.Parse(Releves.Partage(Path.Combine(profil, "Preferences")));
            if (json.RootElement.TryGetProperty("profile", out var p) && p.TryGetProperty("name", out var nom) && nom.GetString() is { Length: > 0 } dit)
                return dit;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { }
        return Path.GetFileName(profil);
    }

    internal static IReadOnlyList<Favori> DeChromium(string texte)
    {
        using var json = JsonDocument.Parse(texte);
        return json.RootElement.GetProperty("roots").EnumerateObject().Where(r => r.Value.ValueKind == JsonValueKind.Object).Select(r => Un(r.Value, "name", "url", "children", 0)).OfType<Favori>().Where(f => f.Sites > 0).ToList();
    }

    /// <summary>« mozLz40 », la taille une fois déplié, puis un seul bloc LZ4.</summary>
    internal static IReadOnlyList<Favori> DeFirefox(byte[] octets)
    {
        if (!octets.AsSpan().StartsWith("mozLz40\0"u8) || octets.Length < 12)
            throw new InvalidDataException("Cette copie de favoris n'est pas dans la forme attendue.");
        using var json = JsonDocument.Parse(Deplier(octets.AsSpan(12), BinaryPrimitives.ReadUInt32LittleEndian(octets.AsSpan(8))));
        return json.RootElement.TryGetProperty("children", out var racines) ? racines.EnumerateArray().Select(r => Un(r, "title", "uri", "children", 0)).OfType<Favori>().Where(f => f.Sites > 0).Select(f => f with { Nom = NomFirefox(f.Nom) }).ToList() : [];
    }

    private static string NomFirefox(string nom) => nom switch { "menu" => "Menu des marque-pages", "toolbar" => "Barre personnelle", "unfiled" => "Autres marque-pages", "mobile" => "Marque-pages du téléphone", _ => nom };

    private static Favori? Un(JsonElement e, string nom, string adresse, string dedans, int niveau)
    {
        if (e.ValueKind != JsonValueKind.Object || niveau > Profondeur)
            return null;
        string? Texte(string cle) => e.TryGetProperty(cle, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        if (Texte(adresse) is { Length: > 0 } a)
            // « place: » est une recherche de Firefox, « javascript: » un petit programme : aucun n'est un site.
            return Uri.TryCreate(a, UriKind.Absolute, out var lien) && lien.Scheme is "http" or "https" or "ftp" or "file" or "mailto" ? new(Texte(nom) is { Length: > 0 } n ? n : a, a, []) : null;
        return e.TryGetProperty(dedans, out var enfants) && enfants.ValueKind == JsonValueKind.Array
            ? new(Texte(nom) ?? "", null, enfants.EnumerateArray().Select(x => Un(x, nom, adresse, dedans, niveau + 1)).OfType<Favori>().Where(f => f.Sites > 0).ToList()) : null;
    }

    /// <summary>Un bloc LZ4 : des octets tels quels, puis « recopie tant d'octets d'il y a tant ». Rien d'autre à connaître du format.</summary>
    internal static byte[] Deplier(ReadOnlySpan<byte> bloc, uint taille)
    {
        if (taille > TailleMaximale * 4)
            throw new InvalidDataException("La taille annoncée est démesurée.");
        var sortie = new byte[taille];
        int i = 0, o = 0;
        while (i < bloc.Length)
        {
            byte jeton = bloc[i++];
            int tels = Longueur(jeton >> 4, bloc, ref i);
            if (tels > bloc.Length - i || tels > sortie.Length - o)
                throw new InvalidDataException("La copie de favoris est abîmée.");
            bloc.Slice(i, tels).CopyTo(sortie.AsSpan(o));
            (i, o) = (i + tels, o + tels);
            if (i == bloc.Length)
                break;
            if (bloc.Length - i < 2)
                throw new InvalidDataException("La copie de favoris est coupée.");
            int recul = bloc[i] | bloc[i + 1] << 8;
            i += 2;
            int repris = Longueur(jeton & 15, bloc, ref i) + 4;
            if (recul == 0 || recul > o || repris > sortie.Length - o)
                throw new InvalidDataException("La copie de favoris est abîmée.");
            // Octet par octet : la partie recopiée peut commencer dans ce qu'on est en train d'écrire.
            for (int k = 0; k < repris; k++, o++)
                sortie[o] = sortie[o - recul];
        }
        return o == sortie.Length ? sortie : throw new InvalidDataException("La copie de favoris est coupée.");
    }

    private static int Longueur(int debut, ReadOnlySpan<byte> bloc, ref int i)
    {
        int n = debut;
        if (debut == 15)
            while (true)
            {
                if (i >= bloc.Length || n > int.MaxValue - 255)
                    throw new InvalidDataException("La copie de favoris est coupée.");
                byte b = bloc[i++];
                n += b;
                if (b != 255)
                    break;
            }
        return n;
    }

    // --- Écrire ---

    /// <summary>Le format d'échange que tous les navigateurs importent, hérité de Netscape.</summary>
    internal static string EnPage(FavorisNavigateur f)
    {
        var page = new StringBuilder("<!DOCTYPE NETSCAPE-Bookmark-file-1>\n<META HTTP-EQUIV=\"Content-Type\" CONTENT=\"text/html; charset=UTF-8\">\n");
        page.Append(CultureInfo.InvariantCulture, $"<TITLE>{WebUtility.HtmlEncode(f.Titre)}</TITLE>\n<H1>{WebUtility.HtmlEncode(f.Titre)}</H1>\n<DL><p>\n");
        foreach (var r in f.Racines)
            Ligne(page, r, 1);
        return page.Append("</DL><p>\n").ToString();
    }

    private static void Ligne(StringBuilder page, Favori f, int niveau)
    {
        var retrait = new string(' ', niveau * 4);
        if (f.Adresse is { } adresse)
        {
            page.Append(CultureInfo.InvariantCulture, $"{retrait}<DT><A HREF=\"{WebUtility.HtmlEncode(adresse)}\">{WebUtility.HtmlEncode(f.Nom)}</A>\n");
            return;
        }
        page.Append(CultureInfo.InvariantCulture, $"{retrait}<DT><H3>{WebUtility.HtmlEncode(f.Nom)}</H3>\n{retrait}<DL><p>\n");
        foreach (var d in f.Dedans)
            Ligne(page, d, niveau + 1);
        page.Append(CultureInfo.InvariantCulture, $"{retrait}</DL><p>\n");
    }

    /// <summary>Un fichier par navigateur, dans ce dossier. Rend leur nombre.</summary>
    /// <exception cref="IOException">Dossier plein ou protégé.</exception>
    public static int Exporter(IReadOnlyList<FavorisNavigateur> tous, string dossier, DateTime maintenant)
    {
        using var tenu = DossierTenu.Creer(dossier);
        foreach (var f in tous)
            DossierDonnees.Ecrire(Path.Combine(dossier, NomDeFichier(f, maintenant)), EnPage(f));
        return tous.Count;
    }

    private static string NomDeFichier(FavorisNavigateur f, DateTime jour) => $"{PapiersPc.NomDeDossier(f.Titre)} {jour:yyyy-MM-dd}.html";

    /// <summary>À la fin d'une sauvegarde : écrit ceux qui ont changé, et garde les exemplaires d'avant. Un échec attendra demain.</summary>
    public static void TenirAJour(string racine, DateTime maintenant) => TenirAJour(Lister, racine, maintenant);

    internal static void TenirAJour(Func<IReadOnlyList<FavorisNavigateur>> lister, string racine, DateTime maintenant)
    {
        try
        {
            var dossier = Path.Combine(racine, Dossier);
            foreach (var f in lister())
            {
                var deja = Sauves(racine).Where(s => s.Titre == PapiersPc.NomDeDossier(f.Titre)).ToList();
                var page = EnPage(f);
                if (deja.Count > 0 && deja[0].Fichier is var dernier && new FileInfo(dernier).Length == Encoding.UTF8.GetByteCount(page) && File.ReadAllText(dernier) == page)
                    continue;
                using var tenu = DossierTenu.Creer(dossier);
                DossierDonnees.Ecrire(Path.Combine(dossier, NomDeFichier(f, maintenant)), page);
                foreach (var vieux in Sauves(racine).Where(s => s.Titre == PapiersPc.NomDeDossier(f.Titre)).Skip(Gardes))
                    ExplorateurFichiers.SupprimerFichier(vieux.Fichier);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Suivi.NoterErreur("favoris", e); }
    }

    /// <summary>Les favoris de cette sauvegarde, les plus récents d'abord. Un fichier dont le nom ne vient pas d'Hygie n'y paraît pas.</summary>
    public static IReadOnlyList<FavorisSauves> Sauves(string racine)
    {
        var dossier = new DirectoryInfo(Path.Combine(racine, Dossier));
        if (!dossier.Exists || CopieSauvegarde.EstUnLien(dossier))
            return [];
        return dossier.EnumerateFiles("*.html").Where(f => !CopieSauvegarde.EstUnLien(f)).Select(f => (Fichier: f, Nom: Path.GetFileNameWithoutExtension(f.Name)))
            .Where(f => f.Nom.Length > 11 && f.Nom[^11] == ' ' && DateTime.TryParseExact(f.Nom[^10..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            .Select(f => new FavorisSauves(f.Nom[..^11], DateTime.ParseExact(f.Nom[^10..], "yyyy-MM-dd", CultureInfo.InvariantCulture), f.Fichier.FullName)).OrderByDescending(f => f.Date).ThenBy(f => f.Titre, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Copie le dernier exemplaire de chaque navigateur dans Documents. Rend le dossier ; nul s'il n'y en a pas.</summary>
    /// <exception cref="IOException">Le disque ne se lit pas, ou Documents est plein.</exception>
    public static string? Rendre(string racine, string documents)
    {
        var derniers = Sauves(racine).DistinctBy(f => f.Titre).ToList();
        if (derniers.Count == 0)
            return null;
        var dossier = Enumerable.Range(1, 999).Select(i => Path.Combine(documents, i == 1 ? Dossier : $"{Dossier} ({i})")).First(d => !Path.Exists(d));
        using var tenu = DossierTenu.Creer(dossier);
        foreach (var f in derniers)
            using (DossierTenu.Lire(f.Fichier))
                File.Copy(f.Fichier, Path.Combine(dossier, Path.GetFileName(f.Fichier)));
        return dossier;
    }
}
