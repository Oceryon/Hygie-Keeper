using Microsoft.Win32;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

/// <summary>Essai qui touche au vrai poste (Corbeille, profil) : lancé seulement si HYGIE_ESSAI_REEL vaut 1.</summary>
public sealed class EssaiReelAttribute : FactAttribute
{
    public EssaiReelAttribute(string variable = "HYGIE_ESSAI_REEL")
    {
        if (Environment.GetEnvironmentVariable(variable) != "1")
            Skip = $"Essai sur le vrai poste : mettre {variable} à 1.";
    }
}

/// <summary>
/// Désinstallation de bout en bout sur le vrai Windows : un faux programme s'installe pour l'utilisateur
/// courant (dossier, réglages, entrée de désinstallation), Hygie lance son désinstallateur, qui oublie
/// volontairement des restes, puis les trouve, les retire et peut les restaurer.
/// </summary>
[Collection("Sauvegardes")]
public sealed class DesinstallationReelleTests : IDisposable
{
    private readonly string _nom = "Essai Hygie " + Guid.NewGuid().ToString("N")[..8];
    private readonly string _dossier;
    private readonly string _reglages;
    private readonly string _ancienDossier = Sauvegardes.Dossier;
    private readonly string _bac = Path.Combine(Path.GetTempPath(), "Hygie.Tests", Guid.NewGuid().ToString("N"));

    public DesinstallationReelleTests()
    {
        Sauvegardes.Dossier = Path.Combine(_bac, "sauvegardes");
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        _dossier = Path.Combine(local, "Programs", _nom);
        _reglages = Path.Combine(local, _nom);
        Directory.CreateDirectory(_dossier);
        Directory.CreateDirectory(_reglages);
        File.WriteAllText(Path.Combine(_reglages, "reglages.ini"), "oublié");
        File.WriteAllText(Path.Combine(_dossier, "programme.txt"), "programme");
        var desinstallateur = Path.Combine(_dossier, "desinstaller.cmd");
        File.WriteAllText(desinstallateur,
            $"@echo off\r\ndel \"%~dp0programme.txt\"\r\nreg delete \"HKCU\\{InventaireProgrammes.Desinstallation}\\{_nom}\" /f >nul\r\nexit /b 0\r\n");

        using (var cle = Registry.CurrentUser.CreateSubKey($@"{InventaireProgrammes.Desinstallation}\{_nom}"))
        {
            cle.SetValue("DisplayName", _nom);
            cle.SetValue("UninstallString", $"\"{desinstallateur}\"");
            cle.SetValue("InstallLocation", _dossier);
        }
        using var reglages = Registry.CurrentUser.CreateSubKey($@"Software\{_nom}");
        reglages.SetValue("Langue", "français");
    }

    public void Dispose()
    {
        Sauvegardes.Dossier = _ancienDossier;
        Registry.CurrentUser.DeleteSubKeyTree($@"{InventaireProgrammes.Desinstallation}\{_nom}", throwOnMissingSubKey: false);
        Registry.CurrentUser.DeleteSubKeyTree($@"Software\{_nom}", throwOnMissingSubKey: false);
        foreach (var d in new[] { _dossier, _reglages, _bac }.Where(Directory.Exists))
            Directory.Delete(d, recursive: true);
    }

    [EssaiReel]
    public async Task Desinstalle_trouve_les_restes_les_retire_et_sait_les_restaurer()
    {
        var inventaire = new InventaireProgrammes(SourcesProgrammes.Systeme());
        var programme = inventaire.Lister().Single(p => p.Nom == _nom);

        Assert.Equal(0, await InventaireProgrammes.DesinstallerAsync(programme));
        Assert.DoesNotContain(inventaire.Lister(), p => p.Nom == _nom);
        Assert.False(File.Exists(Path.Combine(_dossier, "programme.txt")));

        var restes = new RechercheRestes(inventaire, RechercheRestes.BasesSysteme()).Chercher(programme);
        Assert.Equal(
            new[] { _dossier, _reglages, $@"HKEY_CURRENT_USER\Software\{_nom}" }.Order(),
            restes.Select(r => r.Chemin).Order());

        var (retires, sauvegardes) = RechercheRestes.Supprimer(restes, Path.Combine(Path.GetTempPath(), "Hygie.Tests", "journaux"));
        Assert.Equal(3, retires);
        Assert.False(Directory.Exists(_dossier));
        Assert.False(Directory.Exists(_reglages));
        Assert.Null(Registry.CurrentUser.OpenSubKey($@"Software\{_nom}"));

        Assert.Single(sauvegardes);
        Assert.True(await Restauration.RestaurerAsync(Assert.Single(Restauration.Lister())));
        using var revenue = Registry.CurrentUser.OpenSubKey($@"Software\{_nom}")!;
        Assert.Equal("français", revenue.GetValue("Langue"));
    }
}
