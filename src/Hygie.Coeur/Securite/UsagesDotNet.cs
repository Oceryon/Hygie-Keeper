using System.Text.Json;
using System.Text.RegularExpressions;

namespace Hygie.Coeur.Securite;

/// <summary>Un moteur .NET partagé, désigné comme dans les fins de suivi : ASP.NET Core à part, le reste ensemble.</summary>
public sealed record MoteurDotNet(bool AspNet, int Majeur);

/// <summary>
/// Quels programmes se servent d'un moteur .NET partagé. Chaque programme .NET dit dans son fichier
/// <c>.runtimeconfig.json</c> de quel moteur il a besoin ; celui qui embarque le sien (<c>includedFrameworks</c>) n'a besoin
/// de personne, et celui qui accepte une version majeure plus récente (<c>rollForward</c>) non plus.
/// </summary>
public static partial class UsagesDotNet
{
    /// <summary>Assez profond pour Éditeur\Programme\bin\x.runtimeconfig.json, pas au point de parcourir tout un jeu.</summary>
    private const int Profondeur = 5;

    public static IReadOnlyList<string> Racines()
    {
        string programmes = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), programmes32 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        return new[] { programmes, programmes32, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs") }
            .Where(r => r.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Pour chaque moteur, les programmes qui le demandent, par le nom de leur dossier.</summary>
    public static IReadOnlyDictionary<MoteurDotNet, IReadOnlyList<string>> Lire(IEnumerable<string> racines)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = Profondeur, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        var vus = new Dictionary<MoteurDotNet, SortedSet<string>>();
        foreach (var racine in racines.Where(Directory.Exists))
            foreach (var fichier in Directory.EnumerateFiles(racine, "*.runtimeconfig.json", options))
            {
                var programme = Path.GetRelativePath(racine, fichier).Split(Path.DirectorySeparatorChar)[0];
                // Les outils du kit de développement .NET, et les applications du Store qu'on ne lit pas.
                if (programme.Equals("dotnet", StringComparison.OrdinalIgnoreCase) || programme.Equals("WindowsApps", StringComparison.OrdinalIgnoreCase))
                    continue;
                string texte;
                try { texte = File.ReadAllText(fichier); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
                foreach (var moteur in Demandes(texte))
                {
                    if (!vus.TryGetValue(moteur, out var noms))
                        vus[moteur] = noms = new(StringComparer.OrdinalIgnoreCase);
                    noms.Add(programme);
                }
            }
        return vus.ToDictionary(v => v.Key, v => (IReadOnlyList<string>)v.Value.ToList());
    }

    /// <summary>Les moteurs partagés dont ce programme ne peut pas se passer. Un fichier illisible ne demande rien.</summary>
    internal static IEnumerable<MoteurDotNet> Demandes(string json)
    {
        JsonElement options;
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            // Un tableau ou un nombre en tête ferait lever TryGetProperty : tout l'examen tomberait pour un fichier abîmé.
            if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("runtimeOptions", out var o) || o.ValueKind != JsonValueKind.Object)
                return [];
            options = o.Clone();
        }
        catch (JsonException) { return []; }

        if (options.TryGetProperty("includedFrameworks", out _))
            return [];
        if (options.TryGetProperty("rollForward", out var avance) && avance.ValueKind == JsonValueKind.String && avance.GetString() is "Major" or "LatestMajor")
            return [];
        var cadres = new List<JsonElement>();
        if (options.TryGetProperty("framework", out var seul) && seul.ValueKind == JsonValueKind.Object)
            cadres.Add(seul);
        if (options.TryGetProperty("frameworks", out var plusieurs) && plusieurs.ValueKind == JsonValueKind.Array)
            cadres.AddRange(plusieurs.EnumerateArray().Where(c => c.ValueKind == JsonValueKind.Object));
        return cadres.Select(c => (Nom: Chaine(c, "name"), Version: Chaine(c, "version")))
            .Where(c => c.Nom.StartsWith("Microsoft.", StringComparison.Ordinal) && Majeure(c.Version) is not null)
            .Select(c => new MoteurDotNet(c.Nom == "Microsoft.AspNetCore.App", Majeure(c.Version)!.Value)).Distinct().ToList();
    }

    /// <summary>Le moteur que désigne une ligne des fins de suivi, comme « .NET 8.0.22 » ou « ASP.NET Core 8.0.22 ».</summary>
    public static MoteurDotNet? Designe(string nom) => Nom().Match(nom) is { Success: true } m
        ? new(m.Groups["asp"].Success, int.Parse(m.Groups["majeur"].Value, System.Globalization.CultureInfo.InvariantCulture)) : null;

    /// <summary>Ce qu'il faut faire d'un moteur abandonné, selon qui s'en sert encore.</summary>
    public static string Conseil(IReadOnlyList<string> demandeurs) => demandeurs.Count == 0
        ? "Aucun programme rangé dans Program Files ou dans ton dossier de programmes ne la demande : tu peux la désinstaller dans la page Programmes. "
          + "Un programme posé ailleurs, un jeu sur un autre disque par exemple, pourrait encore s'en servir : il le dirait à son lancement, et elle se réinstalle en une minute."
        : $"Demandée par {Liste(demandeurs)}. Mets-{(demandeurs.Count > 1 ? "les" : "le")} à jour : leurs nouvelles versions passent souvent à une version de .NET encore suivie. Désinstalle ensuite celle-ci dans la page Programmes.";

    private static string Liste(IReadOnlyList<string> noms) => noms.Count switch
    {
        1 => noms[0],
        <= 4 => $"{string.Join(", ", noms.Take(noms.Count - 1))} et {noms[^1]}",
        _ => $"{string.Join(", ", noms.Take(3))} et {noms.Count - 3} autres",
    };

    private static string Chaine(JsonElement objet, string nom) => objet.TryGetProperty(nom, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static int? Majeure(string version) => int.TryParse(version.Split('.')[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int m) && m >= 3 ? m : null;

    [GeneratedRegex(@"^(?<asp>ASP)?\.NET( Core)? (?<majeur>\d+)\.", RegexOptions.CultureInvariant)]
    private static partial Regex Nom();
}
