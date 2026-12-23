using System.Diagnostics;
using Microsoft.Win32;
using Hygie.Coeur.Espace;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

/// <summary>Suite de la revue du 15/12/2026 : ce qui s'éprouve sur des fonctions nées de la correction.</summary>
public sealed class RevueInterneTests
{
    [Fact]
    public void Le_dossier_temporaire_ne_peut_pas_etre_un_disque_ni_un_dossier_personnel()
    {
        Assert.Single(CatalogueNettoyage.Temporaires(Path.GetTempPath()));
        var profil = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var d in new[] { @"C:\", @"D:\", profil, profil + @"\", Path.GetDirectoryName(profil)!, Path.Combine(profil, "Downloads"),
                     Environment.GetFolderPath(Environment.SpecialFolder.Windows) })
            Assert.Empty(CatalogueNettoyage.Temporaires(d));
        Assert.Single(CatalogueNettoyage.Temporaires(@"D:\Temp"));
        Assert.Single(CatalogueNettoyage.Temporaires(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp")));
    }

    [Theory]
    [InlineData(@"C:\Users\a.txt", @"C:\", true)]
    [InlineData(@"C:\", @"C:\", true)]
    [InlineData(@"C:\Outils", @"C:\Outil", false)]
    [InlineData(@"c:\outil\x", @"C:\Outil\", true)]
    [InlineData(@"C:\Outil", @"C:\Outil\x", false)]
    public void Appartenance_a_un_dossier(string chemin, string dossier, bool attendu) =>
        Assert.Equal(attendu, Chemins.EstDans(chemin, dossier));

    [Theory]
    [InlineData(@"C:\", @"C:\Jeux\a\gros.bin", @"C:\Jeux")]
    [InlineData(@"C:\", @"C:\pagefile.sys", "")]
    [InlineData(@"D:\Photos", @"D:\Photos\2026\p.jpg", @"D:\Photos\2026")]
    public void Chaque_fichier_va_dans_son_dossier_meme_a_la_racine_d_un_lecteur(string racine, string fichier, string attendu) =>
        Assert.Equal(attendu, AnalyseEspace.Enfant(Chemins.Prefixe(racine), fichier));

    [Fact]
    public void Une_panne_de_winget_ne_passe_pas_pour_un_poste_a_jour()
    {
        Assert.Empty(MisesAJour.Interpreter(0, ""));
        Assert.Empty(MisesAJour.Interpreter(unchecked((int)0x8A15002B), "Aucune mise à jour applicable trouvée"));
        Assert.Empty(MisesAJour.Interpreter(unchecked((int)0x8A150014), "Aucun package n'a été trouvé"));
        var e = Assert.Throws<InvalidOperationException>(() => MisesAJour.Interpreter(-1978335214, "   -\r   \\\r\nLa source demandée n'existe pas - inexistante"));
        Assert.Contains("inexistante", e.Message);
    }

    [Theory]
    [InlineData(1, "2026-12-20T12:00:00", DayOfWeek.Sunday, 12)]
    [InlineData(64, "2026-12-19T09:30:00", DayOfWeek.Saturday, 9)]
    public void Lit_un_creneau_hebdomadaire(int jours, string debut, DayOfWeek jour, int heure) =>
        Assert.Equal((jour, heure, false), NettoyagePlanifie.Creneau(jours, debut));

    [Theory]
    [InlineData(0, "2026-12-20T12:00:00")]
    [InlineData(3, "2026-12-20T12:00:00")]
    [InlineData(1, "")]
    [InlineData(1, null)]
    public void Un_creneau_refait_a_la_main_est_reconnu_comme_tel(int jours, string? debut) =>
        Assert.Null(NettoyagePlanifie.Creneau(jours, debut));

    [Theory]
    [InlineData(@"C:\L\Discord\app-1.0.9187\Discord.exe", @"C:\L\Discord\app-1.0.9190\Discord.exe", true)]
    [InlineData(@"C:\Jeux\A\launcher.exe", @"C:\Jeux\B\launcher.exe", false)]
    public void Un_programme_se_reconnait_malgre_sa_mise_a_jour(string a, string b, bool memes) =>
        Assert.Equal(memes, SessionDeJeu.MemeProgramme(a, b));

    [Fact]
    public void Le_dossier_s_efface_meme_si_l_application_tarde_a_se_fermer()
    {
        var dossier = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Hygie.Tests", "avec espace " + Guid.NewGuid().ToString("N"))).FullName;
        using (new FileStream(Path.Combine(dossier, "Hygie.exe"), FileMode.Create, FileAccess.Write, FileShare.None))
        {
            Installation.EffacerQuandLibre(dossier);
            Thread.Sleep(5000);
            Assert.True(Directory.Exists(dossier));
        }
        for (int i = 0; i < 50 && Directory.Exists(dossier); i++)
            Thread.Sleep(200);
        Assert.False(Directory.Exists(dossier));
    }

    [Fact]
    public void Une_tache_refusee_laisse_l_entree_de_desinstallation()
    {
        var chemin = @"Software\Hygie.Tests\" + Guid.NewGuid().ToString("N");
        using var racine = Registry.CurrentUser.CreateSubKey(chemin);
        try
        {
            var exe = Path.Combine(AppContext.BaseDirectory, "Hygie.exe");
            Installation.Inscrire(exe, racine);
            Installation.LancerAvecWindows(true, exe, racine);

            Assert.Throws<UnauthorizedAccessException>(() =>
                Installation.RetirerInscriptions(false, racine, () => throw new UnauthorizedAccessException("refusé")));

            Assert.Single(new InventaireProgrammes(new SourcesProgrammes(racine, racine)).Lister());
            Assert.True(Installation.LanceAvecWindows(racine));
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(chemin, throwOnMissingSubKey: false); }
    }

    [Fact]
    public void Le_script_du_point_de_restauration_est_valide()
    {
        // Analysé par Windows PowerShell sans être exécuté, et sans guillemet double qui couperait la commande.
        var script = OutilsWindows.ScriptPointDeRestauration("Hygie : avant l'essai");
        Assert.DoesNotContain('"', script);
        using var p = Process.Start(new ProcessStartInfo("powershell.exe",
            $"-NoProfile -Command \"[void][scriptblock]::Create([Console]::In.ReadToEnd()); 'valide'\"")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true,
        })!;
        p.StandardInput.Write(script);
        p.StandardInput.Close();
        Assert.Equal("valide", p.StandardOutput.ReadToEnd().Trim());
    }

    /// <summary>Crée pour de vrai une tâche jetable, désactivée aussitôt, que le Planificateur relit.</summary>
    [EssaiReel]
    public void Une_tache_modifiee_a_la_main_se_lit_sans_erreur()
    {
        var nom = "Hygie - essai " + Guid.NewGuid().ToString("N")[..8];
        NettoyagePlanifie.Enregistrer(Path.Combine(Environment.SystemDirectory, "whoami.exe"), DayOfWeek.Friday, 4, nom, limite: "PT6H");
        try
        {
            var lue = NettoyagePlanifie.Lire(nom)!;
            Assert.Equal((DayOfWeek.Friday, 4, false), (lue.Jour, lue.Heure, lue.Modifiee));

            dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")!)!;
            service.Connect();
            dynamic dossier = service.GetFolder(@"\");
            dynamic definition = dossier.GetTask(nom).Definition;
            Assert.Equal("PT6H", (string)definition.Settings.ExecutionTimeLimit);
            Assert.False((bool)definition.Settings.StopIfGoingOnBatteries);
            definition.Settings.Enabled = false;

            definition.Triggers.Clear();
            dynamic quotidien = definition.Triggers.Create(2);
            quotidien.StartBoundary = "2030-01-01T04:00:00";
            dossier.RegisterTaskDefinition(nom, definition, 6, null, null, 3, null);
            Assert.True(NettoyagePlanifie.Lire(nom)!.Modifiee);

            definition.Triggers.Clear();
            dossier.RegisterTaskDefinition(nom, definition, 6, null, null, 3, null);
            Assert.True(NettoyagePlanifie.Lire(nom)!.Modifiee);
        }
        finally { NettoyagePlanifie.Supprimer(nom); }
        Assert.Null(NettoyagePlanifie.Lire(nom));
    }
}
