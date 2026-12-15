using Microsoft.Win32;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Surveillance;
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
    public void Le_demarrage_avec_Windows_suit_l_application_sans_s_activer_tout_seul()
    {
        const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run", Approuve = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        Installation.Rattacher(@"C:\Program Files\Hygie\Hygie.exe", _racine);
        Assert.False(Installation.LanceAvecWindows(_racine));

        Installation.LancerAvecWindows(true, @"C:\Ancien\Hygie.exe", _racine);
        // Désactivé dans le Gestionnaire des tâches : le déménagement ne le réactive pas.
        using (var approuve = _racine.CreateSubKey(Approuve))
            approuve.SetValue("Hygie", new byte[] { 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
        Installation.Rattacher(@"C:\Program Files\Hygie\Hygie.exe", _racine);
        using var run = _racine.OpenSubKey(Run)!;
        Assert.Equal("\"C:\\Program Files\\Hygie\\Hygie.exe\" --zone", run.GetValue("Hygie"));
        Assert.False(Installation.LanceAvecWindows(_racine));
    }

    [Fact]
    public void L_ouverture_en_administrateur_exige_un_dossier_que_rien_ne_peut_changer()
    {
        var programmes = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        Assert.True(OuvertureAdministrateur.DossierSur(Path.Combine(programmes, "Hygie", "Hygie.exe")));
        Assert.False(OuvertureAdministrateur.DossierSur(Path.Combine(programmes, "..", "Hygie", "Hygie.exe")));
        Assert.False(OuvertureAdministrateur.DossierSur(programmes + @" faux\Hygie.exe"));
        Assert.False(OuvertureAdministrateur.DossierSur(Path.Combine(_bac, "Hygie.exe")));
        Assert.Throws<InvalidOperationException>(() => OuvertureAdministrateur.Activer(Path.Combine(_bac, "Hygie.exe")));
        Assert.Throws<InvalidOperationException>(() => OuvertureAdministrateur.Activer(Path.Combine(programmes, "Hygie", "Hygie.exe"), "S-1-5-21-1-2-3-4"));
        Assert.False(OuvertureAdministrateur.Active(Path.Combine(_bac, "Hygie.exe")));
    }

    [Theory]
    [InlineData("--zone", "--zone")]
    [InlineData("--apres|12|--page|Mises à jour", "--apres|12|--page|Mises à jour")]
    [InlineData("--captures|C:\\Windows|--zone", "--zone")]
    [InlineData("--desinstaller|--silencieux", "")]
    [InlineData("--nettoyage-auto", "")]
    [InlineData("--retirer-administrateur", "")]
    [InlineData("--apres|douze", "")]
    [InlineData("--page|--desinstaller", "")]
    [InlineData("--page|a\" --desinstaller \"b", "")]
    [InlineData("--page", "")]
    [InlineData("$(Arg0)", "")]
    public void Un_lancement_sans_droits_ne_demande_a_Hygie_que_l_inoffensif(string recus, string gardes)
    {
        var arguments = OuvertureAdministrateur.Recevoir([OuvertureAdministrateur.ArgumentTache, .. recus.Split('|')], out bool parTache);
        Assert.True(parTache);
        Assert.Equal(gardes, string.Join('|', arguments));
        Assert.Equal(recus, string.Join('|', OuvertureAdministrateur.Recevoir(recus.Split('|'), out parTache)));
        Assert.False(parTache);
    }

    [Fact]
    public void Un_installateur_qui_refuse_l_administrateur_se_reconnait()
    {
        Assert.True(new ResultatMiseAJour(false, unchecked((int)0x8A150056), "").RefuseAdministrateur);
        Assert.False(new ResultatMiseAJour(false, unchecked((int)0x8A15002B), "").RefuseAdministrateur);
    }

    /// <summary>Une vraie tâche jetable, sans déclencheur proche, retirée à la fin.</summary>
    [EssaiReel]
    public void Une_tache_planifiee_suit_l_application()
    {
        var nom = "Hygie - essai " + Guid.NewGuid().ToString("N")[..8];
        NettoyagePlanifie.Enregistrer(Path.Combine(_bac, "Hygie.exe"), DayOfWeek.Friday, 4, nom, "--mises-a-jour-auto", limite: "PT6H");
        try
        {
            var nouveau = Path.Combine(_bac, "ailleurs", "Hygie.exe");
            NettoyagePlanifie.Rattacher(nom, nouveau);
            var lue = NettoyagePlanifie.Lire(nom)!;
            Assert.Equal((nouveau, DayOfWeek.Friday, 4, false), (lue.Executable, lue.Jour, lue.Heure, lue.Modifiee));
        }
        finally { NettoyagePlanifie.Supprimer(nom); }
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
