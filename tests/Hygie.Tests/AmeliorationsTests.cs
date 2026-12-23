using Hygie.Coeur.Espace;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Protection;
using Hygie.Coeur.Registre;
using Hygie.Coeur.Suggestions;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.Tests;

/// <summary>Améliorations des v1.11 et v1.12 : corbeille dans l'historique, raccourcis cassés, fichiers d'état abîmés, journaux bornés.</summary>
[Collection("Sauvegardes")]
public sealed class AmeliorationsTests : IDisposable
{
    private readonly string _bac = Path.Combine(Path.GetTempPath(), "Hygie.Tests", Guid.NewGuid().ToString("N"));
    private readonly string _cheminCle = @"Software\Hygie.Tests\" + Guid.NewGuid().ToString("N");
    private readonly string _ancienJournal = MisesAJourPlanifiees.Journal;
    private readonly string _anciennesExclusions = Exclusions.Fichier;

    public AmeliorationsTests()
    {
        Directory.CreateDirectory(_bac);
        Exclusions.Fichier = Path.Combine(_bac, "exclusions.txt");
    }

    public void Dispose()
    {
        MisesAJourPlanifiees.Journal = _ancienJournal;
        Exclusions.Fichier = _anciennesExclusions;
        Registry.CurrentUser.DeleteSubKeyTree(_cheminCle, throwOnMissingSubKey: false);
        Directory.Delete(_bac, recursive: true);
    }

    private string Chemin(string nom) => Path.Combine(_bac, nom);

    // --- Journaux ---

    [Fact]
    public void Un_envoi_a_la_Corbeille_se_retrouve_dans_l_historique_sans_compter_de_place_liberee()
    {
        JournalNettoyage.NoterCorbeille("Espace disque", [(@"C:\Films\vacances.mkv", 5000), (@"C:\Films\autre.mkv", 700)], _bac);

        var passage = Assert.Single(LectureJournaux.Lister(_bac));
        Assert.Equal("Espace disque, vers la Corbeille", passage.Origine);
        Assert.Equal((2, 0, 0L), (passage.Supprimes, passage.Ignores, passage.Octets));
        var ligne = Assert.Single(LectureJournaux.Chercher("vacances", _bac));
        Assert.Equal(("corbeille", 5000L), (ligne.Etat, ligne.Octets));
    }

    [Fact]
    public void Un_envoi_vide_ne_laisse_pas_de_journal()
    {
        JournalNettoyage.NoterCorbeille("Espace disque", [], _bac);
        Assert.Empty(LectureJournaux.Lister(_bac));
    }

    [Fact]
    public void Deux_envois_dans_la_meme_seconde_gardent_toutes_leurs_lignes()
    {
        JournalNettoyage.NoterCorbeille("Espace disque", [(@"C:\un.txt", 1)], _bac);
        JournalNettoyage.NoterCorbeille("Suggestions", [(@"C:\deux.txt", 2)], _bac);

        Assert.Single(LectureJournaux.Chercher("un.txt", _bac));
        Assert.Single(LectureJournaux.Chercher("deux.txt", _bac));
    }

    [Fact]
    public void Les_journaux_de_plus_d_un_an_s_effacent_et_les_autres_fichiers_restent()
    {
        var maintenant = new DateTime(2026, 12, 15);
        var vieux = Chemin("nettoyage-20251201-080000.log");
        var recent = Chemin("nettoyage-20260101-080000.log");
        var autre = Chemin("notes.log");
        foreach (var f in new[] { vieux, recent, autre })
            File.WriteAllText(f, "x");

        JournalNettoyage.Oublier(_bac, maintenant);

        Assert.False(File.Exists(vieux));
        Assert.True(File.Exists(recent));
        Assert.True(File.Exists(autre));
    }

