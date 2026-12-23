using Microsoft.Win32;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

[Collection("Sauvegardes")]
public sealed class EmplacementTests
{
    [Theory]
    [InlineData("C:/Outils/Truc/", @"C:\Outils\Truc")]
    [InlineData(@" ""C:\Outils\Truc\"" ", @"C:\Outils\Truc")]
    [InlineData(@"C:\Outils\..\Truc", @"C:\Truc")]
    [InlineData("", "")]
    [InlineData(null, null)]
    public void Un_dossier_ecrit_autrement_reste_le_meme(string? brut, string? attendu) => Assert.Equal(attendu, InventaireProgrammes.Emplacement(brut));
}

public sealed class ProgrammesTests : IDisposable
{
    private readonly string _cheminCle = @"Software\Hygie.Tests\" + Guid.NewGuid().ToString("N");
    private readonly RegistryKey _utilisateur;
    private readonly RegistryKey _machine;
    private readonly string _bac = Path.Combine(Path.GetTempPath(), "Hygie.Tests", Guid.NewGuid().ToString("N"));
    private readonly string _ancienDossier = Sauvegardes.Dossier;
    private readonly InventaireProgrammes _inventaire;

    public ProgrammesTests()
    {
        _utilisateur = Registry.CurrentUser.CreateSubKey(_cheminCle + @"\utilisateur");
        _machine = Registry.CurrentUser.CreateSubKey(_cheminCle + @"\machine");
        Directory.CreateDirectory(_bac);
        Sauvegardes.Dossier = Path.Combine(_bac, "sauvegardes");
        _inventaire = new InventaireProgrammes(new SourcesProgrammes(_utilisateur, _machine));
    }

    public void Dispose()
    {
        Sauvegardes.Dossier = _ancienDossier;
        _utilisateur.Dispose();
        _machine.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_cheminCle, throwOnMissingSubKey: false);
        Directory.Delete(_bac, recursive: true);
    }

    private string Base(string nom) => Directory.CreateDirectory(Path.Combine(_bac, "bases", nom)).FullName;

    private void Programme(RegistryKey racine, string id, string nom, string desinstallateur, Action<RegistryKey>? plus = null)
    {
        using var cle = racine.CreateSubKey($@"{InventaireProgrammes.Desinstallation}\{id}");
        cle.SetValue("DisplayName", nom);
        cle.SetValue("UninstallString", desinstallateur);
        plus?.Invoke(cle);
    }

    private static string Notepad => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "notepad.exe");

    [Fact]
    public void Lit_l_inventaire_et_ecarte_composants_et_mises_a_jour()
    {
        Programme(_machine, "Outil", "Outil Pro", $"\"{Notepad}\" /uninstall", c =>
        {
            c.SetValue("Publisher", "Éditeur SA");
            c.SetValue("DisplayVersion", "2.1");
            c.SetValue("InstallDate", "20261201");
            c.SetValue("EstimatedSize", 2048, RegistryValueKind.DWord);
        });
        Programme(_machine, "Composant", "Composant caché", Notepad, c => c.SetValue("SystemComponent", 1, RegistryValueKind.DWord));
        Programme(_machine, "KB1", "Correctif", Notepad, c => c.SetValue("ParentKeyName", "Outil"));
        Programme(_utilisateur, "Perso", "Appli perso", Notepad);
        using (var sansDesinstallateur = _machine.CreateSubKey($@"{InventaireProgrammes.Desinstallation}\Vide"))
            sansDesinstallateur.SetValue("DisplayName", "Sans désinstallateur");

        var liste = _inventaire.Lister();

        Assert.Equal(["Appli perso", "Outil Pro"], liste.Select(p => p.Nom));
        var outil = liste[1];
        Assert.Equal("Éditeur SA", outil.Editeur);
        Assert.Equal(new DateTime(2026, 12, 1), outil.DateInstallation);
        Assert.Equal(2048 * 1024L, outil.Taille);
        Assert.Equal(PorteeInstallation.Utilisateur, liste[0].Portee);
    }

    [Theory]
    [InlineData("MsiExec.exe /X{1234-ABCD}", "MsiExec.exe", "/X{1234-ABCD}")]
    [InlineData("\"C:\\Program Files\\Outil\\unins000.exe\" /SILENT", "C:\\Program Files\\Outil\\unins000.exe", "/SILENT")]
    [InlineData("C:\\Program Files\\Outil\\uninstall.exe", "C:\\Program Files\\Outil\\uninstall.exe", "")]
    public void Decoupe_la_commande_de_desinstallation(string commande, string exe, string arguments)
    {
        var (e, a) = InventaireProgrammes.Decouper(commande);
        Assert.Equal(exe, e);
        Assert.Equal(arguments, a);
    }

