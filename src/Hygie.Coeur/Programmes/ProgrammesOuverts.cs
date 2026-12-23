using System.Diagnostics;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Programmes;

/// <summary>Dit si le logiciel d'une mise à jour est ouvert, d'après son dossier d'installation.</summary>
public static class ProgrammesOuverts
{
    public static bool Est(MiseAJour paquet) => Est(paquet, new InventaireProgrammes(SourcesProgrammes.Systeme()).Lister(), Chemins());

    /// <summary>Dans le doute, faux : un logiciel dont on ignore le dossier ne serait jamais mis à jour.</summary>
    internal static bool Est(MiseAJour paquet, IReadOnlyList<ProgrammeInstalle> programmes, IReadOnlyList<string> enCours) =>
        programmes.Where(p => paquet.Designe(p.Nom)).Select(p => p.DossierInstallation?.Trim('"', ' ')).OfType<string>()
            // Une racine de lecteur, ou un dossier commun à d'autres, désignerait tout ce qui tourne.
            .Where(d => Path.IsPathFullyQualified(d) && Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(d)) is not null && !Communs.Contains(Path.TrimEndingDirectorySeparator(d)))
            .Any(d => enCours.Any(c => c.StartsWith(Systeme.Chemins.Prefixe(d), StringComparison.OrdinalIgnoreCase)));

    private static readonly HashSet<string> Communs = new(
        new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.Windows, Environment.SpecialFolder.System }
            .Select(Environment.GetFolderPath), StringComparer.OrdinalIgnoreCase);

    private static List<string> Chemins()
    {
        var chemins = new List<string>();
        foreach (var p in Process.GetProcesses())
            using (p)
                if (Processus.Chemin(p) is { } c)
                    chemins.Add(c);
        return chemins;
    }
}
