using Hygie.Coeur.Entretien;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.Tests;

/// <summary>La 1.31 : clic droit, veille, écrans et câble réseau, et ce que « Tout vérifier » regarde en plus.</summary>
public sealed class ClicDroitEtVeilleTests : IDisposable
{
    private readonly string _chemin = $@"Software\Hygie.Tests\ClicDroit-{Guid.NewGuid():N}";
    private readonly RegistryKey _racine, _classes, _utilisateur, _machine;
    private readonly string _bac = Path.Combine(Path.GetTempPath(), $"hygie-clic-{Guid.NewGuid():N}");
    private const string Windows = @"C:\FauxWindows";

    private const string Absent = "{11111111-1111-1111-1111-111111111111}", DeWindows = "{22222222-2222-2222-2222-222222222222}",
        Present = "{33333333-3333-3333-3333-333333333333}", Interdit = "{44444444-4444-4444-4444-444444444444}", Store = "{55555555-5555-5555-5555-555555555555}";

    public ClicDroitEtVeilleTests()
    {
        _racine = Registry.CurrentUser.CreateSubKey(_chemin);
        _classes = _racine.CreateSubKey("Classes");
        _utilisateur = _racine.CreateSubKey("Utilisateur");
        _machine = _racine.CreateSubKey("Machine");
        Directory.CreateDirectory(_bac);
    }

