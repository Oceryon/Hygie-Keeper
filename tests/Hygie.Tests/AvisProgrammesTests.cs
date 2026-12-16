using Microsoft.Win32;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Suggestions;

namespace Hygie.Tests;

/// <summary>Colonne « Suggestion » de la page Programmes (16/12/2026).</summary>
public sealed class AvisProgrammesTests
{
    private static readonly DateTime Maintenant = new(2026, 12, 16);

    private static ProgrammeInstalle Programme(string nom, string? dossier = null, string? version = null, DateTime? installe = null, string commande = "steam.exe") =>
        new(nom, null, version, installe, null, dossier, commande, PorteeInstallation.Machine, $@"Uninstall\{nom}");

    private static ContexteAvis Contexte(string[]? enService = null, string[]? raccourcis = null, DateTime? memoire = null, Dictionary<string, DateTime?>? ecartees = null) =>
        new(enService ?? [], raccourcis ?? [], memoire, ecartees ?? [], Maintenant);

    private static Avis Un(ProgrammeInstalle p, ContexteAvis contexte, DateTime? ouverture = null, long? taille = 1L << 30, params ProgrammeInstalle[] autres) =>
        AvisProgrammes.Donner([(p, new UsageProgramme(ouverture, taille)), .. autres.Select(a => (a, new UsageProgramme(null, null)))], contexte)[0];

    [Fact]
    public void Un_programme_delaisse_se_signale_et_un_petit_plus_prudemment()
    {
        var p = Programme("Outil", @"C:\Apps\Outil");
        var vieux = Maintenant.AddDays(-430);
        var avis = Un(p, Contexte(), vieux);
        Assert.Equal((NiveauAvis.Conseille, "Pas ouvert depuis 14 mois"), (avis.Niveau, avis.Titre));
        Assert.Equal(NiveauAvis.PeutEtre, Un(p, Contexte(), vieux, 5 << 20).Niveau);
        Assert.Equal(Avis.Aucun, Un(p, Contexte(), Maintenant.AddDays(-30)));
        Assert.Equal(Avis.Aucun, Un(p, Contexte(enService: [@"C:\Apps\Outil\agent.exe"]), vieux));
        Assert.Equal(Avis.Aucun, Un(p with { DateInstallation = Maintenant.AddDays(-5) }, Contexte(), vieux));
    }

    [Fact]
    public void Sans_preuve_le_silence_de_Windows_ne_dit_rien()
    {
        var p = Programme("Outil", @"C:\Apps\Outil", installe: Maintenant.AddDays(-700));
        string[] raccourci = [@"C:\Apps\Outil\outil.exe"];
        var ancienne = Maintenant.AddDays(-400);
        var avis = Un(p, Contexte(raccourcis: raccourci, memoire: ancienne));
        Assert.Equal((NiveauAvis.PeutEtre, "Aucune ouverture connue"), (avis.Niveau, avis.Titre));
        // Windows ne se souvient que depuis 400 jours : la date annoncée est la sienne, pas celle de l'installation.
        Assert.Contains($"{ancienne:dd/MM/yyyy}", avis.Raison);

        Assert.Equal(Avis.Aucun, Un(p, Contexte(raccourcis: raccourci, memoire: Maintenant.AddDays(-20))));
        Assert.Equal(Avis.Aucun, Un(p, Contexte(raccourcis: raccourci)));
        Assert.Equal(Avis.Aucun, Un(p, Contexte(raccourcis: [@"C:\Apps\OutilVoisin\x.exe"], memoire: ancienne)));
        Assert.Equal(Avis.Aucun, Un(p with { DateInstallation = null }, Contexte(raccourcis: raccourci, memoire: ancienne)));
        Assert.Equal(Avis.Aucun, Un(p with { DossierInstallation = null }, Contexte(raccourcis: raccourci, memoire: ancienne)));
    }

    [Theory]
    [InlineData("Microsoft Office Professionnel Plus 2016 - fr-fr", "Plus corrigé depuis 2025")]
    [InlineData("Microsoft Office Professional Plus 2019 - en-us", "Plus corrigé depuis 2025")]
    [InlineData("Adobe Flash Player 32 NPAPI", "Plus corrigé depuis 2020")]
    [InlineData("QuickTime 7", "Plus corrigé depuis 2016")]
    [InlineData("Skype version 8.110", "Plus corrigé depuis 2025")]
    [InlineData("Skype 8.1", "Plus corrigé depuis 2025")]
    [InlineData("Skype for Business 2021", "")]
    [InlineData("Microsoft Office LTSC Standard 2024 - fr-fr", "")]
    [InlineData("Python 3.14.4", "")]
    [InlineData("Wise Care 365 Free", "Double emploi avec Hygie")]
    [InlineData("Wise Duplicate Finder", "")]
    [InlineData("Hygie Cleaner", "")]
    public void Les_noms_connus_se_reconnaissent_sans_deborder(string nom, string titre) =>
        Assert.Equal(titre, Un(Programme(nom), Contexte()).Titre);

