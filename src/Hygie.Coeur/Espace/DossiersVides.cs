using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Espace;

/// <summary>
/// Dossiers qui ne contiennent aucun fichier, à aucune profondeur. Seul le plus haut est rendu : retirer
/// « Vieux » emporte « Vieux\A » et « Vieux\B ». Les dossiers de Windows, des programmes et des données
/// d'application sont laissés de côté : vides ou pas, un logiciel peut compter dessus.
/// </summary>
public static class DossiersVides
{
    private static readonly IReadOnlyList<string> Exclus = new[]
        {
            Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData,
        }
        .Select(Environment.GetFolderPath).Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData"))
        .Where(Path.IsPathFullyQualified).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Dossiers de travail d'un outil, parfois vides exprès : un dépôt git abîmé ne s'ouvre plus.</summary>
    private static readonly HashSet<string> Outils = new(StringComparer.OrdinalIgnoreCase) { ".git", ".svn", ".hg", ".vs", "node_modules" };

    public static IReadOnlyList<string> Chercher(string racine, IProgress<int>? progression, CancellationToken jeton) =>
        Chercher(racine, Exclus, progression, jeton);

    internal static IReadOnlyList<string> Chercher(string racine, IReadOnlyList<string> exclus, IProgress<int>? progression, CancellationToken jeton)
    {
        var depart = new DirectoryInfo(racine);
        var vides = new List<string>();
        int vus = 0;
        if (!Ignore(depart, exclus))
            foreach (var enfant in Enfants(depart) ?? [])
                if (Parcourir(enfant))
                    vides.Add(enfant.FullName);
        return vides.Order(StringComparer.CurrentCultureIgnoreCase).ToList();

        // Vrai si tout le dossier est vide. Ce qui est vide à l'intérieur d'un dossier plein part dans la liste.
        bool Parcourir(DirectoryInfo dossier)
        {
            jeton.ThrowIfCancellationRequested();
            if (++vus % 500 == 0)
                progression?.Report(vus);
            if (Ignore(dossier, exclus) || Enfants(dossier) is not { } enfants)
                return false;
            bool vide;
            try { vide = !dossier.EnumerateFiles().Any(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
            var dedans = enfants.Where(Parcourir).Select(d => d.FullName).ToList();
            // Vide, mais Windows y tient (Bureau, Musique) : lui reste, ses sous-dossiers vides se proposent.
            if (vide && dedans.Count == enfants.Count && !Chemins.EmporteUnProtege(dossier.FullName))
                return true;
            vides.AddRange(dedans);
            return false;
        }
    }

    /// <summary>Encore vide, à l'instant de le retirer ? Un fichier a pu y arriver depuis la recherche.</summary>
    public static bool EstVide(string chemin)
    {
        try { return Directory.Exists(chemin) && !Directory.EnumerateFiles(chemin, "*", SearchOption.AllDirectories).Any(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static IReadOnlyList<DirectoryInfo>? Enfants(DirectoryInfo dossier)
    {
        try { return dossier.EnumerateDirectories().ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static bool Ignore(DirectoryInfo dossier, IReadOnlyList<string> exclus)
    {
        try
        {
            // Jonctions et dossiers en nuage (point d'analyse), dossiers cachés ou du système : pas les nôtres.
            return (dossier.Attributes & (FileAttributes.ReparsePoint | FileAttributes.System)) != 0 && dossier.Parent is not null
                || (dossier.Attributes & FileAttributes.Hidden) != 0 && dossier.Parent is not null
                || Outils.Contains(dossier.Name) || exclus.Any(e => Chemins.EstDans(dossier.FullName, e)) || Exclusions.Contient(dossier.FullName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }
}
