using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Hygie.Coeur.Programmes;

/// <summary>
/// Quand deux fiches du catalogue revendiquent le même programme (Discord et sa version ARM, Brave et sa version d'essai),
/// winget n'en choisit aucune et tait sa mise à jour : seul son journal le dit. Interrogé par identifiant, il répond.
/// </summary>
internal static partial class Rattachements
{
    private static string Journaux => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Packages", "Microsoft.DesktopAppInstaller_8wekyb3d8bbwe", "LocalState", "DiagOutputDir");

    /// <summary>Les identifiants à redemander un par un après ce passage de winget. Sans journal lisible, aucun.</summary>
    public static IReadOnlyList<string> Chercher(int processus, DateTime depart)
    {
        // Sur un PC ARM, la fiche principale n'est pas la bonne.
        if (RuntimeInformation.OSArchitecture != Architecture.X64)
            return [];
        try
        {
            foreach (var journal in new DirectoryInfo(Journaux).EnumerateFiles("WinGet-*.log").Where(f => f.LastWriteTime >= depart))
            {
                using var flux = new StreamReader(new FileStream(journal.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
                var texte = flux.ReadToEnd();
                if (texte.Contains($"Process: winget.exe[{processus}]", StringComparison.Ordinal))
                    return Interpreter(texte);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Systeme.Suivi.NoterErreur("journal de winget", e); }
        return [];
    }

    internal static IReadOnlyList<string> Interpreter(string journal)
    {
        var ids = new List<string>();
        List<string> fiches = [];
        foreach (var ligne in journal.Split('\n'))
        {
            if (ligne.Contains("Found multiple matches for installed package", StringComparison.Ordinal))
                fiches = [];
            else if (Fiche().Match(ligne) is { Success: true } fiche)
                fiches.Add(fiche.Groups[1].Value);
            else if (ligne.Contains("Appropriate available package could not be determined", StringComparison.Ordinal))
            {
                if (Principale(fiches) is { } id)
                    ids.Add(id);
                fiches = [];
            }
        }
        return ids.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>La fiche dont toutes les autres sont des variantes (« X » et « X.arm64 ») ; sans elle, Hygie ne devine pas.</summary>
    private static string? Principale(List<string> fiches) =>
        fiches.Count < 2 ? null : fiches.Find(f => fiches.All(a => a == f || a.StartsWith(f + ".", StringComparison.OrdinalIgnoreCase)));

    [GeneratedRegex(@"Checking match with package id: (\S+)")]
    private static partial Regex Fiche();
}
