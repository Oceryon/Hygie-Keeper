using Microsoft.Win32;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

[Collection("Sauvegardes")]
public sealed class InstallationTests : IDisposable
{
    private readonly string _cheminCle = @"Software\Hygie.Tests\" + Guid.NewGuid().ToString("N");
    private readonly string _bac = Path.Combine(Path.GetTempPath(), "Hygie.Tests", Guid.NewGuid().ToString("N"));
    private readonly RegistryKey _racine;
    private readonly string _ancienFichier = Preferences.Fichier;

    public InstallationTests()
    {
        Directory.CreateDirectory(_bac);
        _racine = Registry.CurrentUser.CreateSubKey(_cheminCle);
        Preferences.Fichier = Path.Combine(_bac, "preferences.json");
    }

    public void Dispose()
    {
        Preferences.Fichier = _ancienFichier;
        _racine.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_cheminCle, throwOnMissingSubKey: false);
        Directory.Delete(_bac, recursive: true);
    }

    [Fact]
    public void S_inscrit_puis_se_retire_sans_rien_laisser()
    {
        var exe = Path.Combine(_bac, "Hygie.exe");
        File.WriteAllBytes(exe, new byte[4096]);

        Installation.Inscrire(exe, _racine);
        Installation.LancerAvecWindows(true, exe, _racine);
        _racine.CreateSubKey(@"Software\Classes\AppUserModelId\Hygie").Dispose();

        var programme = Assert.Single(new InventaireProgrammes(new SourcesProgrammes(_racine, _racine)).Lister());
        Assert.Equal("Hygie Cleaner", programme.Nom);
        Assert.Equal(4096, programme.Taille);
        Assert.EndsWith("--desinstaller", programme.CommandeDesinstallation);
        Assert.True(programme.DesinstallateurPresent);
        Assert.True(Installation.LanceAvecWindows(_racine));

        Installation.RetirerInscriptions(donnees: false, _racine);

        Assert.Empty(new InventaireProgrammes(new SourcesProgrammes(_racine, _racine)).Lister());
        Assert.False(Installation.LanceAvecWindows(_racine));
        Assert.Null(_racine.OpenSubKey(@"Software\Classes\AppUserModelId\Hygie"));
        Assert.True(File.Exists(exe));
    }

    [Fact]
    public void Ne_supprime_jamais_un_dossier_qui_n_est_pas_le_sien()
    {
        File.WriteAllText(Path.Combine(_bac, "Hygie.exe"), "");
        File.WriteAllText(Path.Combine(_bac, "Hygie.Coeur.dll"), "");
        Assert.False(Installation.EstDossierDInstallation(_bac));
        Assert.False(Installation.SupprimerDossier(Path.Combine(_bac, "Hygie.exe")));
        Assert.True(Directory.Exists(_bac));
    }

    [Fact]
    public void Les_preferences_se_gardent_et_un_fichier_abime_rend_les_valeurs_d_origine()
    {
        Assert.True(Preferences.Lire().IconeZone);
        Preferences.Modifier(p => p.CroixRange = true);
        Preferences.Modifier(p => p.SeuilDisque = 5);
        var lues = Preferences.Lire();
        Assert.True(lues.CroixRange);
        Assert.Equal(5, lues.SeuilDisque);

        File.WriteAllText(Preferences.Fichier, "{ abîmé");
        Assert.False(Preferences.Lire().CroixRange);
    }
}