    public void Dispose()
    {
        _classes.Dispose();
        _utilisateur.Dispose();
        _machine.Dispose();
        _racine.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_chemin, false);
        Directory.Delete(_bac, true);
    }

    private void Gestionnaire(string classe, string nom, string? clsid)
    {
        using var cle = _classes.CreateSubKey($@"{classe}\shellex\ContextMenuHandlers\{nom}");
        if (clsid is not null)
            cle.SetValue("", clsid);
    }

    private void Serveur(string clsid, string fichier, string genre = "InprocServer32")
    {
        using var cle = _classes.CreateSubKey($@"CLSID\{clsid}\{genre}");
        cle.SetValue("", fichier);
    }

    private void Bloquer(RegistryKey racine, string clsid)
    {
        using var cle = racine.CreateSubKey(ClicDroit.Blocage);
        cle.SetValue(clsid, "essai");
    }

    // --- Clic droit ---

    [Fact]
    public void Le_clic_droit_montre_ce_que_les_programmes_ajoutent_sans_ce_qui_vient_de_windows()
    {
        var present = Path.Combine(_bac, "menu.dll");
        File.WriteAllText(present, "");
        Gestionnaire("*", "Ancien archiveur", Absent);
        Gestionnaire("Directory", "Ancien archiveur", Absent.ToLowerInvariant());
        Gestionnaire("*", "Partage", DeWindows);
        Gestionnaire("Drive", Present, null);
        Gestionnaire("Folder", "Interdit", Interdit);
        Gestionnaire("*", "Store", Store);
        Gestionnaire("*", "Pas un identifiant", "texte libre");
        Serveur(Absent, @"C:\Program Files\Ancien\menu64.dll");
        Serveur(DeWindows, @"%SystemRoot%\System32\partage.dll".Replace("%SystemRoot%", Windows));
        Serveur(Present, present);
        using (var description = _classes.CreateSubKey($@"CLSID\{Present}"))
            description.SetValue("", "Archiveur Exemple");
        Serveur(Interdit, present);
        Bloquer(_machine, Interdit);
        Bloquer(_utilisateur, Present);

        var entrees = ClicDroit.Lire(_classes, _utilisateur, _machine, Windows);

        Assert.Equal(["Ancien archiveur", "Archiveur Exemple", "Store"], entrees.Select(e => e.Nom));
        var ancien = entrees[0];
        Assert.True(ancien.FichierAbsent);
        Assert.Equal("Fichiers, Dossiers", ancien.Ou);
        Assert.True(entrees[1].Masquee);
        Assert.False(entrees[1].FichierAbsent);
        Assert.Null(entrees[2].Fichier);
        Assert.False(entrees[2].FichierAbsent);
    }

    [Fact]
    public void Masquer_puis_remettre_ne_touche_qu_a_la_liste_du_compte()
    {
        var entree = new EntreeClicDroit("Exemple", Present, ["Fichiers"], null, false, false);
        ClicDroit.Masquer(_utilisateur, entree);
        using (var cle = _utilisateur.OpenSubKey(ClicDroit.Blocage))
            Assert.Contains(Present, cle!.GetValueNames());
        ClicDroit.Remettre(_utilisateur, entree);
        using (var cle = _utilisateur.OpenSubKey(ClicDroit.Blocage))
            Assert.DoesNotContain(Present, cle!.GetValueNames());
        ClicDroit.Remettre(_utilisateur, entree);
    }

    [Theory]
    [InlineData("\"C:\\Program Files\\A\\b.dll\"", "C:\\Program Files\\A\\b.dll")]
    [InlineData("\"C:\\Program Files\\A\\b.exe\" /embedding", "C:\\Program Files\\A\\b.exe")]
    [InlineData("C:\\Outils\\serveur.exe -Embedding", "C:\\Outils\\serveur.exe")]
    [InlineData("shell32.dll", "C:\\FauxWindows\\System32\\shell32.dll")]
    public void Le_chemin_du_serveur_se_lit_comme_windows_le_lit(string brut, string attendu) => Assert.Equal(attendu, ClicDroit.Chemin(brut, Windows));

    [Theory]
    [InlineData("C:\\FauxWindows\\System32\\a.dll", true)]
    [InlineData("c:\\fauxwindows\\SysWOW64\\a.dll", true)]
    [InlineData("C:\\FauxWindowsBis\\a.dll", false)]
    [InlineData("C:\\Program Files\\a.dll", false)]
    public void Ce_qui_vient_de_windows_est_reconnu(string fichier, bool attendu) => Assert.Equal(attendu, ClicDroit.EstDeWindows(fichier, Windows));

    // --- Veille ---

    [Fact]
    public void La_liste_des_appareils_qui_reveillent_se_lit_ligne_a_ligne()
    {
        Assert.Equal(["Souris Exemple", "Carte réseau Exemple"], Reveils.Appareils("Souris Exemple\r\nCarte réseau Exemple\r\n\r\nSouris Exemple\r\n"));
        Assert.Empty(Reveils.Appareils("NONE\r\n"));
        Assert.Empty(Reveils.Appareils(""));
    }

    [Fact]
    public void La_source_d_un_reveil_se_lit_par_son_nom()
    {
        const string xml = """
            <Event xmlns="http://schemas.microsoft.com/win/2004/08/events/event">
              <EventData><Data Name="SleepTime">2026-12-18T01:00:00Z</Data><Data Name="WakeSourceType">5</Data><Data Name="WakeSourceText">Carte réseau Exemple</Data></EventData>
            </Event>
            """;
        Assert.Equal("Carte réseau Exemple", Reveils.Source(xml));
        Assert.Equal("Inconnue", Reveils.Source("<Event><EventData><Data Name=\"WakeSourceText\"></Data></EventData></Event>"));
        Assert.Equal("Inconnue", Reveils.Source("<pas du xml"));
    }

    [Fact]
    public void Les_reveils_de_la_nuit_orientent_le_conseil()
    {
        var jour = new DateTime(2026, 12, 18);
        Assert.Contains("Aucun réveil", Reveils.Avis([], 3), StringComparison.Ordinal);
        Assert.Contains("Ne plus réveiller", Reveils.Avis([new(jour.AddHours(3), "Souris Exemple")], 2), StringComparison.Ordinal);
        Assert.Contains("minuteur", Reveils.Avis([new(jour.AddHours(4), "Minuteur - Maintenance")], 2), StringComparison.Ordinal);
        Assert.DoesNotContain("la nuit", Reveils.Avis([new(jour.AddHours(9), "Bouton d'alimentation")], 2), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Souris HID", true)]
    [InlineData("Carte \"piégée\"", false)]
    [InlineData("fin\\", false)]
    [InlineData("", false)]
    public void Seul_un_nom_d_appareil_sur_passe_a_powercfg(string nom, bool attendu) => Assert.Equal(attendu, Reveils.NomSur(nom));

    [Fact]
    public void Le_retrait_du_reveil_vise_un_seul_appareil() =>
        Assert.Equal("/devicedisablewake \"Souris HID\"", Reveils.Arguments("/devicedisablewake", "Souris HID"));

    // --- Écrans et câble ---

    [Fact]
    public void Un_ecran_rapide_laisse_a_60_Hz_est_une_alerte()
    {
        Assert.Equal(Niveau.Alerte, Diagnostic.Ecran(new(1, 2560, 1440, 60, 144, 2560, 1440)).Niveau);
        Assert.Equal(Niveau.Bon, Diagnostic.Ecran(new(1, 1920, 1080, 59, 60, 1920, 1080)).Niveau);
        Assert.Equal(Niveau.Information, Diagnostic.Ecran(new(2, 1920, 1080, 60, 60, 2560, 1440)).Niveau);
        Assert.StartsWith("Écran 2", Diagnostic.Ecran(new(2, 1920, 1080, 60, 60, 1920, 1080)).Sujet, StringComparison.Ordinal);
    }

    [Fact]
    public void Un_cable_a_100_Mb_s_est_une_alerte()
    {
        Assert.Null(Diagnostic.Filaire([]));
        Assert.Equal(Niveau.Alerte, Diagnostic.Filaire([new("Carte", 100_000_000)])?.Niveau);
        Assert.Contains("100 Mb/s", Diagnostic.Filaire([new("Carte", 100_000_000), new("Autre", 1_000_000_000)])?.Detail, StringComparison.Ordinal);
        Assert.Equal(Niveau.Bon, Diagnostic.Filaire([new("Carte", 2_500_000_000)])?.Niveau);
        Assert.Equal("2.5 Gb/s".Replace(".", System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator), Diagnostic.Debit(2_500_000_000));
    }

    // --- Tout vérifier ---

    [Fact]
    public void Tout_verifier_signale_une_mise_a_jour_de_windows_qui_echoue()
    {
        var jour = new DateTime(2026, 12, 18);
        Assert.Equal(Niveau.Bon, VerificationGenerale.MisesAJourWindows([], false).Niveau);
        Assert.Equal(Niveau.Information, VerificationGenerale.MisesAJourWindows([], true).Niveau);
        var une = VerificationGenerale.MisesAJourWindows([new("Cumulative (KB9900001)", "KB9900001", 1, jour, 0)], false);
        Assert.Equal(Niveau.Information, une.Niveau);
        Assert.Contains("KB9900001", une.Detail, StringComparison.Ordinal);
        Assert.Equal(Niveau.Alerte, VerificationGenerale.MisesAJourWindows([new("Cumulative (KB9900001)", "KB9900001", 3, jour, 0)], true).Niveau);
        Assert.Equal(VerificationGenerale.PageWindowsUpdate, une.Page);
    }

    [Fact]
    public void Tout_verifier_dit_si_hygie_a_une_nouvelle_version()
    {
        Assert.Equal(Niveau.Bon, VerificationGenerale.VersionHygie(null, "1.31.0").Niveau);
        var nouvelle = VerificationGenerale.VersionHygie("1.32.0", "1.31.0");
        Assert.Equal(Niveau.Information, nouvelle.Niveau);
        Assert.Contains("1.32.0", nouvelle.Detail, StringComparison.Ordinal);
        Assert.Equal("Mises à jour › Hygie Keeper", nouvelle.Page);
        Assert.Contains(VerificationGenerale.Toutes(), v => v.Page == VerificationGenerale.PageWindowsUpdate);
    }
}
