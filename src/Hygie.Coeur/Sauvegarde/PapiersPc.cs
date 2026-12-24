using System.Globalization;
using System.Management;
using System.Text.Json;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Sauvegarde;

/// <summary>Ce que l'on sait d'un appareil ou d'un logiciel acheté ; dans « fiche.json », à côté de ses papiers.</summary>
public sealed record FicheAchat(string Nom, DateOnly? Achat, int Annees, string Marchand, string Serie)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public DateOnly? Fin => Achat is { } a && Annees > 0 ? a.AddYears(Annees) : null;
}

/// <param name="Dossier">Le sous-dossier qui réunit ses papiers.</param>
public sealed record ObjetAchete(string Dossier, FicheAchat Fiche, IReadOnlyList<string> Papiers);

public enum EtatGarantie { Inconnue, EnCours, Bientot, Finie }

/// <summary>
/// Les papiers du PC : factures, garanties, licences, un dossier ordinaire par appareil, dans Documents. Ils s'ouvrent sans
/// Hygie, partent avec la sauvegarde des Documents, et rien n'en sort.
/// </summary>
public static class PapiersPc
{
    public const string Page = "Sauvegarde › Papiers";
    internal const string Fiche = "fiche.json";
    private const int ObjetsMaximum = 200, PapiersMaximum = 100;
    private const long TailleMaximale = 100L << 20;

    /// <summary>De quoi faire examiner ce qui cloche avant qu'il ne soit trop tard.</summary>
    internal const int JoursAvant = 45;

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Ce qui se lit et ne s'exécute pas : le dossier s'ouvre d'un clic, il n'a pas à cacher un programme.</summary>
    public static IReadOnlyList<string> Extensions { get; } = [".pdf", ".jpg", ".jpeg", ".png", ".webp", ".heic", ".tif", ".tiff", ".txt", ".eml", ".msg", ".docx", ".odt", ".xlsx", ".ods"];