    [Theory]
    [InlineData("Outil Pro 2.1.3", new[] { "Outil Pro 2.1.3", "Outil Pro" })]
    [InlineData("Lecteur (x64)", new[] { "Lecteur (x64)", "Lecteur" })]
    [InlineData("Ab", new string[0])]
    public void Deduit_les_noms_a_chercher(string nom, string[] attendus) =>
        Assert.Equal(attendus, RechercheRestes.Noms(new ProgrammeInstalle(nom, null, null, null, null, null, "x", PorteeInstallation.Machine, "k")));

    [Fact]
    public void Refuse_de_chercher_les_restes_d_un_programme_installe()
    {
        Programme(_machine, "Outil", "Outil Pro", Notepad);
        var recherche = new RechercheRestes(_inventaire, [Base("pf")]);

        Assert.Throws<InvalidOperationException>(() => recherche.Chercher(_inventaire.Lister()[0]));
    }

    [Fact]
    public void Trouve_les_restes_sans_toucher_aux_autres_programmes()
    {
        var pf = Base("pf");
        var appdata = Base("appdata");
        Directory.CreateDirectory(Path.Combine(pf, "Outil Pro", "bin"));
        File.WriteAllBytes(Path.Combine(pf, "Outil Pro", "bin", "a.dll"), new byte[100]);
        Directory.CreateDirectory(Path.Combine(appdata, "Éditeur SA", "Outil Pro"));
        // Un dossier au même nom qui contient un autre programme installé : à écarter.
        var autre = Directory.CreateDirectory(Path.Combine(appdata, "Outil Pro", "Autre")).FullName;
        Programme(_machine, "Autre", "Autre programme", Notepad, c => c.SetValue("InstallLocation", autre));
        using (var reglages = _utilisateur.CreateSubKey(@"Software\Éditeur SA\Outil Pro"))
            reglages.SetValue("Langue", "fr");
        _utilisateur.CreateSubKey(@"Software\Classes\Outil Pro").Dispose();

        var disparu = new ProgrammeInstalle("Outil Pro", "Éditeur SA", "2.1", null, null, Path.Combine(pf, "Outil Pro"),
            @"C:\Disparu\unins.exe", PorteeInstallation.Machine, $@"{InventaireProgrammes.Desinstallation}\Outil");
        var restes = new RechercheRestes(_inventaire, [pf, appdata]).Chercher(disparu);

        var dossiers = restes.Where(r => r.Type == TypeReste.Dossier).Select(r => r.Chemin).ToList();
        Assert.Contains(Path.Combine(pf, "Outil Pro"), dossiers);
        Assert.Contains(Path.Combine(appdata, "Éditeur SA", "Outil Pro"), dossiers);
        Assert.DoesNotContain(Path.Combine(appdata, "Outil Pro"), dossiers);
        Assert.Equal(100, restes.Single(r => r.Chemin == Path.Combine(pf, "Outil Pro")).Taille);
        var cle = Assert.Single(restes, r => r.Type == TypeReste.CleRegistre);
        Assert.EndsWith(@"Software\Éditeur SA\Outil Pro", cle.Chemin);
    }

    [Fact]
    public void Ne_propose_ni_racine_ni_base_ni_Windows()
    {
        var pf = Base("pf");
        var recherche = new RechercheRestes(_inventaire, [pf]);

        Assert.False(recherche.EstDossierSur(Path.GetPathRoot(pf)!));
        Assert.False(recherche.EstDossierSur(pf));
        Assert.False(recherche.EstDossierSur(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32")));
        Assert.True(recherche.EstDossierSur(Directory.CreateDirectory(Path.Combine(pf, "Outil")).FullName));
    }

    [Fact]
    public void Une_entree_orpheline_est_un_reste_supprime_apres_sauvegarde()
    {
        Programme(_machine, "Casse", "Programme cassé", @"C:\Disparu\unins.exe");
        var casse = _inventaire.Lister().Single();
        Assert.False(casse.DesinstallateurPresent);

        var restes = new RechercheRestes(_inventaire, [Base("pf")]).Chercher(casse);
        var entree = Assert.Single(restes);
        var (retires, sauvegardes) = RechercheRestes.Supprimer(restes, Base("journaux"));

        Assert.Equal(1, retires);
        Assert.Empty(_inventaire.Lister());
        Assert.Contains("Programme cassé", File.ReadAllText(Assert.Single(sauvegardes)));
    }

    [Fact]
    public void Ignore_les_programmes_Microsoft()
    {
        var pf = Base("pf");
        Directory.CreateDirectory(Path.Combine(pf, "Office"));
        var office = new ProgrammeInstalle("Office", "Microsoft Corporation", null, null, null, Path.Combine(pf, "Office"),
            @"C:\Disparu\x.exe", PorteeInstallation.Machine, "k");

        Assert.Empty(new RechercheRestes(_inventaire, [pf]).Chercher(office));
    }
}