    [Fact]
    public void Un_produit_abandonne_mais_ouvert_hier_est_signale_avec_retenue()
    {
        var office = Programme("Microsoft Office Professionnel Plus 2016 - fr-fr");
        Assert.Equal(NiveauAvis.PeutEtre, Un(office, Contexte(), Maintenant.AddDays(-1)).Niveau);
        Assert.Equal(NiveauAvis.Conseille, Un(office, Contexte()).Niveau);
    }

    [Fact]
    public void Cacher_des_dossiers_puis_retirer_l_outil_les_perdrait() =>
        Assert.Contains("sors ce que tu y as caché", Un(Programme("Wise Folder Hider"), Contexte()).Raison);

    [Theory]
    [InlineData("Microsoft Visual C++ 2013 Redistributable (x64) - 12.0.30501")]
    [InlineData("Realtek Audio Driver")]
    [InlineData("GService")]
    [InlineData("Epic Online Services")]
    [InlineData("EasyTuneEngineService")]
    [InlineData("Microsoft Visual Studio Installer")]
    public void Un_composant_n_est_jamais_dit_inutile(string nom)
    {
        var p = Programme(nom, @"C:\Apps\X", "12.0.30501", Maintenant.AddDays(-700));
        var contexte = Contexte(raccourcis: [@"C:\Apps\X\x.exe"], memoire: Maintenant.AddDays(-400));
        Assert.Equal(NiveauAvis.Composant, Un(p, contexte, Maintenant.AddDays(-300), 1L << 30, p with { Version = "12.0.40664" }).Niveau);
    }

    [Fact]
    public void Seul_un_correctif_de_la_meme_serie_rend_l_autre_ancien()
    {
        var python = Programme("Python 3.14.4", version: "3.14.4");
        var recent = Programme("Python 3.14.11 (64-bit)", version: "3.14.11150.0");
        Assert.Equal("Version plus ancienne", Un(python, Contexte(), null, null, recent).Titre);
        Assert.Equal(Avis.Aucun, Un(recent, Contexte(), null, null, python));
        Assert.Equal(Avis.Aucun, Un(Programme("Python 3.12.1", version: "3.12.1"), Contexte(), null, null, recent));
        Assert.Equal(Avis.Aucun, Un(Programme("Outil (x86)", version: "1.0.1"), Contexte(), null, null, Programme("Outil (x64)", version: "1.0.2")));
        Assert.Equal(Avis.Aucun, Un(python, Contexte(), Maintenant.AddDays(-2), null, recent));
    }

    [Fact]
    public void Une_mise_a_jour_ne_rajeunit_pas_un_programme_delaisse()
    {
        var dossier = Directory.CreateTempSubdirectory("hygie-avis-").FullName;
        try
        {
            Directory.SetCreationTime(dossier, Maintenant.AddDays(-900));
            var p = Programme("Outil", dossier, installe: Maintenant.AddDays(-1));
            Assert.Equal("Pas ouvert depuis 13 mois", Un(p, Contexte(), Maintenant.AddDays(-400)).Titre);
            Directory.SetCreationTime(dossier, Maintenant.AddDays(-1));
            Assert.Equal(Avis.Aucun, Un(p, Contexte(), Maintenant.AddDays(-400)));
        }
        finally { Directory.Delete(dossier); }
    }