    [Fact]
    public async Task Le_journal_des_mises_a_jour_reste_borne_et_garde_ses_dernieres_lignes()
    {
        MisesAJourPlanifiees.Journal = Chemin("maj.log");
        File.WriteAllLines(MisesAJourPlanifiees.Journal, Enumerable.Range(0, 20_000).Select(i => $"{i:D6} une ligne de journal assez longue"));
        Assert.True(new FileInfo(MisesAJourPlanifiees.Journal).Length > MisesAJourPlanifiees.TailleMaximale);

        await MisesAJourPlanifiees.ExecuterAsync(new([]));

        var lignes = File.ReadAllLines(MisesAJourPlanifiees.Journal);
        Assert.Equal(10_001, lignes.Length);
        Assert.StartsWith("010000", lignes[0]);
        Assert.Contains("Rien à faire", lignes[^1]);
    }

    // --- Raccourcis ---

    private (FileInfo, string) Raccourci(string nom, string cible)
    {
        File.WriteAllText(Chemin(nom), "lnk");
        return (new FileInfo(Chemin(nom)), cible);
    }

    [Fact]
    public void Seuls_les_raccourcis_dont_la_cible_a_vraiment_disparu_sont_proposes()
    {
        File.WriteAllText(Chemin("present.exe"), "x");
        var s = Assert.Single(Examen.Raccourcis(
        [
            Raccourci("Casse.lnk", Chemin("disparu.exe")),
            Raccourci("Bon.lnk", Chemin("present.exe")),
            Raccourci("Reseau.lnk", @"\\serveur\partage\outil.exe"),
            Raccourci("Page.lnk", "https://exemple.fr"),
        ]));

        Assert.Equal("Casse", Assert.Single(s.Elements).Nom);
        Assert.True(s.Jetable);
    }

    [Fact]
    public void Les_vrais_raccourcis_de_Windows_se_lisent_sans_etre_modifies()
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        foreach (var nom in new[] { "disparu", "present" })
        {
            var lien = shell.CreateShortcut(Chemin(nom + ".lnk"));
            lien.TargetPath = Chemin(nom + ".exe");
            lien.Save();
        }
        File.WriteAllText(Chemin("present.exe"), "x");
        File.WriteAllText(Chemin("abime.lnk"), "ceci n'est pas un raccourci");
        var avant = File.GetLastWriteTimeUtc(Chemin("disparu.lnk"));

        var s = Assert.Single(Examen.Raccourcis(Examen.LireRaccourcis([_bac], CancellationToken.None)));

