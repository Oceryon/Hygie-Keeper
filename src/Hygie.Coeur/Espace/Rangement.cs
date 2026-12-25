using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Espace;

/// <summary>Un dossier qui se remplit tout seul, et qu'Hygie sait ranger.</summary>
public sealed record Endroit(string Nom, string Chemin)
{
    public override string ToString() => Nom;
}

/// <param name="Dossier">Sous-dossier où il irait : « Images ».</param>
public sealed record ARanger(string Chemin, string Dossier, long Taille, DateTime Date);

/// <param name="Nouveau">Chemin dans le dossier de rangement : « Images\2026\plage (2).jpg ».</param>
public sealed record Deplacement(string Ancien, string Nouveau);

/// <summary>Un rangement fait, de quoi le défaire.</summary>
public sealed record RangementFait(DateTime Date, string Dossier, IReadOnlyList<Deplacement> Deplacements);

/// <param name="Laisses">Ouverts dans un autre programme, ou refusés par Windows.</param>
public sealed record BilanRangement(int Faits, IReadOnlyList<string> Laisses);

/// <summary>
/// Range Téléchargements et le Bureau par genre, dans un seul sous-dossier. Rien n'est effacé ni renommé d'office, rien ne
/// part seul, et le dernier rangement se défait. Les dossiers, les raccourcis et ce qu'Hygie ne reconnaît pas restent où ils sont.
/// </summary>
public static class Rangement
{
    public const string Page = "Espace disque › Ranger";
    public const string SousDossier = "Rangé";
    public const string Programmes = "Programmes";

    private static readonly Dictionary<string, string> Dossiers = new()
    {
        ["Images et photos"] = "Images", ["Vidéos"] = "Vidéos", ["Musique et sons"] = "Musique", ["Documents"] = "Documents",
        ["Archives et images de disque"] = "Archives", ["Programmes et installateurs"] = Programmes,
    };

    // Le reste du genre « Programmes et installateurs » (.dll, .sys…) accompagne un programme : séparé de lui, il ne sert plus.
    private static readonly string[] Installateurs = [".exe", ".msi", ".msix", ".appx", ".apk"];

    // Un navigateur écrit à côté du fichier tant que le téléchargement dure.
    private static readonly string[] EnCours = [".part", ".crdownload", ".download", ".opdownload", ".partial"];

    /// <summary>Remplacé dans les essais.</summary>
    internal static Func<IReadOnlyList<Endroit>> Lister { get; set; } = () =>
        [new("Téléchargements", Suggestions.Examen.DossierTelechargements()), new("Bureau", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory))];

    internal static string Carnet { get; set; } = Path.Combine(Produit.Donnees, "rangements.json");

    public static IReadOnlyList<Endroit> Endroits() => Lister().Where(e => e.Chemin.Length > 0 && Directory.Exists(e.Chemin)).ToList();

    /// <summary>Où ce fichier irait ; nul s'il reste en place.</summary>
    public static string? Destination(string nom)
    {
        var extension = Path.GetExtension(nom);
        return Dossiers.GetValueOrDefault(TypesFichiers.Genre(extension)) is { } d && (d != Programmes || Installateurs.Contains(extension, StringComparer.OrdinalIgnoreCase)) ? d : null;
    }

    /// <summary>Les fichiers à ranger, sans rien toucher. Seul le premier niveau est regardé : un dossier est déjà rangé par quelqu'un.</summary>
    /// <param name="jours">Laisse en place ceux qui sont arrivés ou ont changé depuis moins longtemps.</param>
    public static IReadOnlyList<ARanger> Prevoir(string dossier, int jours, DateTime maintenant)
    {
        var fichiers = new DirectoryInfo(dossier).EnumerateFiles("*", new EnumerationOptions { AttributesToSkip = FileAttributes.Hidden | FileAttributes.System, IgnoreInaccessible = true }).ToList();
        var enCours = fichiers.Where(f => EnCours.Contains(f.Extension, StringComparer.OrdinalIgnoreCase)).Select(f => Path.GetFileNameWithoutExtension(f.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return fichiers.Where(f => f.Length > 0 && !enCours.Contains(f.Name) && Destination(f.Name) is not null)
            .Select(f => new ARanger(f.FullName, Destination(f.Name)!, f.Length, f.CreationTime > f.LastWriteTime ? f.CreationTime : f.LastWriteTime))
            .Where(f => maintenant - f.Date >= TimeSpan.FromDays(jours))
            .OrderBy(f => f.Dossier, StringComparer.CurrentCulture).ThenBy(f => Path.GetFileName(f.Chemin), StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <param name="parAnnee">Un dossier par année sous chaque genre, pour ceux qui ont des années de retard.</param>
    /// <exception cref="IOException">Ce dossier n'est pas de ceux qu'Hygie range, ou le carnet ne s'écrit pas : sans lui, rien ne se déferait.</exception>
    public static BilanRangement Ranger(string dossier, IReadOnlyList<ARanger> choisis, bool parAnnee, DateTime maintenant)
    {
        Exiger(dossier);
        return Moteur.Ranger(dossier, choisis.Select(f => (f.Chemin, parAnnee ? Path.Combine(f.Dossier, f.Date.Year.ToString(System.Globalization.CultureInfo.InvariantCulture)) : f.Dossier)).ToList(), maintenant);
    }

    private static CarnetDeRangement Moteur => new(Carnet, SousDossier);

    /// <summary>Le dernier rangement qui peut encore se défaire, pour ce dossier ; nul s'il n'y en a pas.</summary>
    public static RangementFait? Dernier(string dossier) => Moteur.Dernier(dossier);

    /// <summary>Remet chaque fichier où il était. Celui qui a bougé ou changé de nom depuis, ou dont la place est reprise, n'est pas touché.</summary>
    public static BilanRangement Defaire(RangementFait rangement)
    {
        Exiger(rangement.Dossier);
        return Moteur.Defaire(rangement);
    }

    /// <summary>
    /// Le carnet est dans le profil : n'importe quel programme peut y écrire. Hygie ne déplace donc rien hors des dossiers
    /// qu'elle propose elle-même, quoi qu'il en dise.
    /// </summary>
    private static void Exiger(string dossier)
    {
        if (!Endroits().Any(e => Chemins.Egaux(e.Chemin, dossier)))
            throw new IOException($"{dossier} n'est pas un des dossiers qu'Hygie range.");
    }
}
