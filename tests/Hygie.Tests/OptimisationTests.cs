using Microsoft.Win32;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Registre;

namespace Hygie.Tests;

public sealed class OptimisationTests : IDisposable
{
    private readonly string _cle = $@"Software\Hygie.Tests\{Guid.NewGuid():N}";
    private readonly string _bac = Path.Combine(Path.GetTempPath(), "Hygie.Tests", Guid.NewGuid().ToString("N"));
    private readonly RegistryKey _utilisateur;
    private readonly RegistryKey _machine;
    private readonly SourcesRegistre _sources;

    public OptimisationTests()
    {
        _utilisateur = Registry.CurrentUser.CreateSubKey(_cle + @"\U");
        _machine = Registry.CurrentUser.CreateSubKey(_cle + @"\M");
        _sources = new SourcesRegistre(_utilisateur, _machine);
        Directory.CreateDirectory(_bac);
    }

    public void Dispose()
    {
        _utilisateur.Dispose();
        _machine.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_cle, false);
        Directory.Delete(_bac, recursive: true);
    }

    private GestionnaireReglages Gestionnaire() => new(_sources, Path.Combine(_bac, "reglages.json"));

    [Theory]
    [InlineData("CMK32GX4M2E3200C16", 3200)]
    [InlineData("CMK32GX5M2B5600C36", 5600)]
    [InlineData("F4-3600C16-8GTZNC", 3600)]
    [InlineData("F5-6000J3038F16G", 6000)]
    [InlineData("KF560C36-16", 6000)]
    [InlineData("KF432C16BB/8", 3200)]
    [InlineData("HX432C16FB3/8", 3200)]
    [InlineData("CT16G4DFRA32A", 3200)]
    [InlineData("CT16G56C46U5.C8D", 5600)]
    [InlineData("BL2K16G36C16U4B", 3600)]
    [InlineData("M378A1K43CB2-CTD", null)]
    [InlineData("HMA81GU6CJR8N-VK", null)]
    [InlineData("", null)]
    public void Vitesse_lue_dans_la_reference(string reference, int? attendue) =>
        Assert.Equal(attendue, Diagnostic.VitesseDeReference(reference));

    [Fact]
    public void Memoire_bridee_signalee()
    {
        var constat = Diagnostic.Memoire([new("CMK32GX4M2E3200C16", 2133, 2133), new("CMK32GX4M2E3200C16", 2133, 2133)]);
        Assert.Equal(Niveau.Alerte, constat.Niveau);
        Assert.Contains("XMP", constat.Conseil);
    }

    [Theory]
    [InlineData("CMK32GX4M2E3200C16", 3200)]
    [InlineData("F4-3466C16D", 3400)]
    [InlineData("INCONNUE", 2133)]
    public void Memoire_a_sa_vitesse_ou_inconnue_sans_alerte(string reference, int vitesse) =>
        Assert.Equal(Niveau.Bon, Diagnostic.Memoire([new(reference, vitesse, 3200)]).Niveau);

    [Fact]
    public void Un_jeu_depareille_se_juge_sur_la_plus_lente() =>
        Assert.Equal(Niveau.Bon, Diagnostic.Memoire([new("F4-3600C16", 3200, 0), new("F4-3200C16", 3200, 0)]).Niveau);

    [Fact]
    public void Date_systeme_de_windows()
    {
        byte[] brut = [0xEA, 0x07, 12, 0, 4, 0, 10, 0, 9, 0, 30, 0, 15, 0, 0, 0];
        Assert.Equal(new DateTime(2026, 12, 10, 9, 30, 15), Diagnostic.Date(brut));
        Assert.Null(Diagnostic.Date(new byte[16]));
        Assert.Null(Diagnostic.Date(null));
    }

    [Fact]
    public void Chaque_reglage_s_applique_puis_revient_a_l_identique()
    {
        // Une moitié des valeurs existe déjà, l'autre est absente : les deux cas doivent revenir.
        int rang = 0;
        foreach (var v in CatalogueReglages.Tous.SelectMany(r => r.Valeurs).Where(_ => rang++ % 2 == 0))
            using (var cle = (v.Machine ? _machine : _utilisateur).CreateSubKey(v.Cle))
                cle.SetValue(v.Nom, v.Voulue is string ? "9" : 9, v.Genre);
        var avant = Photographier();

        var g = Gestionnaire();
        foreach (var r in CatalogueReglages.Tous)
        {
            Assert.False(g.EstApplique(r) && r.Id == "tel-avis");
            g.Appliquer(r);
            Assert.True(g.EstApplique(r), r.Id);
        }
        // Un second passage ne doit pas prendre l'état appliqué pour l'état d'avant.
        foreach (var r in CatalogueReglages.Tous)
            Gestionnaire().Appliquer(r);
        foreach (var r in CatalogueReglages.Tous)
            Gestionnaire().Annuler(r);
        Assert.Equal(avant, Photographier());
        Assert.DoesNotContain(CatalogueReglages.Tous, r => Gestionnaire().EstMemorise(r));
    }

    [Fact]
    public void Un_reglage_deja_en_place_rend_la_main_a_windows()
    {
        var r = CatalogueReglages.Tous.Single(r => r.Id == "tel-minimum");
        using (var cle = _machine.CreateSubKey(r.Valeurs[0].Cle))
            cle.SetValue("AllowTelemetry", 0, RegistryValueKind.DWord);
        Assert.True(Gestionnaire().EstApplique(r));
        Gestionnaire().Annuler(r);
        Assert.False(Gestionnaire().EstApplique(r));
    }

    [Fact]
    public void Identifiants_uniques() =>
        Assert.Equal(CatalogueReglages.Tous.Count, CatalogueReglages.Tous.Select(r => r.Id).Distinct().Count());

    [Fact]
    public void Session_de_jeu_suspend_puis_retablit_windows_update()
    {
        const string cle = @"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings";
        using (var k = _machine.CreateSubKey(cle))
            k.SetValue("PauseUpdatesExpiryTime", "2020-01-01T00:00:00Z");
        var avant = Photographier();
        var session = new SessionDeJeu(_sources, Path.Combine(_bac, "session.json"));
        Assert.Empty(session.Commencer([], oneDrive: false, misesAJour: true));
        using (var k = _machine.OpenSubKey(cle)!)
            Assert.True(DateTime.Parse((string)k.GetValue("PauseUpdatesExpiryTime")!) > DateTime.Now.AddHours(11));
        Assert.NotNull(session.EnCours());
        Assert.Throws<InvalidOperationException>(() => session.Commencer([], false, false));
        Assert.Empty(session.Terminer());
        Assert.Null(session.EnCours());
        Assert.Equal(avant, Photographier());
    }

    [Fact]
    public void Une_pause_plus_longue_est_respectee()
    {
        using (var k = _machine.CreateSubKey(@"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings"))
            k.SetValue("PauseUpdatesExpiryTime", "2099-01-01T00:00:00Z");
        Assert.Null(new SessionDeJeu(_sources, Path.Combine(_bac, "s.json")).Suspendre(DateTime.UtcNow));
    }

    [Fact]
    public void Un_programme_absent_n_est_pas_rouvert()
    {
        var session = new SessionDeJeu(_sources, Path.Combine(_bac, "s.json"));
        session.Commencer([@"C:\Nulle part\hygie-inexistant.exe"], false, false);
        session.Terminer((_, _) => Assert.Fail("rien à rouvrir"));
    }

    [Fact]
    public void Les_caches_d_epic_epargnent_cookies_et_stockage()
    {
        foreach (var d in new[] { "Cache", "Code Cache", "Local Storage" })
            Directory.CreateDirectory(Path.Combine(_bac, "webcache_4430", d));
        Directory.CreateDirectory(Path.Combine(_bac, "Config"));
        var cibles = CatalogueNettoyage.SousCachesWeb(_bac, "webcache*").Select(c => Path.GetFileName(c.Racine)).ToList();
        Assert.Contains("Cache", cibles);
        Assert.DoesNotContain("Local Storage", cibles);
        Assert.DoesNotContain("Config", cibles);
    }

    private List<string> Photographier()
    {
        var lignes = new List<string>();
        Parcourir(_utilisateur, "U");
        Parcourir(_machine, "M");
        return lignes.Order().ToList();

        // Les clés vides créées en route ne comptent pas : seules les valeurs changent un comportement.
        void Parcourir(RegistryKey cle, string chemin)
        {
            foreach (var nom in cle.GetValueNames())
                lignes.Add($"{chemin}|{nom}|{cle.GetValueKind(nom)}|{cle.GetValue(nom)}");
            foreach (var sous in cle.GetSubKeyNames())
                using (var k = cle.OpenSubKey(sous)!)
                    Parcourir(k, chemin + "\\" + sous);
        }
    }
}
