using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Hygie.Coeur.Supervision;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Programmes;

/// <summary>Un site que l'utilisateur a autorisé, un jour, à lui envoyer des notifications.</summary>
/// <param name="Site">Son nom seul : « exemple.fr ».</param>
/// <param name="Depuis">Nulle si le navigateur ne l'a pas noté.</param>
public sealed record SiteNotifiant(string Navigateur, string Profil, string Site, DateTime? Depuis)
{
    public override string ToString() => $"{Site}, {Navigateur}";
}

/// <summary>
/// Les sites autorisés à envoyer des notifications, lus dans les réglages de chaque navigateur. Une fausse alerte de virus
/// en bas de l'écran vient souvent de l'un d'eux. Lecture seule : c'est dans le navigateur que le droit se retire.
/// </summary>
public static class NotificationsSites
{
    private const int Permis = 1;

    private static readonly JsonDocumentOptions Souple = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <param name="manquees">Reçoit les navigateurs dont les réglages n'ont pas pu être lus.</param>
    public static IReadOnlyList<SiteNotifiant> Lister(ICollection<string>? manquees = null) => Lister(Releves.Chromium(), Releves.ProfilsFirefox, manquees);

    internal static IReadOnlyList<SiteNotifiant> Lister(IEnumerable<(string Navigateur, string Profils)> chromium, string firefox, ICollection<string>? manquees = null)
    {
        var sites = new List<SiteNotifiant>();
        foreach (var (navigateur, racine) in chromium.Where(c => Directory.Exists(c.Profils)))
            foreach (var profil in Directory.GetDirectories(racine))
                Ajouter(navigateur, Path.Combine(profil, "Preferences"), f => DeChromium(navigateur, Path.GetFileName(profil), Releves.Partage(f)));
        foreach (var profil in Directory.Exists(firefox) ? Directory.GetDirectories(firefox) : [])
            Ajouter("Firefox", Path.Combine(profil, "permissions.sqlite"), f => DeFirefox(Path.GetFileName(profil), f));
        // Un même site paraît une fois avec « www » et une fois sans, ou en deux adresses : une ligne suffit.
        return sites.GroupBy(s => (s.Navigateur, s.Profil, s.Site)).Select(g => g.MaxBy(s => s.Depuis ?? DateTime.MinValue)!)
            .OrderByDescending(s => s.Depuis ?? DateTime.MinValue).ThenBy(s => s.Site, StringComparer.OrdinalIgnoreCase).ToList();

        void Ajouter(string navigateur, string fichier, Func<string, IReadOnlyList<SiteNotifiant>> lire)
        {
            if (!File.Exists(fichier))
                return;
            try { sites.AddRange(lire(fichier)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
            {
                Suivi.NoterErreur($"notifications ({navigateur})", e);
                if (manquees?.Contains(navigateur) == false)
                    manquees.Add(navigateur);
            }
        }
    }

    internal static IReadOnlyList<SiteNotifiant> DeChromium(string navigateur, string profil, string reglages)
    {
        using var json = JsonDocument.Parse(reglages, Souple);
        var lieu = json.RootElement;
        foreach (var nom in new[] { "profile", "content_settings", "exceptions", "notifications" })
            if (lieu.ValueKind != JsonValueKind.Object || !lieu.TryGetProperty(nom, out lieu))
                return [];
        if (lieu.ValueKind != JsonValueKind.Object)
            return [];
        var sites = new List<SiteNotifiant>();
        foreach (var regle in lieu.EnumerateObject())
            // « https://exemple.fr:443,* » : l'adresse qui demande, puis celle qui la contient.
            if (regle.Value.ValueKind == JsonValueKind.Object && regle.Value.TryGetProperty("setting", out var choix) && choix.ValueKind == JsonValueKind.Number
                && choix.TryGetInt32(out int valeur) && valeur == Permis && NomDuSite(regle.Name.Split(',')[0]) is { } site)
                sites.Add(new(navigateur, profil, site, regle.Value.TryGetProperty("last_modified", out var date) && date.ValueKind == JsonValueKind.String ? DateChrome(date.GetString()!) : null));
        return sites;
    }

    /// <summary>Nul pour une extension ou une page du navigateur : ce ne sont pas des sites.</summary>
    internal static string? NomDuSite(string adresse)
    {
        var modele = adresse.Replace("[*.]", "", StringComparison.Ordinal);
        return Uri.TryCreate(modele, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" && uri.IdnHost.Length > 0
            ? uri.IdnHost.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.IdnHost[4..] : uri.IdnHost : null;
    }

    /// <summary>Chrome compte en microsecondes depuis 1601, comme Windows en dixièmes.</summary>
    internal static DateTime? DateChrome(string texte) =>
        long.TryParse(texte, NumberStyles.None, CultureInfo.InvariantCulture, out long us) && us is > 0 and < long.MaxValue / 10 && us * 10 < DateTime.MaxValue.ToFileTimeUtc()
            ? DateTime.FromFileTimeUtc(us * 10).ToLocalTime() : null;

    internal static IReadOnlyList<SiteNotifiant> DeFirefox(string profil, string fichier)
    {
        var sites = new List<SiteNotifiant>();
        BaseSqlite.Lire(fichier, "SELECT origin, modificationTime FROM moz_perms WHERE type = 'desktop-notification' AND permission = 1", ligne =>
        {
            // « https://exemple.fr^userContextId=2 » : la même adresse dans un onglet cloisonné.
            if (NomDuSite(ligne.Texte(0).Split('^')[0]) is { } site)
                sites.Add(new("Firefox", profil, site, ligne.Nombre(1) is > 0 and < 253_402_300_799_000 and var ms ? DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime : null));
        });
        return sites;
    }

    /// <summary>Le programme du navigateur, la page où ces droits se retirent, et ce qu'il faut y faire.</summary>
    public static (string Executable, string Page, string Suite) PageDeGestion(string navigateur)
    {
        var (executable, prefixe) = ExtensionsNavigateur.Programme(navigateur);
        return navigateur == "Firefox"
            ? (executable, "about:preferences#privacy", "descends jusqu'à « Permissions », puis « Notifications », « Paramètres… »")
            : (executable, $"{prefixe}://settings/content/notifications", "dans la liste des sites autorisés, le menu « … » du site le retire");
    }
}

/// <summary>Lit une base SQLite par la bibliothèque que Windows fournit : pas une dépendance de plus.</summary>
internal static class BaseSqlite
{
    private const int Bien = 0, UneLigne = 100, Fini = 101, LectureSeule = 0x1, ParAdresse = 0x40;

    internal readonly struct Ligne(IntPtr demande)
    {
        public string Texte(int colonne) => Marshal.PtrToStringUTF8(sqlite3_column_text(demande, colonne)) ?? "";
        public long Nombre(int colonne) => sqlite3_column_int64(demande, colonne);
    }

    /// <param name="question">Écrite dans le code : jamais composée avec un texte venu d'ailleurs.</param>
    /// <exception cref="InvalidOperationException">Ce n'est pas une base, elle est abîmée, ou sa forme a changé.</exception>
    public static void Lire(string fichier, string question, Action<Ligne> recevoir)
    {
        IntPtr demande = IntPtr.Zero;
        // « immutable » : ni verrou ni fichier de travail à côté de la base, même si le navigateur est ouvert.
        int code = sqlite3_open_v2(new Uri(fichier).AbsoluteUri + "?immutable=1", out var bd, LectureSeule | ParAdresse, IntPtr.Zero);
        try
        {
            if (code == Bien)
                code = sqlite3_prepare_v2(bd, question, -1, out demande, IntPtr.Zero);
            if (code == Bien)
                while ((code = sqlite3_step(demande)) == UneLigne)
                    recevoir(new(demande));
            if (code is not (Bien or Fini))
                throw new InvalidOperationException($"{Path.GetFileName(fichier)} ne se lit pas (code {code}).");
        }
        finally
        {
            if (demande != IntPtr.Zero)
                _ = sqlite3_finalize(demande);
            if (bd != IntPtr.Zero)
                _ = sqlite3_close_v2(bd);
        }
    }

    [DllImport("winsqlite3.dll")]
    private static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string fichier, out IntPtr bd, int options, IntPtr systeme);

    [DllImport("winsqlite3.dll")]
    private static extern int sqlite3_prepare_v2(IntPtr bd, [MarshalAs(UnmanagedType.LPUTF8Str)] string question, int longueur, out IntPtr demande, IntPtr reste);

    [DllImport("winsqlite3.dll")]
    private static extern int sqlite3_step(IntPtr demande);

    [DllImport("winsqlite3.dll")]
    private static extern IntPtr sqlite3_column_text(IntPtr demande, int colonne);

    [DllImport("winsqlite3.dll")]
    private static extern long sqlite3_column_int64(IntPtr demande, int colonne);

    [DllImport("winsqlite3.dll")]
    private static extern int sqlite3_finalize(IntPtr demande);

    [DllImport("winsqlite3.dll")]
    private static extern int sqlite3_close_v2(IntPtr bd);
}
