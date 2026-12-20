using Hygie.Coeur.Programmes;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Espace;

/// <summary>
/// Ce que les recherches de fichiers en trop (doublons, photos proches, dossiers vides) ont le droit de regarder. Windows
/// et les programmes gardent exprès plusieurs exemplaires d'un même fichier, chacun attendu à sa place : en proposer un,
/// c'est proposer de casser l'un d'eux.
/// </summary>
internal sealed class PerimetrePersonnel
{
    /// <summary>Dossiers de travail d'un outil, parfois vides exprès : un dépôt git abîmé ne s'ouvre plus.</summary>
    internal static readonly IReadOnlySet<string> Outils = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".git", ".svn", ".hg", ".vs", "node_modules" };

    /// <summary>Jamais regardés, même choisis exprès.</summary>
    internal static readonly IReadOnlyList<string> Windows = Dossiers(
        Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86);

    /// <summary>Données des programmes : regardées seulement si le dossier choisi s'y trouve.</summary>
    internal static readonly IReadOnlyList<string> Donnees = [.. Dossiers(Environment.SpecialFolder.CommonApplicationData),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData")];

    private readonly IReadOnlyList<string> _exclus;

    internal PerimetrePersonnel(string racine, IReadOnlyList<string> jamais, IReadOnlyList<string> donnees) =>
        _exclus = [.. jamais, .. donnees.Where(d => !Chemins.EstDans(racine, d))];

    /// <summary>Le périmètre de ce PC, avec les dossiers où ses programmes sont installés (jeux compris, sur n'importe quel lecteur).</summary>
    public static PerimetrePersonnel DuPc(string racine) => new(racine, [.. Windows, .. Installations()], Donnees);

    /// <summary>Le dossier choisi est-il lui-même hors du périmètre ?</summary>
    public bool EcarteRacine(string racine) => _exclus.Any(e => Chemins.EstDans(racine, e));

    public bool Ecarte(DirectoryInfo dossier)
    {
        try
        {
            return (dossier.Attributes & (FileAttributes.System | FileAttributes.Hidden)) != 0
                || Outils.Contains(dossier.Name) || EcarteRacine(dossier.FullName) || Nettoyage.Exclusions.Contient(dossier.FullName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    private static IEnumerable<string> Installations() => new InventaireProgrammes(SourcesProgrammes.Systeme()).ListerTout().Select(p => p.DossierInstallation).OfType<string>()
        .Where(EstUneInstallation);

    /// <summary>Un programme peut s'être inscrit n'importe où, jusque dans le dossier personnel entier : celui-là ne dit rien.</summary>
    internal static bool EstUneInstallation(string dossier)
    {
        try { return Path.IsPathFullyQualified(dossier) && !Chemins.EmporteUnProtege(dossier); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    private static IReadOnlyList<string> Dossiers(params Environment.SpecialFolder[] dossiers) =>
        dossiers.Select(Environment.GetFolderPath).Where(Path.IsPathFullyQualified).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}
