using System.Runtime.InteropServices;
using Hygie.Coeur.Programmes;

namespace Hygie.Tests;

public sealed class NotificationsSitesTests : IDisposable
{
    private readonly string _bac = Directory.CreateTempSubdirectory("hygie-notifs-").FullName;

    public void Dispose() => Directory.Delete(_bac, recursive: true);

    private string Navigateur(string reglages)
    {
        var profil = Directory.CreateDirectory(Path.Combine(_bac, "User Data", "Default")).FullName;
        File.WriteAllText(Path.Combine(profil, "Preferences"), reglages);
        return Path.Combine(_bac, "User Data");
    }

    private static string Reglages(string regles) => """{"profile":{"content_settings":{"exceptions":{"notifications":{REGLES}}}}}""".Replace("REGLES", regles);

    [Fact]
    public void Seuls_les_sites_autorises_sont_montres()
    {
        var donnees = Navigateur(Reglages("""
            "https://www.gros-lot.exemple:443,*":{"last_modified":"13421173858491364","setting":1},
            "https://refuse.exemple:443,*":{"last_modified":"13421173858491364","setting":2},
            "https://sans-date.exemple:443,*":{"setting":1},
            "chrome-extension://abcdef/,*":{"setting":1}
            """));
        var sites = NotificationsSites.Lister([("Edge", donnees)], Path.Combine(_bac, "absent"));
        Assert.Equal(["gros-lot.exemple", "sans-date.exemple"], sites.Select(s => s.Site));
        Assert.Equal(2026, sites[0].Depuis!.Value.Year);
        Assert.Null(sites[1].Depuis);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"profile":{"content_settings":[]}}""")]
    [InlineData("""{"profile":{"content_settings":{"exceptions":{"notifications":{"https://a.exemple:443,*":3}}}}}""")]
    [InlineData("""{"profile":{"content_settings":{"exceptions":{"notifications":{"https://a.exemple:443,*":{"setting":"1"}}}}}}""")]
    public void Un_reglage_d_une_autre_forme_ne_dit_rien(string reglages) => Assert.Empty(NotificationsSites.DeChromium("Edge", "Default", reglages));

    [Fact]
    public void Un_navigateur_illisible_est_nomme()
    {
        var manquees = new List<string>();
        Assert.Empty(NotificationsSites.Lister([("Edge", Navigateur("{ pas du json"))], Path.Combine(_bac, "absent"), manquees));
        Assert.Equal(["Edge"], manquees);
    }

    [Theory]
    [InlineData("13421173858491364", true)]
    [InlineData("0", false)]
    [InlineData("-5", false)]
    [InlineData("9223372036854775807", false)]
    [InlineData("hier", false)]
    public void Une_date_folle_vaut_pas_de_date(string texte, bool lue) => Assert.Equal(lue, NotificationsSites.DateChrome(texte) is not null);

    [Theory]
    [InlineData("https://www.exemple.fr:443", "exemple.fr")]
    [InlineData("https://[*.]exemple.fr:443", "exemple.fr")]
    [InlineData("http://192.168.1.20:8080", "192.168.1.20")]
    [InlineData("edge://settings", null)]
    [InlineData("n'importe quoi", null)]
    public void Le_nom_du_site_seul(string adresse, string? nom) => Assert.Equal(nom, NotificationsSites.NomDuSite(adresse));

    /// <summary>Une vraie base, écrite par la même bibliothèque de Windows que celle qui la lit.</summary>
    [Fact]
    public void Firefox_se_lit_dans_sa_base()
    {
        var profil = Directory.CreateDirectory(Path.Combine(_bac, "Firefox", "abc.default é#1")).FullName;
        Ecrire(Path.Combine(profil, "permissions.sqlite"), """
            CREATE TABLE moz_perms(id INTEGER PRIMARY KEY, origin TEXT, type TEXT, permission INTEGER, expireType INTEGER, expireTime INTEGER, modificationTime INTEGER);
            INSERT INTO moz_perms(origin, type, permission, modificationTime) VALUES
                ('https://alerte.exemple', 'desktop-notification', 1, 1766570400000),
                ('https://alerte.exemple^userContextId=2', 'desktop-notification', 1, 0),
                ('https://refuse.exemple', 'desktop-notification', 2, 1766570400000),
                ('https://camera.exemple', 'camera', 1, 1766570400000);
            """);
        var site = Assert.Single(NotificationsSites.Lister([], Path.Combine(_bac, "Firefox")));
        Assert.Equal(("Firefox", "alerte.exemple", 2025), (site.Navigateur, site.Site, site.Depuis!.Value.Year));
        // Lire ne laisse rien à côté de la base du navigateur.
        Assert.Single(Directory.GetFiles(profil));
    }

    [Fact]
    public void Une_base_qui_n_en_est_pas_une_se_dit()
    {
        var profil = Directory.CreateDirectory(Path.Combine(_bac, "Firefox", "abc")).FullName;
        File.WriteAllText(Path.Combine(profil, "permissions.sqlite"), new string('x', 4096));
        var manquees = new List<string>();
        Assert.Empty(NotificationsSites.Lister([], Path.Combine(_bac, "Firefox"), manquees));
        Assert.Equal(["Firefox"], manquees);
    }

    [Fact]
    public void Chaque_navigateur_a_sa_page()
    {
        Assert.Equal(("msedge.exe", "edge://settings/content/notifications"), (NotificationsSites.PageDeGestion("Edge").Executable, NotificationsSites.PageDeGestion("Edge").Page));
        Assert.StartsWith("about:", NotificationsSites.PageDeGestion("Firefox").Page);
        Assert.Equal("chrome://settings/content/notifications", NotificationsSites.PageDeGestion("Thorium").Page);
    }

    private static void Ecrire(string fichier, string ordres)
    {
        Assert.Equal(0, sqlite3_open_v2(fichier, out var bd, 0x6, IntPtr.Zero));
        Assert.Equal(0, sqlite3_exec(bd, ordres, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero));
        Assert.Equal(0, sqlite3_close_v2(bd));
    }

    [DllImport("winsqlite3.dll")]
    private static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string fichier, out IntPtr bd, int options, IntPtr systeme);

    [DllImport("winsqlite3.dll")]
    private static extern int sqlite3_exec(IntPtr bd, [MarshalAs(UnmanagedType.LPUTF8Str)] string ordres, IntPtr rappel, IntPtr argument, IntPtr erreur);

    [DllImport("winsqlite3.dll")]
    private static extern int sqlite3_close_v2(IntPtr bd);
}