        Assert.Equal("disparu", Assert.Single(s.Elements).Nom);
        Assert.Equal(avant, File.GetLastWriteTimeUtc(Chemin("disparu.lnk")));
    }

    [Fact]
    public void Un_raccourci_exclu_n_est_pas_propose()
    {
        var r = Raccourci("Casse.lnk", Chemin("disparu.exe"));
        File.WriteAllLines(Exclusions.Fichier, [r.Item1.FullName]);
        Assert.Empty(Examen.Raccourcis([r]));
    }

    // --- Caches de développement ---

    [Fact]
    public void Les_caches_de_developpement_sont_decoches()
    {
        var caches = CatalogueNettoyage.Toutes().Where(c => c.Groupe == "Développement").ToList();
        Assert.Equal(["npm", "pip", "nuget"], caches.Select(c => c.Id));
        Assert.All(caches, c => Assert.False(c.CocheeParDefaut));
    }

    // --- Fichiers d'état abîmés ---

    private string Protection(params string[] dossiers)
    {
        var etat = Chemin("protection.json");
        var g = new GestionnaireProtection(etat);
        g.DefinirMotDePasse("cheval-batterie");
        foreach (var d in dossiers)
            g.Proteger(Directory.CreateDirectory(Chemin(d)).FullName, masquer: true, verrouiller: false);
        return etat;
    }

    [Fact]
    public void Une_protection_abimee_reprend_sa_copie()
    {
        var etat = Protection("secret");
        File.WriteAllText(etat, "{ \"Sel\": ");

        var g = new GestionnaireProtection(etat);
        Assert.Equal(Chemin("secret"), Assert.Single(g.Dossiers).Chemin);
        Assert.Contains("copie", g.Avarie);
        Assert.True(g.Ouvrir("cheval-batterie"));
        g.Retirer(g.Dossiers[0]);
        Assert.Null(g.Avarie);
        Assert.True(File.Exists(etat + ".abime"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{}")]
    public void Sans_copie_lisible_l_avarie_est_dite_et_un_nouveau_mot_de_passe_repart(string contenu)
    {
        var etat = Protection();
        File.WriteAllText(etat, contenu);
        File.WriteAllText(etat + ".copie", contenu);

        var g = new GestionnaireProtection(etat);
        Assert.False(g.EstConfigure);
        Assert.Contains("icacls", g.Avarie);
        g.DefinirMotDePasse("nouveau-mot-de-passe");
        Assert.Null(g.Avarie);
        Assert.True(new GestionnaireProtection(etat).Ouvrir("nouveau-mot-de-passe"));
    }

    [Fact]
    public void Des_reglages_abimes_sont_mis_de_cote_et_annuler_rend_la_main_a_Windows()
    {
        using var racine = Registry.CurrentUser.CreateSubKey(_cheminCle);
        var fichier = Chemin("reglages.json");
        var g = new GestionnaireReglages(new SourcesRegistre(racine, racine), fichier);
        var reglage = new Reglage("essai", "g", "n", "d", [new ValeurReglage(false, "Cle", "Valeur", 0, 1)]);
        g.Appliquer(reglage);
        File.WriteAllText(fichier, "pas du JSON");

        Assert.False(g.EstMemorise(reglage));
        g.Annuler(reglage);

        using var cle = racine.OpenSubKey("Cle");
        Assert.Null(cle?.GetValue("Valeur"));
        Assert.Equal("pas du JSON", File.ReadAllText(fichier + ".abime"));
    }

    // --- v1.12 : cases du Nettoyage ---

    private CategorieDossiers Categorie(string id, bool cochee)
    {
        File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(Chemin(id)).FullName, "f.tmp"), new byte[10]);
        return new CategorieDossiers(id, id, "", "g", () => [new CibleDossier(Chemin(id))], cochee);
    }

    [Fact]
    public void Le_passage_hebdomadaire_respecte_les_cases_decochees_et_n_en_ajoute_aucune()
    {
        var categories = new[] { Categorie("gardee", true), Categorie("decochee", true), Categorie("ajoutee", false) };

        NettoyageAutomatique.Executer(categories, estAdmin: false, null, CancellationToken.None,
            new Dictionary<string, bool> { ["decochee"] = false, ["ajoutee"] = true });

        Assert.False(File.Exists(Path.Combine(Chemin("gardee"), "f.tmp")));
        Assert.True(File.Exists(Path.Combine(Chemin("decochee"), "f.tmp")));
        Assert.True(File.Exists(Path.Combine(Chemin("ajoutee"), "f.tmp")));
    }

    // --- v1.12 : dernière ouverture et taille ---

    private static ProgrammeInstalle Programme(string? dossier, long? taille = null, string cle = "k") =>
        new("Outil", null, null, null, taille, dossier, "x.exe", PorteeInstallation.Machine, cle);

    [Fact]
    public void La_derniere_ouverture_est_la_plus_recente_de_Windows_et_de_Steam()
    {
        var dossier = Directory.CreateDirectory(Chemin("outil")).FullName;
        var ouvertures = new Dictionary<string, DateTime> { [Path.Combine(dossier, "outil.exe")] = new(2026, 5, 1) };

        Assert.Equal(new DateTime(2026, 5, 1), DernierUsage.Derniere(Programme(dossier), ouvertures, null));
        Assert.Equal(new DateTime(2026, 6, 1), DernierUsage.Derniere(Programme(dossier), ouvertures, new JeuSteam("1", new(2026, 6, 1), 0)));
        Assert.Null(DernierUsage.Derniere(Programme(null) with { Nom = "Autre" }, ouvertures, null));
    }

    [Theory]
    [InlineData(@"outil\bin\app.exe", true)]
    [InlineData(@"outil\icone.ico", false)]
    [InlineData(@"Package Cache\{1}\setup.exe", false)]
    public void Un_dossier_non_declare_se_lit_dans_l_icone_du_programme(string icone, bool attendu)
    {
        var p = Programme(null) with { Icone = Chemin(icone) };
        var ouvertures = new Dictionary<string, DateTime> { [Chemin(icone)] = new(2026, 5, 1) };
        Assert.Equal(attendu ? new DateTime(2026, 5, 1) : null, DernierUsage.De(p, ouvertures));
    }

    [Fact]
    public void Un_programme_lance_d_ailleurs_se_reconnait_a_son_nom_exact()
    {
        var ouvertures = new Dictionary<string, DateTime> { [@"C:\Ailleurs\outil.exe"] = new(2026, 5, 1), [@"C:\Ailleurs\outilleur.exe"] = new(2026, 6, 1) };
        Assert.Equal(new DateTime(2026, 5, 1), DernierUsage.De(Programme(Chemin("declare")), ouvertures));
    }

    [Fact]
    public void Une_taille_absente_se_pese_sauf_dans_un_dossier_de_Windows()
    {
        var dossier = Directory.CreateDirectory(Chemin("outil")).FullName;
        File.WriteAllBytes(Path.Combine(dossier, "a.bin"), new byte[300]);

        Assert.Equal(300, DernierUsage.Taille(Programme(dossier), null, CancellationToken.None));
        Assert.Equal(7, DernierUsage.Taille(Programme(dossier, 7), null, CancellationToken.None));
        Assert.Equal(900, DernierUsage.Taille(Programme(dossier, 7), new JeuSteam("1", null, 900), CancellationToken.None));
        Assert.Null(DernierUsage.Taille(Programme(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)), null, CancellationToken.None));
        Assert.Null(DernierUsage.Taille(Programme(Chemin("disparu")), null, CancellationToken.None));
    }

    // --- v1.12 : types de fichiers ---

    [Fact]
    public void L_analyse_repartit_la_place_par_type_sans_rien_perdre()
    {
        foreach (var (nom, taille) in new[] { ("film.MKV", 500), ("clip.mp4", 100), ("photo.jpg", 50), ("sans", 5), ("x.inconnu", 7) })
            File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(Chemin("medias")).FullName, nom), new byte[taille]);

        var resultat = AnalyseEspace.Analyser(Chemin("medias"), 10, null, CancellationToken.None);

        Assert.Equal(["Vidéos", "Images et photos", "Autres"], resultat.Types.Select(t => t.Nom));
        Assert.Equal([".mkv", ".mp4"], resultat.Types[0].Extensions);
        Assert.Contains("sans extension", resultat.Types[2].Extensions);
        Assert.Equal(resultat.Total, resultat.Types.Sum(t => t.Taille));
        Assert.Equal(resultat.Fichiers, resultat.Types.Sum(t => t.Fichiers));
    }

    // --- v1.12 : identité des programmes actifs ---

    [Fact]
    public void Un_programme_actif_donne_son_emplacement_et_un_processus_disparu_garde_son_nom()
    {
        var moi = Environment.ProcessId;
        var identites = new IdentitesProgrammes();

        Assert.Equal(Environment.ProcessPath, identites.Lire(new EtatProgramme("moi", 0, 0, 1, moi)).Chemin, ignoreCase: true);
        Assert.Equal(new IdentiteProgramme("fantome", null), identites.Lire(new EtatProgramme("fantome", 0, 0, 1, int.MaxValue - 1)));
    }
}
