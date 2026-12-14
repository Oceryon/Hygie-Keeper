using Microsoft.Win32;
using NettoyeurPC.Coeur.Demarrage;
using NettoyeurPC.Coeur.Systeme;

namespace NettoyeurPC.Tests;

[Collection("Sauvegardes")]
public sealed class ServicesEtOrphelinsTests : IDisposable
{
    private readonly string _cheminCle = @"Software\NettoyeurPC.Tests\" + Guid.NewGuid().ToString("N");
    private readonly RegistryKey _racine;
    private readonly string _bac = Path.Combine(Path.GetTempPath(), "NettoyeurPC.Tests", Guid.NewGuid().ToString("N"));
    private readonly string _ancienDossier = Sauvegardes.Dossier;

    public ServicesEtOrphelinsTests()
    {
        _racine = Registry.CurrentUser.CreateSubKey(_cheminCle);
        Directory.CreateDirectory(_bac);
        Sauvegardes.Dossier = Path.Combine(_bac, "sauvegardes");
    }

    public void Dispose()
    {
        Sauvegardes.Dossier = _ancienDossier;
        _racine.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_cheminCle, throwOnMissingSubKey: false);
        Directory.Delete(_bac, recursive: true);
    }

    private void Service(string nom, int type, int debut, string image, string? affiche = null)
    {
        using var cle = _racine.CreateSubKey(@"SYSTEM\CurrentControlSet\Services\" + nom);
        cle.SetValue("Type", type, RegistryValueKind.DWord);
        cle.SetValue("Start", debut, RegistryValueKind.DWord);
        cle.SetValue("ImagePath", image, RegistryValueKind.ExpandString);
        if (affiche is not null)
            cle.SetValue("DisplayName", affiche);
    }

    [Fact]
    public void Ne_liste_que_les_services_tiers_hors_pilotes()
    {
        var notepad = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "notepad.exe");
        var absent = @"C:\Programmes tiers\Editeur\service.exe";
        Service("TiersAbsent", 0x10, 2, $"\"{absent}\" -service", "Service d'un éditeur");
        Service("Systeme", 0x20, 2, notepad);                 // éditeur Microsoft : exclu
        Service("Pilote", 0x1, 3, @"\SystemRoot\System32\drivers\x.sys");  // pilote : exclu
        Service("Amorce", 0x10, 0, absent);                   // démarrage au boot : exclu

        var services = ServicesTiers.Lister(_racine);

        var tiers = Assert.Single(services);
        Assert.Equal("TiersAbsent", tiers.Nom);
        Assert.Equal("Service d'un éditeur", tiers.NomAffiche);
        Assert.Equal(TypeDemarrageService.Automatique, tiers.Demarrage);
        Assert.Equal(absent, tiers.Executable);
    }

    [Theory]
    [InlineData(@"\SystemRoot\System32\svchost.exe", "System32\\svchost.exe")]
    [InlineData(@"\??\C:\Outil\a.exe", @"C:\Outil\a.exe")]
    public void Normalise_les_chemins_de_services(string brut, string fin) =>
        Assert.EndsWith(fin, ServicesTiers.NormaliserChemin(brut), StringComparison.OrdinalIgnoreCase);

    [Fact]
    public void Supprime_un_orphelin_apres_sauvegarde_reg()
    {
        const string run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        using (var cle = _racine.CreateSubKey(run))
            cle.SetValue("Disparu", @"""C:\Programme disparu\absent.exe"" --tray");
        var gestionnaire = new GestionnaireDemarrage(new SourcesDemarrage(_racine, _racine.CreateSubKey("machine"), Path.Combine(_bac, "u"), Path.Combine(_bac, "c")));
        var element = Assert.Single(gestionnaire.Lister());

        var sauvegarde = gestionnaire.SupprimerOrphelin(element);

        Assert.Empty(gestionnaire.Lister());
        var contenu = File.ReadAllText(sauvegarde!);
        Assert.StartsWith("Windows Registry Editor Version 5.00", contenu);
        Assert.Contains($@"[{_racine.Name}\{run}]", contenu);
        Assert.Contains(@"""Disparu""=""\""C:\\Programme disparu\\absent.exe\"" --tray""", contenu);
    }

    [Fact]
    public void Refuse_de_supprimer_une_entree_valide()
    {
        var notepad = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "notepad.exe");
        using (var cle = _racine.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
            cle.SetValue("Valide", notepad);
        var gestionnaire = new GestionnaireDemarrage(new SourcesDemarrage(_racine, _racine.CreateSubKey("machine"), Path.Combine(_bac, "u"), Path.Combine(_bac, "c")));

        Assert.Throws<InvalidOperationException>(() => gestionnaire.SupprimerOrphelin(gestionnaire.Lister()[0]));
        Assert.Single(gestionnaire.Lister());
    }

    [Fact]
    public void Exporte_une_cle_entiere_avec_tous_les_types()
    {
        using (var cle = _racine.CreateSubKey(@"Software\Editeur\Produit"))
        {
            cle.SetValue("Texte", "a\\b");
            cle.SetValue("Nombre", 255, RegistryValueKind.DWord);
            cle.SetValue("Binaire", new byte[] { 1, 0xAB }, RegistryValueKind.Binary);
            cle.SetValue("Liste", new[] { "x", "y" }, RegistryValueKind.MultiString);
            using var sous = cle.CreateSubKey("Options");
            sous.SetValue("", "défaut");
        }

        var contenu = File.ReadAllText(Sauvegardes.ExporterCle(_racine, @"Software\Editeur\Produit", "test"));

        Assert.Contains(@"""Texte""=""a\\b""", contenu);
        Assert.Contains(@"""Nombre""=dword:000000ff", contenu);
        Assert.Contains(@"""Binaire""=hex:01,ab", contenu);
        Assert.Contains(@"""Liste""=hex(7):78,00,00,00,79,00,00,00,00,00", contenu);
        Assert.Contains($@"[{_racine.Name}\Software\Editeur\Produit\Options]", contenu);
        Assert.Contains("@=\"défaut\"", contenu);
    }
}

[CollectionDefinition("Sauvegardes", DisableParallelization = true)]
public sealed class CollectionSauvegardes;
