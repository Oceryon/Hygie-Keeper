using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Espace;

/// <param name="Origine">Le dossier du PC, là où il était.</param>
/// <param name="Volume">Le disque où il est maintenant, par son identifiant : sa lettre change d'un jour à l'autre.</param>
/// <param name="Relatif">Son chemin sur ce disque.</param>
public sealed record DossierMisDeCote(string Origine, string Volume, string Disque, string Relatif, DateTime Date, long Taille, int Fichiers)
{
    public string Nom => Path.GetFileName(Path.TrimEndingDirectorySeparator(Origine));
}

/// <summary>
/// Un gros dossier qu'on n'ouvre plus, copié sur un autre disque, relu et comparé fichier par fichier avant que le PC s'en
/// sépare. Hygie se souvient où il est, et sait le ramener. Elle n'efface rien : l'original part à la Corbeille, si tu le dis.
/// </summary>
public static partial class MisDeCote
{
    public const string SousDossier = "Hygie-Mis-de-cote";
    private const long Marge = 1L << 30;

    /// <summary>Vrai pour Windows, les programmes et leurs données : rien ne part de là, et rien n'y revient.</summary>
    internal static Func<string, bool> DesProgrammes { get; set; } = d => PerimetrePersonnel.DuPc(d).EcarteRacine(d) || PerimetrePersonnel.Donnees.Any(p => Chemins.EstDans(d, p));

    internal static string Carnet { get; set; } = Path.Combine(Produit.Donnees, "mis-de-cote.json");

    /// <summary>Pourquoi ce dossier ne se met pas de côté ; nul s'il peut l'être.</summary>
    public static string? Refus(string dossier)
    {
        if (!Path.IsPathFullyQualified(dossier) || dossier.StartsWith(@"\\", StringComparison.Ordinal) || !Directory.Exists(dossier))
            return "Ce dossier est introuvable sur ce PC.";
        if (Chemins.EmporteUnProtege(dossier))
            return "Windows a besoin de ce dossier à sa place. Choisis un dossier rangé dedans.";
        if (DesProgrammes(dossier))
            return "C'est le dossier d'un programme ou de Windows : déplacé, il ne marcherait plus.";
        return null;
    }

    private const FileAttributes Renvoi = FileAttributes.ReparsePoint | FileAttributes.System | FileAttributes.Hidden;

