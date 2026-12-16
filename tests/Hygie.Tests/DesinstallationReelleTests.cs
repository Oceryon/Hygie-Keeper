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

        Assert.True(await inventaire.DesinstallerAsync(programme));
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

    /// <summary>Sans entrée dans la liste de Windows : le dossier, un vrai raccourci du menu Démarrer, et les réglages reconnus au nom.</summary>
    [EssaiReel]
    public void Retire_un_programme_absent_de_la_liste()
    {
        Registry.CurrentUser.DeleteSubKeyTree($@"{InventaireProgrammes.Desinstallation}\{_nom}");
        File.Copy(Path.Combine(Environment.SystemDirectory, "whoami.exe"), Path.Combine(_dossier, "outil.exe"));
        var raccourci = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), _nom + ".lnk");
        dynamic lien = ((dynamic)Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!).CreateShortcut(raccourci);
        lien.TargetPath = Path.Combine(_dossier, "outil.exe");
        lien.Save();
        try
        {
            var inventaire = new InventaireProgrammes(SourcesProgrammes.Systeme());
            // Signé de Microsoft : refusé, quel que soit le nom du dossier.
            Assert.Contains("Microsoft", RetraitDossier.Systeme(inventaire).Examiner(_dossier).Refus);
            File.WriteAllBytes(Path.Combine(_dossier, "outil.exe"), new byte[5000]);

            var examen = RetraitDossier.Systeme(inventaire).Examiner(_dossier);

            Assert.Equal("", examen.Refus);
            Assert.Equal([_dossier, raccourci], examen.Surs.Select(r => r.Chemin));
            Assert.Contains(examen.Proches, r => r.Chemin == _reglages);
            Assert.Equal(2, RechercheRestes.Supprimer(examen.Surs, Path.Combine(_bac, "journaux")).Retires);
            Assert.False(Directory.Exists(_dossier) || File.Exists(raccourci));
            Assert.True(Directory.Exists(_reglages));
        }
        finally { File.Delete(raccourci); }
    }
}
