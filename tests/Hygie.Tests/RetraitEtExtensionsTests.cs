using Microsoft.Win32;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Suggestions;
using Hygie.Coeur.Supervision;
using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

[Collection("Sauvegardes")]
public sealed class RetraitEtExtensionsTests : IDisposable
{
    private readonly string _cheminCle = @"Software\Hygie.Tests\" + Guid.NewGuid().ToString("N");
    private readonly RegistryKey _utilisateur, _machine;
    private readonly string _bac = Path.Combine(Path.GetTempPath(), "Hygie.Tests", Guid.NewGuid().ToString("N"));
    private readonly InventaireProgrammes _inventaire;
    private readonly List<RaccourciWindows> _raccourcis = [];
    private readonly List<string> _ouverts = [];
    private string _protege = "";

    public RetraitEtExtensionsTests()
    {
        _utilisateur = Registry.CurrentUser.CreateSubKey(_cheminCle + @"\utilisateur");
        _machine = Registry.CurrentUser.CreateSubKey(_cheminCle + @"\machine");
        Directory.CreateDirectory(_bac);
        _inventaire = new InventaireProgrammes(new SourcesProgrammes(_utilisateur, _machine));
    }

    public void Dispose()
    {
        _utilisateur.Dispose();
        _machine.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_cheminCle, throwOnMissingSubKey: false);
        Directory.Delete(_bac, recursive: true);
    }

    private static string Notepad => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "notepad.exe");

    private string Dossier(params string[] morceaux) => Directory.CreateDirectory(Path.Combine([_bac, .. morceaux])).FullName;

    private string Outil(string nom = "Outil nomade")
    {
        var dossier = Dossier("programmes", nom);
        File.WriteAllBytes(Path.Combine(dossier, "outil.exe"), new byte[2000]);
        return dossier;
    }

    private void Inscrire(string nom, string commande, string? dossier = null)
    {
        using var cle = _machine.CreateSubKey($@"{InventaireProgrammes.Desinstallation}\{nom}");
        cle.SetValue("DisplayName", nom);
        cle.SetValue("UninstallString", commande);
        if (dossier is not null)
            cle.SetValue("InstallLocation", dossier);
    }

    private ExamenDossier Examiner(string dossier) => new RetraitDossier(_inventaire, new RechercheRestes(_inventaire, [Dossier("appdata")]),
        () => _raccourcis, () => _ouverts, d => _protege.Length > 0 && Chemins.EstDans(_protege, d)).Examiner(dossier);

    [Fact]
    public void Un_programme_copie_a_la_main_part_avec_ses_raccourcis()
    {
        var dossier = Outil();
        var reglages = Dossier("appdata", "Outil nomade");
        _raccourcis.Add(new(Path.Combine(_bac, "Outil.lnk"), Path.Combine(dossier, "outil.exe"), ""));
        _raccourcis.Add(new(Path.Combine(_bac, "Autre.lnk"), Notepad, ""));

        // Choisir le programme lui-même revient à choisir son dossier.
        var examen = Examiner(Path.Combine(dossier, "outil.exe"));

        Assert.Equal("", examen.Refus);
        Assert.Equal([dossier, Path.Combine(_bac, "Outil.lnk")], examen.Surs.Select(r => r.Chemin));
        Assert.Equal(reglages, Assert.Single(examen.Proches).Chemin);
    }

    [Fact]
    public void Un_programme_de_la_liste_garde_son_desinstallateur()
    {
        var dossier = Outil();
        Inscrire("Outil officiel", $"\"{Notepad}\" /retirer", dossier);

        var examen = Examiner(Dossier("programmes", "Outil nomade", "modules"));

        Assert.Equal("Outil officiel", examen.Connu?.Nom);
        Assert.Empty(examen.Surs);
    }

    [Fact]
    public void Refuse_un_dossier_qui_contient_un_autre_programme()
    {
        var parent = Outil("Rassemblement");
        Inscrire("Outil officiel", Notepad, Dossier("programmes", "Rassemblement", "officiel"));

        var examen = Examiner(parent);

        Assert.Contains("Outil officiel", examen.Refus);
        Assert.Empty(examen.Surs);
    }

    [Fact]
    public void Une_entree_dont_le_desinstallateur_a_disparu_part_avec_le_dossier()
    {
        var dossier = Outil();
        Inscrire("Vieil outil", Path.Combine(dossier, "unins000.exe"), dossier);

        var examen = Examiner(dossier);

        Assert.Equal(("Vieil outil", ""), (examen.Nom, examen.Refus));
        Assert.Contains(examen.Proches, r => r.Type == TypeReste.CleRegistre);
    }

    [Fact]
    public void Refuse_ce_qui_n_est_pas_un_programme_a_retirer()
    {
        Assert.Contains("n'existe pas", Examiner(Path.Combine(_bac, "absent")).Refus);
        Assert.Contains("Aucun programme", Examiner(Dossier("programmes", "Photos")).Refus);
        Assert.Contains("ne touche pas", Examiner(Environment.GetFolderPath(Environment.SpecialFolder.System)).Refus);
        Assert.Contains("ne touche pas", Examiner(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)).Refus);
        Assert.Contains("ne touche pas", Examiner(Dossier("programmes", "WindowsApps", "Appli")).Refus);

        var dossier = Outil();
        _ouverts.Add(Path.Combine(dossier, "outil.exe"));
        Assert.Contains("ouvert (outil.exe)", Examiner(dossier).Refus);
        _ouverts.Clear();
        _protege = Path.Combine(dossier, "secret");
        Assert.Contains("protégé", Examiner(dossier).Refus);
    }

    [Fact]
    public void Lit_le_rang_de_l_icone()
    {
        Inscrire("Outil", Notepad);
        using (var cle = _machine.OpenSubKey($@"{InventaireProgrammes.Desinstallation}\Outil", writable: true)!)
            cle.SetValue("DisplayIcon", @"""C:\Essai, deux\outil.exe"",-101");

        var p = Assert.Single(_inventaire.Lister());

        Assert.Equal((@"C:\Essai, deux\outil.exe", -101), (p.Icone, p.RangIcone));
    }

    [Fact]
    public void Suit_un_desinstallateur_qui_passe_la_main()
    {
        ProcessusVu P(int id, int parent, long cree) => new(id, "x", TimeSpan.Zero, 0, 0, 0, cree, parent);
        IReadOnlyList<ProcessusVu> vus = [P(10, 1, 100), P(50, 10, 40)];
        var suite = new SuiteDeProcessus(10, () => vus);

        Assert.True(suite.Vivante());
        vus = [P(10, 1, 100), P(20, 10, 110), P(50, 10, 40)];
        Assert.True(suite.Vivante());
        vus = [P(20, 10, 110), P(50, 10, 40)];
        Assert.True(suite.Vivante());
        // Le numéro 20 resservi à un autre, et un processus plus vieux que son parent supposé : pas de la famille.
        vus = [P(20, 1, 500), P(50, 10, 40)];
        Assert.False(suite.Vivante());
    }

    [Fact]
    public async Task Attend_un_desinstallateur_qui_rend_la_main_avant_d_avoir_fini()
    {
        var script = Path.Combine(_bac, "desinstaller.cmd");
        var suite = Path.Combine(_bac, "suite.cmd");
        var cle = $@"{_machine.Name}\{InventaireProgrammes.Desinstallation}\Outil";
        File.WriteAllText(script, $"@start \"\" /min cmd /c \"{suite}\"\r\n@exit 3\r\n");
        // Plus long que le délai laissé à un désinstallateur dont plus rien ne tourne.
        File.WriteAllText(suite, $"@ping -n 11 127.0.0.1 >nul\r\n@reg delete \"{cle}\" /f >nul\r\n");
        Inscrire("Outil", $"\"{script}\"");

        Assert.True(await _inventaire.DesinstallerAsync(Assert.Single(_inventaire.Lister())));
        Assert.Empty(_inventaire.Lister());
        Assert.True(InventaireProgrammes.DesinstallationRecente);
    }

    [Fact]
    public async Task Une_desinstallation_annulee_se_voit()
    {
        var script = Path.Combine(_bac, "annuler.cmd");
        File.WriteAllText(script, "@exit 0\r\n");
        Inscrire("Outil", $"\"{script}\"");

        Assert.False(await _inventaire.DesinstallerAsync(Assert.Single(_inventaire.Lister())));
    }

    [Fact]
    public void Lit_les_extensions_de_chrome()
    {
        var profil = Dossier("chrome", "Default");
        var version = Dossier("chrome", "Default", "Extensions", "aaa", "2.0_0");
        File.WriteAllText(Path.Combine(version, "manifest.json"), """{"name":"__MSG_nom__","default_locale":"en"}""");
        File.WriteAllText(Path.Combine(Dossier("chrome", "Default", "Extensions", "aaa", "2.0_0", "_locales", "en"), "messages.json"), """{"nom":{"message":"Blocker"}}""");
        File.WriteAllText(Path.Combine(Dossier("chrome", "Default", "Extensions", "aaa", "2.0_0", "_locales", "fr"), "messages.json"), """{"nom":{"message":"Bloqueur"}}""");
        File.WriteAllText(Path.Combine(profil, "Secure Preferences"), """
            {"extensions":{"settings":{
              "aaa":{"location":1,"path":"aaa\\2.0_0","first_install_time":"13400000000000000","disable_reasons":[],"manifest":{"name":"__MSG_nom__","version":"2.0"},"active_permissions":{"explicit_host":["chrome://favicon/*","<all_urls>"]}},
              "bbb":{"location":3,"path":"bbb\\1","disable_reasons":[1],"manifest":{"name":"Barre","version":"1"},"active_permissions":{"explicit_host":["https://*.exemple.fr/*"],"scriptable_host":["https://autre.fr/*","https://encore.fr/*"]}},
              "ccc":{"location":1,"path":"ccc\\1","state":0,"manifest":{"name":"Vieille","version":"1"}},
              "ddd":{"location":5,"path":"C:\\interne","manifest":{"name":"Interne","version":"1"}},
              "ggg":{"location":6,"path":"ggg\\1","was_installed_by_default":true,"manifest":{"name":"Livrée","version":"1"}},
              "eee":{"location":1,"path":"eee\\1","manifest":{"name":"Thème","version":"1","theme":{}}},
              "fff":{"disable_reasons":[8192]}
            }}}
            """);

        var liste = ExtensionsNavigateur.Lister([("Chrome", Path.Combine(_bac, "chrome"))], Path.Combine(_bac, "absent"));

        Assert.Equal(["Barre", "Bloqueur", "Livrée", "Vieille"], liste.Select(e => e.Nom));
        Assert.Equal((true, true, "Toutes les pages", OrigineExtension.Boutique), (liste[1].Active, liste[1].ToutLire, liste[1].Acces, liste[1].Origine));
        Assert.Equal(2025, liste[1].Date?.Year);
        Assert.Equal((false, false, "exemple.fr et 2 autres sites", OrigineExtension.AutreProgramme), (liste[0].Active, liste[0].ToutLire, liste[0].Acces, liste[0].Origine));
        Assert.Equal((false, "Aucune page"), (liste[3].Active, liste[3].Acces));
        Assert.Equal(OrigineExtension.Navigateur, liste[2].Origine);
    }

    [Fact]
    public void Lit_les_extensions_de_firefox_et_survit_a_un_profil_abime()
    {
        File.WriteAllText(Path.Combine(Dossier("firefox", "abime"), "extensions.json"), "{pas du json");
        File.WriteAllText(Path.Combine(Dossier("firefox", "bon"), "extensions.json"), """
            {"addons":[
              {"id":"a@b","type":"extension","location":"app-profile","active":true,"version":"3","installDate":1760000000000,"defaultLocale":{"name":"Coffre"},"userPermissions":{"origins":["*://*/*"]}},
              {"id":"t@b","type":"theme","location":"app-profile","active":true,"version":"1"},
              {"id":"s@b","type":"extension","location":"app-system-defaults","active":true,"version":"1"},
              {"id":"c@d","type":"extension","location":"winreg-app-global","active":false,"version":"1","defaultLocale":{"name":"Ajoutée"},"userPermissions":null}
            ]}
            """);

        var liste = ExtensionsNavigateur.Lister([], Path.Combine(_bac, "firefox"));

        Assert.Equal([("Ajoutée", false, OrigineExtension.AutreProgramme), ("Coffre", true, OrigineExtension.Boutique)], liste.Select(e => (e.Nom, e.ToutLire, e.Origine)));
    }
}