    /// <summary>Ce qu'il contient, à copier en entier ou pas du tout.</summary>
    /// <param name="deWindows">Laisse de côté les renvois cachés que Windows pose lui-même dans Documents (« My Pictures »), pour de vieux programmes.</param>
    /// <exception cref="IOException">Un lien, un fichier en ligne ou un sous-dossier fermé manquerait à la copie.</exception>
    internal static (IReadOnlyList<FileInfo> Fichiers, IReadOnlyList<string> Dossiers) Inventorier(string dossier, CancellationToken jeton, bool deWindows = false)
    {
        var tout = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false };
        var (fichiers, dossiers) = (new List<FileInfo>(), new List<string>());
        var aVoir = new Stack<DirectoryInfo>([new DirectoryInfo(dossier)]);
        while (aVoir.TryPop(out var d))
        {
            jeton.ThrowIfCancellationRequested();
            if (CopieSauvegarde.EstUnLien(d))
                throw new IOException($"{d.FullName} est un lien vers un autre dossier : Hygie ne sait pas mettre de côté ce qu'il montre.");
            dossiers.Add(d.FullName);
            FileSystemInfo[] contenu;
            try { contenu = d.GetFileSystemInfos("*", tout); }
            catch (UnauthorizedAccessException) { throw new IOException($"Windows ne laisse pas lire {d.FullName} : sa copie serait incomplète."); }
            foreach (var e in contenu)
                if (e is DirectoryInfo s)
                {
                    if (!deWindows || (s.Attributes & Renvoi) != Renvoi)
                        aVoir.Push(s);
                }
                else if (e is FileInfo f)
                    fichiers.Add(CopieSauvegarde.EstUnLien(f) ? throw new IOException($"{f.FullName} est un lien vers un autre fichier.")
                        : CopieSauvegarde.EstEnLigne(f) ? throw new IOException($"{f.FullName} n'est gardé qu'en ligne : fais-le revenir d'abord (Sauvegarde, « En ligne »).") : f);
        }
        return (fichiers, dossiers);
    }

    /// <summary>Copie, relit et compare. L'original n'est pas touché.</summary>
    /// <exception cref="IOException">Plus de place, un fichier refusé, ou une copie qui ne rend pas ce qu'on lui a confié.</exception>
    public static DossierMisDeCote Copier(string dossier, Lecteur disque, DateTime maintenant, IProgress<double>? avance, CancellationToken jeton)
    {
        dossier = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dossier));
        if (Refus(dossier) is { } refus)
            throw new IOException(refus);
        if (Volumes.Identifiant(Path.GetPathRoot(dossier)!) is var ici && string.Equals(ici, disque.Volume, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Ce dossier est déjà sur ce disque.");
        var (fichiers, taille, endroit) = Transporter(dossier, Path.Combine(disque.Racine, SousDossier), Path.GetFileName(dossier), disque.Libre, avance, jeton);
        var mis = new DossierMisDeCote(dossier, disque.Volume, disque.Description, Path.GetRelativePath(disque.Racine, endroit), maintenant, taille, fichiers);
        Ecrire([mis, .. Lire()]);
        Suivi.Noter("mis de côté", $"{fichiers} fichiers, {taille} octets");
        return mis;
    }

    /// <summary>Vrai si l'original est encore, fichier par fichier, ce qui a été copié : on a pu y travailler pendant la copie.</summary>
    public static bool Identique(DossierMisDeCote mis, string lecteur, CancellationToken jeton)
    {
        var copie = Path.Combine(lecteur, mis.Relatif);
        try
        {
            var fichiers = Inventorier(mis.Origine, jeton).Fichiers;
            return fichiers.Count == mis.Fichiers && fichiers.All(f => new FileInfo(Path.Combine(copie, Path.GetRelativePath(mis.Origine, f.FullName))) is { Exists: true } c
                && c.Length == f.Length && (c.LastWriteTimeUtc - f.LastWriteTimeUtc).Duration() <= CopieSauvegarde.Ecart);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// Où il est sur ce disque ; nul s'il n'y est plus. Le carnet est un fichier que n'importe quel programme peut écrire :
    /// il ne mène pas hors du dossier d'Hygie.
    /// </summary>
    public static string? Endroit(DossierMisDeCote mis, string lecteur)
    {
        var (racine, endroit) = (Path.Combine(lecteur, SousDossier), Path.GetFullPath(Path.Combine(lecteur, mis.Relatif)));
        return Chemins.EstDans(endroit, racine) && !Chemins.Egaux(endroit, racine) && Directory.Exists(endroit) ? endroit : null;
    }

    /// <summary>Recopie le dossier sur le PC et dit où il est posé. La copie du disque y reste.</summary>
    public static string Ramener(DossierMisDeCote mis, string lecteur, IProgress<double>? avance, CancellationToken jeton)
    {
        var source = Endroit(mis, lecteur) ?? throw new IOException($"« {mis.Nom} » n'est plus sur {mis.Disque}.");
        var origine = Path.GetFullPath(mis.Origine);
        if (origine.StartsWith(@"\\", StringComparison.Ordinal) || Path.GetDirectoryName(origine) is not { } parent || DesProgrammes(origine))
            throw new IOException("Hygie ne remet rien à cet endroit : copie le dossier toi-même depuis le disque.");
        var (_, _, endroit) = Transporter(source, parent, Path.GetFileName(origine), new DriveInfo(Path.GetPathRoot(origine)!).AvailableFreeSpace, avance, jeton);
        Suivi.Noter("mis de côté", $"ramené, {mis.Taille} octets");
        return endroit;
    }

    /// <param name="deWindows">Les droits d'un dossier que Windows va désigner à la place de l'autre : s'il a changé pendant la copie, elle ne sert à rien.</param>
    internal static (int Fichiers, long Taille, string Endroit) Transporter(string source, string parent, string nom, long libre, IProgress<double>? avance, CancellationToken jeton, DirectorySecurity? deWindows = null)
    {
        var (fichiers, dossiers) = Inventorier(source, jeton, deWindows is not null);
        long taille = fichiers.Sum(f => f.Length), fait = 0;
        if (taille + Marge > libre)
            throw new IOException($"Il faudrait {FormatTaille.Texte(taille)}, et le disque n'a que {FormatTaille.Texte(libre)} de libres.");
        var endroit = Enumerable.Range(1, 99).Select(i => Path.Combine(parent, i == 1 ? nom : $"{nom} ({i})")).FirstOrDefault(d => !Directory.Exists(d) && !File.Exists(d))
            ?? throw new IOException($"Aucun nom libre pour « {nom} » dans {parent}.");
        using var tenu = DossierTenu.Creer(parent);
        RetirerLesMoities(parent, DateTime.Now);
        // Sous un nom provisoire : un dossier coupé au milieu ne doit pas passer pour le bon.
        var provisoire = Path.Combine(parent, $".{Guid.NewGuid():N}{DossierTenu.Partiel}");
        try
        {
            deWindows?.CreateDirectory(provisoire);
            using (var tenus = new DossiersTenus())
            {
                foreach (var d in dossiers)
                    tenus.Tenir(Path.Combine(provisoire, Path.GetRelativePath(source, d)));
                foreach (var f in fichiers)
                {
                    jeton.ThrowIfCancellationRequested();
                    var cible = Path.Combine(provisoire, Path.GetRelativePath(source, f.FullName));
                    tenus.Tenir(Path.GetDirectoryName(cible)!);
                    using var lue = DossierTenu.Lire(f.FullName);
                    File.Copy(f.FullName, cible);
                    if (!Empreinte(f.FullName, jeton).AsSpan().SequenceEqual(Empreinte(cible, jeton)))
                        throw new IOException($"La copie de {f.Name} ne rend pas ce qu'on lui a confié : ce disque n'est pas sûr. L'original n'a pas bougé.");
                    avance?.Report((double)(fait += f.Length) / Math.Max(1, taille));
                }
            }
            if (deWindows is not null)
            {
                if (!DossiersDeplaces.Pareils(provisoire, source, jeton))
                    throw new IOException("Le dossier a changé pendant la copie : ferme ce qui s'en sert et recommence. Rien n'a bougé.");
                // Windows montre « Documents » dans la langue du PC et avec son dessin si le dossier porte cette marque.
                File.SetAttributes(provisoire, File.GetAttributes(source) & (FileAttributes.ReadOnly | FileAttributes.System | FileAttributes.Hidden) | FileAttributes.Directory);
            }
            Directory.Move(provisoire, endroit);
            return (fichiers.Count, taille, endroit);
        }
        catch
        {
            if (Directory.Exists(provisoire))
                ExplorateurFichiers.SupprimerDossier(provisoire);
            throw;
        }
    }

    /// <summary>Une coupure de courant laisse une copie à moitié faite, sous son nom provisoire, que personne ne verrait : l'original, lui, n'a pas bougé.</summary>
    internal static void RetirerLesMoities(string parent, DateTime maintenant)
    {
        foreach (var d in new DirectoryInfo(parent).EnumerateDirectories($".*{DossierTenu.Partiel}").Where(d => Provisoire().IsMatch(d.Name) && maintenant - d.CreationTime > TimeSpan.FromDays(1)).ToList())
            ExplorateurFichiers.SupprimerDossier(d.FullName);
    }

    [GeneratedRegex(@"^\.[0-9a-f]{32}\.hygie-partiel$")]
    private static partial Regex Provisoire();

    private static byte[] Empreinte(string fichier, CancellationToken jeton)
    {
        using var flux = new FileStream(fichier, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
        using var calcul = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var tampon = new byte[1 << 20];
        while (flux.Read(tampon) is > 0 and var n)
        {
            jeton.ThrowIfCancellationRequested();
            calcul.AppendData(tampon, 0, n);
        }
        return calcul.GetHashAndReset();
    }

    /// <summary>Ce qui a été mis de côté, du plus récent au plus ancien ; un carnet illisible vaut un carnet vide.</summary>
    public static IReadOnlyList<DossierMisDeCote> Lire()
    {
        try
        {
            return new FileInfo(Carnet) is { Exists: true, Length: < 1 << 20 }
                ? (JsonSerializer.Deserialize<List<DossierMisDeCote?>>(File.ReadAllText(Carnet)) ?? []).OfType<DossierMisDeCote>()
                    .Where(m => m is { Origine.Length: > 0, Volume.Length: > 0, Relatif.Length: > 0, Disque: not null } && Path.IsPathFullyQualified(m.Origine)).ToList() : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException) { return []; }
    }

    /// <summary>Retire la ligne du carnet, sans toucher au dossier.</summary>
    public static void Oublier(DossierMisDeCote mis) => Ecrire(Lire().Where(m => m != mis));

    private static void Ecrire(IEnumerable<DossierMisDeCote> tous) => DossierDonnees.Ecrire(Carnet, JsonSerializer.Serialize(tous.ToList()));
}