    [Fact]
    public void Une_ouverture_se_reconnait_par_raccourci_par_identifiant_et_par_code_de_produit()
    {
        const string cle = @"Software\HygieTests-avis";
        const string code = "{C9D46F25-5F9D-4E25-B24F-BC00E9EDF529}";
        try
        {
            using var racine = Registry.CurrentUser.CreateSubKey(cle);
            using (var compte = racine.CreateSubKey(DernierUsage.CleUserAssist + @"\{G}\Count"))
                foreach (var (nom, jours) in new[] { (@"C:\Bureau\Mon éditeur.lnk", 10), ("Editeur.Suite.Texte", 20), (@"C:\Bureau\Bios.lnk", 30), (@"C:\Bureau\Vieux jeu.lnk", 40), ("Inconnu.Au.Bataillon", 1) })
                {
                    var valeur = new byte[72];
                    BitConverter.GetBytes(Maintenant.AddDays(-jours).ToFileTime()).CopyTo(valeur, 60);
                    compte.SetValue(DernierUsage.Rot13(nom), valeur, RegistryValueKind.Binary);
                }
            var ouvertures = DernierUsage.Ouvertures(racine,
            [
                new(@"C:\Bureau\Mon éditeur.lnk", @"C:\Apps\Editeur\e.exe", ""),
                new(@"C:\Menu\Texte.lnk", @"C:\Apps\Suite\texte.exe", "Editeur.Suite.Texte"),
                new(@"C:\Bureau\Bios.lnk", $@"C:\WINDOWS\Installer\{code}\Bios.exe_7C82.exe", ""),
            ]);
            Assert.Equal(4, ouvertures.Count);
            DateTime? De(string nom, string? dossier, string fin = "X") => DernierUsage.De(Programme(nom, dossier) with { CleRegistre = $@"Uninstall\{fin}" }, ouvertures);
            Assert.Equal(Maintenant.AddDays(-10), De("Éditeur", @"C:\Apps\Editeur"));
            Assert.Equal(Maintenant.AddDays(-20), De("Suite", @"C:\Apps\Suite"));
            Assert.Equal(Maintenant.AddDays(-30), De("@BIOS", null, code));
            // Raccourci supprimé depuis : reste son nom.
            Assert.Equal(Maintenant.AddDays(-40), De("Vieux jeu", null));
            Assert.Null(De("Autre", null, "{00000000-0000-0000-0000-000000000000}"));
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(cle, false); }
    }

    [Fact]
    public void Les_raccourcis_de_ce_PC_se_lisent_avec_leur_identifiant()
    {
        var lus = RaccourcisWindows.Lister(CancellationToken.None);
        Assert.All(lus, r => Assert.NotEmpty(r.Cible));
        Assert.Contains(lus, r => r.Id.Length > 0);
    }

    [Fact]
    public void Plusieurs_raisons_se_lisent_ensemble_et_un_programme_garde_se_tait()
    {
        var p = Programme("Wise Care 365", @"C:\Apps\Wise");
        var avis = Un(p, Contexte(), Maintenant.AddDays(-800));
        Assert.Equal("Pas ouvert depuis 2 ans", avis.Titre);
        Assert.Contains("ce ménage", avis.Raison);
        Assert.Equal(Avis.Aucun, Un(p, Contexte(ecartees: new() { [Examen.IdProgramme(p)] = null }), Maintenant.AddDays(-800)));
    }

    [Fact]
    public void Une_entree_sans_desinstallateur_ne_dit_que_cela()
    {
        var p = Programme("Wise Care 365", commande: @"""C:\Disparu hygie\unins.exe""");
        var avis = Un(p, Contexte(), Maintenant.AddDays(-800));
        Assert.Equal((NiveauAvis.Conseille, "Désinstallateur introuvable"), (avis.Niveau, avis.Titre));
        Assert.DoesNotContain("ménage", avis.Raison);
    }

    [Fact]
    public void Une_application_du_Store_ne_se_juge_que_sur_une_ouverture_connue()
    {
        var a = new ApplicationStore("Jeu", "Éditeur", "1.0.0.0", Maintenant.AddDays(-900), "Editeur.Jeu_1.0.0.0_x64__8wekyb3d8bbwe", @"C:\Apps\Jeu");
        Assert.Equal("Editeur.Jeu_8wekyb3d8bbwe", a.Famille);
        Assert.Equal(a.Famille, DernierUsage.Famille("Editeur.Jeu_8wekyb3d8bbwe!App"));
        Assert.Null(DernierUsage.Famille(@"C:\Dossier!\x.exe"));
        Assert.Equal(Avis.Aucun, AvisProgrammes.Donner(a, null, Contexte()));
        Assert.Equal("Pas ouverte depuis 13 mois", AvisProgrammes.Donner(a, Maintenant.AddDays(-400), Contexte()).Titre);
        Assert.Equal(Avis.Aucun, AvisProgrammes.Donner(a, Maintenant.AddDays(-400), Contexte(enService: [@"C:\Apps\Jeu\jeu.exe"])));
    }
}
