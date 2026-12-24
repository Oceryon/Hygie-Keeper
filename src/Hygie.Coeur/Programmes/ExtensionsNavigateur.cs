using System.Text.Json;
using Hygie.Coeur.Supervision;

namespace Hygie.Coeur.Programmes;

public enum OrigineExtension
{
    Boutique,
    Navigateur,
    AutreProgramme,
    Dossier,
    Imposee,
}

/// <param name="Acces">Ce qu'elle peut lire, en clair.</param>
/// <param name="ToutLire">Elle voit le contenu de toutes les pages, mots de passe tapés compris.</param>
public sealed record ExtensionNavigateur(
    string Navigateur, string Profil, string Id, string Nom, string Version, bool Active,
    DateTime? Date, OrigineExtension Origine, string Acces, bool ToutLire)
{
    public override string ToString() => $"{Nom}, {Navigateur}";

    public string EnService => Active ? "Oui" : "Non";

    public string OrigineTexte => Origine switch
    {
        OrigineExtension.Navigateur => "Le navigateur",
        OrigineExtension.AutreProgramme => "Un autre programme",
        OrigineExtension.Dossier => "Un dossier du PC",
        OrigineExtension.Imposee => "Une règle du PC",
        _ => "Toi",
    };
}

/// <summary>
/// Extensions des navigateurs, lues dans les réglages de chaque profil. Lecture seule : le navigateur signe ces
/// réglages et remettrait l'extension, ou se plaindrait. C'est donc chez lui qu'on la retire.
/// </summary>
public static class ExtensionsNavigateur
{
    private static readonly string[] Partout = ["<all_urls>", "*://*/*", "http://*/*", "https://*/*"];
    private static readonly JsonDocumentOptions Souple = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public static IReadOnlyList<ExtensionNavigateur> Lister() => Lister(Releves.Chromium(), Releves.ProfilsFirefox);

