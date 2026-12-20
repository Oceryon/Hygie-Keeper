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
        // Un PC ARM lance aussi les programmes x64 : son processeur ne dit pas lequel des deux est installé.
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
        var programme = "";
        foreach (var ligne in journal.Split('\n'))
        {
            if (Programme().Match(ligne) is { Success: true } trouve)
                (programme, fiches) = (trouve.Groups[1].Value, []);
            else if (Fiche().Match(ligne) is { Success: true } fiche)
                fiches.Add(fiche.Groups[1].Value);
            else if (ligne.Contains("Appropriate available package could not be determined", StringComparison.Ordinal))
            {
                if (Choisir(programme, fiches) is { } id)
                    ids.Add(id);
                fiches = [];
            }
        }
        return ids.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// La fiche du programme installé. Un paquet autonome porte son identifiant dans sa clé. Sinon, ce que ce processeur
    /// ne sait pas lancer s'écarte, puis ce qui n'est pas du même canal (normal, bêta, développement) ; s'il en reste
    /// plusieurs, celle dont les autres sont des variantes (« X » et « X.Plus »). Le reste ne se devine pas : un PC x64 fait
    /// aussi tourner les programmes x86, et mettre à jour la mauvaise fiche installerait un second programme.
    /// </summary>
    internal static string? Choisir(string programme, IReadOnlyList<string> fiches)
    {
        if (fiches.Count < 2)
            return null;
        if (fiches.FirstOrDefault(f => programme.Contains($"\\{f}_Microsoft.Winget.Source", StringComparison.OrdinalIgnoreCase)) is { } exacte)
            return exacte;
        var canal = Canal(programme);
        var restantes = fiches.Where(f => !Mots(f).Overlaps(Arm) && Canal(f) == canal).ToList();
        return restantes.Count == 1 ? restantes[0]
            : restantes.Find(f => restantes.All(a => a == f || a.StartsWith(f + ".", StringComparison.OrdinalIgnoreCase)));
    }

    private static readonly string[] Arm = ["arm", "arm64"];
    private static readonly string[] Canaux = ["beta", "dev", "canary", "nightly", "preview", "insiders", "insider", "alpha"];

    private static string Canal(string nom) => Mots(nom) is var mots ? Canaux.FirstOrDefault(mots.Contains) ?? "" : "";

    private static HashSet<string> Mots(string nom) => nom.ToLowerInvariant().Split(['.', '-', '_', ' ', '\\']).ToHashSet();

    [GeneratedRegex(@"Found multiple matches for installed package \[(.+?)\] in source")]
    private static partial Regex Programme();

    [GeneratedRegex(@"Checking match with package id: (\S+)")]
    private static partial Regex Fiche();
}