    public static string Racine { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Papiers du PC");

    public static IReadOnlyList<ObjetAchete> Lire(string racine)
    {
        if (!Directory.Exists(racine))
            return [];
        return new DirectoryInfo(racine).EnumerateDirectories().Where(d => !CopieSauvegarde.EstUnLien(d)).Take(ObjetsMaximum).Select(d =>
        {
            // Un dossier fait à la main, sans fiche, compte aussi.
            var fiche = PcDeLaFamille.LireFichier<FicheAchat>(Path.Combine(d.FullName, Fiche)) is { } lue ? Propre(lue, d.Name) : new(d.Name, null, 0, "", "");
            return new ObjetAchete(d.FullName, fiche, d.EnumerateFiles().Where(EstUnPapier).Select(f => f.FullName).Order(StringComparer.CurrentCultureIgnoreCase).Take(PapiersMaximum).ToList());
        }).OrderBy(o => o.Fiche.Nom, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static bool EstUnPapier(FileInfo f) => Extensions.Contains(f.Extension, StringComparer.OrdinalIgnoreCase) && !CopieSauvegarde.EstUnLien(f);

    internal static FicheAchat Propre(FicheAchat f, string dossier) => new(string.IsNullOrWhiteSpace(f.Nom) ? dossier : f.Nom.Trim(), f.Achat, Math.Clamp(f.Annees, 0, 30), (f.Marchand ?? "").Trim(), (f.Serie ?? "").Trim());

    /// <summary>Écrit la fiche ; sans dossier, en crée un au nom de l'objet. Rend le dossier.</summary>
    /// <exception cref="IOException">Dossier plein ou protégé.</exception>
    public static string Enregistrer(string racine, string? dossier, FicheAchat fiche)
    {
        var propre = Propre(fiche, "Appareil");
        dossier ??= Libre(Path.Combine(racine, NomDeDossier(propre.Nom)), "");
        using var tenu = DossierTenu.Creer(dossier);
        DossierDonnees.Ecrire(Path.Combine(dossier, Fiche), JsonSerializer.Serialize(propre, Options));
        return dossier;
    }

    internal static string NomDeDossier(string nom)
    {
        var permis = string.Concat(nom.Select(c => Path.GetInvalidFileNameChars().Contains(c) || char.IsControl(c) ? ' ' : c).Take(60)).Trim(' ', '.');
        // « CON », « COM1 » : des noms que Windows garde pour lui, avec ou sans extension.
        return permis.Length == 0 ? "Appareil" : Reserves.Contains(permis.Split('.')[0].TrimEnd().ToUpperInvariant()) ? $"{permis} (appareil)" : permis;
    }

    private static readonly HashSet<string> Reserves = ["CON", "PRN", "AUX", "NUL", .. Enumerable.Range(0, 10).SelectMany(i => new[] { $"COM{i}", $"LPT{i}" })];

    private static string Libre(string debut, string extension)
    {
        for (int i = 1; i < 1000; i++)
            if ($"{debut}{(i == 1 ? "" : $" ({i})")}{extension}" is var essai && !Path.Exists(essai))
                return essai;
        throw new IOException($"Aucun nom libre à côté de {debut}.");
    }

    /// <summary>Copie un papier à côté des autres ; l'original ne bouge pas.</summary>
    /// <exception cref="IOException">Ce n'est pas un document, il est trop gros, ou le disque est plein.</exception>
    public static string Ajouter(ObjetAchete objet, string fichier)
    {
        var source = new FileInfo(fichier);
        if (!EstUnPapier(source))
            throw new IOException($"« {source.Name} » n'est ni un PDF, ni une image, ni un document.");
        if (source.Length > TailleMaximale)
            throw new IOException($"« {source.Name} » dépasse {FormatTaille.Texte(TailleMaximale)}.");
        using var tenu = DossierTenu.Creer(objet.Dossier);
        var cible = Libre(Path.Combine(objet.Dossier, Path.GetFileNameWithoutExtension(source.Name)), source.Extension);
        source.CopyTo(cible, overwrite: false);
        return cible;
    }

    public static EtatGarantie Juger(FicheAchat fiche, DateOnly jour) => fiche.Fin switch
    {
        null => EtatGarantie.Inconnue,
        { } fin when fin < jour => EtatGarantie.Finie,
        { } fin when fin <= jour.AddDays(JoursAvant) => EtatGarantie.Bientot,
        _ => EtatGarantie.EnCours,
    };

    public static string Dire(FicheAchat fiche, DateOnly jour) => Juger(fiche, jour) switch
    {
        EtatGarantie.Inconnue => "Garantie : date d'achat ou durée à compléter.",
        EtatGarantie.Finie => $"Plus garanti depuis le {fiche.Fin:dd/MM/yyyy}.",
        EtatGarantie.Bientot => $"Garanti jusqu'au {fiche.Fin:dd/MM/yyyy} : s'il a un défaut, c'est le moment de le signaler au vendeur.",
        _ => $"Garanti jusqu'au {fiche.Fin:dd/MM/yyyy}.",
    };

    /// <summary>Les garanties qui finissent bientôt et dont on n'a pas encore parlé ; la date compte, pour qu'une garantie prolongée se redise.</summary>
    public static IReadOnlyList<(string Marque, ObjetAchete Objet)> Rappels(IEnumerable<ObjetAchete> objets, IReadOnlyCollection<string> dits, DateOnly jour) =>
        objets.Where(o => Juger(o.Fiche, jour) == EtatGarantie.Bientot).Select(o => ($"{Path.GetFileName(o.Dossier)} {o.Fiche.Fin:yyyy-MM-dd}", o)).Where(r => !dits.Contains(r.Item1)).ToList();

    /// <summary>Ce que l'utilisateur a tapé : « 24/12/2026 », « 24-12-26 » ; nul si ce n'est pas une date passée plausible.</summary>
    public static DateOnly? LireDate(string texte, DateOnly jour) =>
        DateOnly.TryParseExact(texte.Trim().Replace('-', '/').Replace('.', '/').Replace(' ', '/'), ["d/M/yyyy", "d/M/yy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) && date <= jour && date.Year >= 1990 ? date : null;

    /// <summary>Vrai si une sauvegarde d'Hygie prend ces papiers.</summary>
    public static bool EstSauvegarde(string racine, IEnumerable<ReglageSauvegarde> reglages) => reglages.Any(r => r.EstChoisie && r.Dossiers.Any(d => Chemins.EstDans(racine, d)));

    /// <summary>Le modèle et le numéro de série de ce PC, que le vendeur demande toujours ; vides quand le fabricant ne les a pas remplis.</summary>
    public static FicheAchat CePc()
    {
        var lectures = new Lectures("papiers du PC");
        var (marque, modele) = lectures.Essayer("le modèle", () => Premier("SELECT Manufacturer, Model FROM Win32_ComputerSystem", "Manufacturer", "Model"), ("", ""));
        var (serie, _) = lectures.Essayer("le numéro de série", () => Premier("SELECT SerialNumber, Version FROM Win32_BIOS", "SerialNumber", "Version"), ("", ""));
        return new(NomDuPc(Utile(marque), Utile(modele)), null, 2, "", Utile(serie));
    }

    private static (string, string) Premier(string requete, string un, string deux)
    {
        using var recherche = new ManagementObjectSearcher(requete);
        using var o = recherche.Get().Cast<ManagementObject>().FirstOrDefault();
        return (o?[un] as string ?? "", o?[deux] as string ?? "");
    }

    internal static string NomDuPc(string marque, string modele) => modele.Length == 0 ? "Ce PC" : modele.StartsWith(marque, StringComparison.OrdinalIgnoreCase) ? modele : $"{marque} {modele}";

    /// <summary>« To be filled by O.E.M. » n'apprend rien à personne.</summary>
    internal static string Utile(string? lu) => lu?.Trim() is { Length: > 1 } t && !Bouche.Any(b => t.Contains(b, StringComparison.OrdinalIgnoreCase)) && t.Distinct().Count() > 1 ? t : "";

    private static readonly string[] Bouche = ["O.E.M", "Default string", "System Serial", "System Product", "System Manufacturer", "Not Applicable", "Not Specified", "Unknown", "Invalid", "123456789"];
}