    internal static IReadOnlyList<ExtensionNavigateur> Lister(IEnumerable<(string Navigateur, string Profils)> chromium, string firefox)
    {
        var liste = new List<ExtensionNavigateur>();
        foreach (var (navigateur, racine) in chromium.Where(c => Directory.Exists(c.Profils)))
            foreach (var profil in Directory.GetDirectories(racine))
                // Chrome garde tout dans le premier fichier ; des navigateurs plus simples, dans le second.
                liste.AddRange(new[] { "Secure Preferences", "Preferences" }.Select(f => Path.Combine(profil, f)).Where(File.Exists)
                    .SelectMany(f => Essayer(f, () => DeChromium(navigateur, profil, f))).DistinctBy(e => e.Id));
        foreach (var fichier in (Directory.Exists(firefox) ? Directory.GetDirectories(firefox) : []).Select(p => Path.Combine(p, "extensions.json")).Where(File.Exists))
            liste.AddRange(Essayer(fichier, () => DeFirefox(fichier)));
        return liste.OrderBy(e => e.Navigateur).ThenBy(e => e.Nom, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static List<ExtensionNavigateur> Essayer(string fichier, Func<IEnumerable<ExtensionNavigateur>> lire)
    {
        try { return lire().ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            Systeme.Suivi.NoterErreur($"extensions ({Path.GetFileName(fichier)})", e);
            return [];
        }
    }

    private static IEnumerable<ExtensionNavigateur> DeChromium(string navigateur, string profil, string fichier)
    {
        using var json = JsonDocument.Parse(Releves.Partage(fichier), Souple);
        if (!Champ(json.RootElement, out var reglages, "extensions", "settings") || reglages.ValueKind != JsonValueKind.Object)
            yield break;
        foreach (var e in reglages.EnumerateObject())
        {
            // 5 et 10 : morceaux du navigateur lui-même. Sans origine : une extension retirée, dont il garde la trace.
            if (!e.Value.TryGetProperty("location", out var lieu) || !lieu.TryGetInt32(out int origine) || origine is 5 or 10)
                continue;
            var chemin = Texte(e.Value, "path");
            var dossier = Path.IsPathFullyQualified(chemin) ? chemin : Path.Combine(profil, "Extensions", chemin);
            Champ(e.Value, out var manifeste, "manifest");
            bool theme = manifeste.ValueKind == JsonValueKind.Object && manifeste.TryGetProperty("theme", out _);
            if (theme)
                continue;
            var hotes = Hotes(e.Value);
            yield return new(navigateur, Path.GetFileName(profil), e.Name, Releves.NomExtension(dossier, "fr") ?? Connu(Texte(manifeste, "name")) ?? e.Name, Texte(manifeste, "version"),
                !Arretee(e.Value), DateChrome(Texte(e.Value, "first_install_time")), origine switch
                {
                    _ when e.Value.TryGetProperty("was_installed_by_default", out var livree) && livree.ValueKind == JsonValueKind.True => OrigineExtension.Navigateur,
                    2 or 3 or 6 => OrigineExtension.AutreProgramme,
                    4 or 8 => OrigineExtension.Dossier,
                    7 or 9 => OrigineExtension.Imposee,
                    _ => OrigineExtension.Boutique,
                }, Acces(hotes), hotes.Any(Partout.Contains));
        }
    }

    /// <summary>Nom à traduire (« __MSG_appName__ ») : autant ne rien dire.</summary>
    private static string? Connu(string nom) => nom.Length == 0 || nom.StartsWith("__MSG_", StringComparison.Ordinal) ? null : nom;

    /// <summary>Les navigateurs récents ne gardent que la liste des raisons de l'arrêt ; les anciens, un état.</summary>
    private static bool Arretee(JsonElement e) => e.TryGetProperty("disable_reasons", out var raisons) && raisons.ValueKind switch
    {
        JsonValueKind.Array => raisons.GetArrayLength() > 0,
        JsonValueKind.Number => raisons.TryGetInt64(out long r) && r != 0,
        _ => false,
    } || e.TryGetProperty("state", out var etat) && etat.ValueKind == JsonValueKind.Number && etat.TryGetInt32(out int s) && s == 0;

    private static List<string> Hotes(JsonElement e)
    {
        var hotes = new List<string>();
        foreach (var droits in new[] { "explicit_host", "scriptable_host" })
            if (Champ(e, out var liste, "active_permissions", droits) && liste.ValueKind == JsonValueKind.Array)
                hotes.AddRange(liste.EnumerateArray().Select(h => h.GetString() ?? ""));
        // chrome://favicon et semblables : des pages du navigateur, pas des sites.
        return hotes.Where(h => h == "<all_urls>" || h.StartsWith("http", StringComparison.OrdinalIgnoreCase) || h.StartsWith("*://", StringComparison.Ordinal)).Distinct().ToList();
    }

    private static string Acces(List<string> hotes)
    {
        if (hotes.Any(Partout.Contains))
            return "Toutes les pages";
        var sites = hotes.Select(h => h.Split("://")[^1].Split('/')[0].Replace("*.", "")).Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return sites.Count switch { 0 => "Aucune page", 1 => sites[0], 2 => $"{sites[0]} et {sites[1]}", _ => $"{sites[0]} et {sites.Count - 1} autres sites" };
    }

    private static IEnumerable<ExtensionNavigateur> DeFirefox(string fichier)
    {
        using var json = JsonDocument.Parse(Releves.Partage(fichier), Souple);
        foreach (var a in json.RootElement.GetProperty("addons").EnumerateArray())
        {
            var lieu = Texte(a, "location");
            // Le reste est livré avec Firefox.
            if (Texte(a, "type") != "extension" || !lieu.StartsWith("app-profile", StringComparison.Ordinal) && !lieu.StartsWith("winreg", StringComparison.Ordinal))
                continue;
            var hotes = new List<string>();
            if (Champ(a, out var origines, "userPermissions", "origins") && origines.ValueKind == JsonValueKind.Array)
                hotes.AddRange(origines.EnumerateArray().Select(o => o.GetString() ?? ""));
            Champ(a, out var langue, "defaultLocale");
            bool posee = lieu.StartsWith("winreg", StringComparison.Ordinal) || a.TryGetProperty("foreignInstall", out var f) && f.ValueKind == JsonValueKind.True;
            yield return new("Firefox", Path.GetFileName(Path.GetDirectoryName(fichier)!), Texte(a, "id"), Connu(Texte(langue, "name")) ?? Texte(a, "id"), Texte(a, "version"),
                a.TryGetProperty("active", out var active) && active.ValueKind == JsonValueKind.True,
                a.TryGetProperty("installDate", out var d) && d.TryGetInt64(out long ms) && ms > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime : null,
                posee ? OrigineExtension.AutreProgramme : OrigineExtension.Boutique, Acces(hotes), hotes.Any(Partout.Contains));
        }
    }

    /// <summary>Chrome compte en microsecondes depuis 1601, comme Windows en dixièmes.</summary>
    private static DateTime? DateChrome(string texte) =>
        long.TryParse(texte, out long us) && us is > 0 and < long.MaxValue / 10 && us * 10 < DateTime.MaxValue.ToFileTimeUtc() ? DateTime.FromFileTimeUtc(us * 10).ToLocalTime() : null;

    private static string Texte(JsonElement e, string champ) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(champ, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    private static bool Champ(JsonElement e, out JsonElement trouve, params string[] chemin)
    {
        trouve = e;
        foreach (var nom in chemin)
            if (trouve.ValueKind != JsonValueKind.Object || !trouve.TryGetProperty(nom, out trouve))
            {
                trouve = default;
                return false;
            }
        return true;
    }

    /// <summary>Programme du navigateur et page où l'extension se retire.</summary>
    public static (string Executable, string Page) PageDeGestion(ExtensionNavigateur e) =>
        Programme(e.Navigateur) is var (executable, prefixe) && e.Navigateur == "Firefox" ? (executable, "about:addons") : (executable, $"{prefixe}://extensions/?id={e.Id}");

    /// <summary>Son programme, et ce par quoi commencent ses propres pages.</summary>
    internal static (string Executable, string Prefixe) Programme(string navigateur) => navigateur switch
    {
        "Firefox" => ("firefox.exe", "about"),
        "Edge" => ("msedge.exe", "edge"),
        "Opera" => ("opera.exe", "opera"),
        "Brave" => ("brave.exe", "brave"),
        "Vivaldi" => ("vivaldi.exe", "vivaldi"),
        "Thorium" => ("thorium.exe", "chrome"),
        _ => ("chrome.exe", "chrome"),
    };
}
