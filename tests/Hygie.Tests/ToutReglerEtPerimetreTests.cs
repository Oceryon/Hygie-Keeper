using Hygie.Coeur.Espace;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Supervision;
using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

public sealed class ToutReglerEtPerimetreTests : IDisposable
{
    private readonly string _bac = Directory.CreateTempSubdirectory("hygie-perimetre-").FullName;

    public void Dispose() => Directory.Delete(_bac, recursive: true);

    private string Fichier(string relatif, int taille = 5000)
    {
        var chemin = Path.Combine(_bac, relatif);
        Directory.CreateDirectory(Path.GetDirectoryName(chemin)!);
        File.WriteAllBytes(chemin, Enumerable.Repeat((byte)7, taille).ToArray());
        return chemin;
    }

    private IReadOnlyList<GroupeDoublons> Doublons(string racine, string[] jamais, string[] donnees) =>
        AnalyseEspace.ChercherDoublons(racine, 1000, new PerimetrePersonnel(racine, jamais, donnees), null, CancellationToken.None);

    [Fact]
    public void Les_exemplaires_des_programmes_ne_sont_jamais_des_doublons()
    {
        var a = Fichier(@"Mes documents\rapport.bin");
        var b = Fichier(@"Mes documents\vieux\rapport.bin");
        Fichier(@"Programmes\Atelier\bibliotheque.dll");
        Fichier(@"Programmes\Lecteur\bibliotheque.dll");
        Fichier(@"Donnees\Atelier\cache.bin");
        Fichier(@"Mes documents\projet\.git\objet.bin");
        Fichier(@"Mes documents\projet\node_modules\paquet.bin");
        string programmes = Path.Combine(_bac, "Programmes"), donnees = Path.Combine(_bac, "Donnees");

        var groupe = Assert.Single(Doublons(_bac, [programmes], [donnees]));

        Assert.Equal(new[] { a, b }.Order(), groupe.Chemins.Order());
    }

    [Fact]
    public void Choisir_expres_un_dossier_de_donnees_le_fait_regarder_mais_jamais_un_programme()
    {
        Fichier(@"Programmes\Atelier\a.dll");
        Fichier(@"Programmes\Lecteur\a.dll");
        Fichier(@"Donnees\x\cache.bin");
        Fichier(@"Donnees\y\cache.bin");
        string programmes = Path.Combine(_bac, "Programmes"), donnees = Path.Combine(_bac, "Donnees");

        Assert.Single(Doublons(donnees, [programmes], [donnees]));
        Assert.Empty(Doublons(programmes, [programmes], [donnees]));
        Assert.Empty(Doublons(Path.Combine(programmes, "Atelier"), [programmes], [donnees]));
    }

    [Fact]
    public void Un_dossier_cache_ou_exclu_n_est_pas_regarde()
    {
        Fichier(@"visible\a.bin");
        File.SetAttributes(Path.GetDirectoryName(Fichier(@"cache\a.bin"))!, FileAttributes.Directory | FileAttributes.Hidden);
        Assert.Empty(Doublons(_bac, [], []));
    }

    [Fact]
    public void Windows_et_les_programmes_sont_hors_du_perimetre_de_ce_pc()
    {
        var perimetre = PerimetrePersonnel.DuPc(@"C:\");
        Assert.True(perimetre.EcarteRacine(Environment.SystemDirectory));
        Assert.True(perimetre.EcarteRacine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Atelier")));
        Assert.True(perimetre.EcarteRacine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)));
        // Un programme mal inscrit ne doit pas faire écarter tout le dossier personnel.
        Assert.False(perimetre.EcarteRacine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
        Assert.False(perimetre.EcarteRacine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)));
    }

    [Theory]
    [InlineData(@"D:\Jeux\Boussole", true)]
    [InlineData(@"D:\", false)]
    [InlineData(@"C:\Users", false)]
    [InlineData("Boussole", false)]
    [InlineData("", false)]
    public void Un_dossier_d_installation_trop_large_ne_dit_rien(string dossier, bool vaut) =>
        Assert.Equal(vaut, PerimetrePersonnel.EstUneInstallation(dossier));

    [Theory]
    [InlineData("photo (1)", true)]
    [InlineData("photo - Copie", true)]
    [InlineData("photo - Copie (2)", true)]
    [InlineData("Copie de photo", true)]
    [InlineData("photo - Copy", true)]
    [InlineData("photo_copy", true)]
    [InlineData("photo", false)]
    [InlineData("Copieur", false)]
    [InlineData("Été (2024)", false)]
    public void Une_copie_se_reconnait_a_son_nom(string nom, bool copie) =>
        Assert.Equal(copie, OrdreExemplaires.EstUneCopie($@"D:\Photos\{nom}.jpg"));

    [Fact]
    public void Le_premier_exemplaire_est_celui_a_garder()
    {
        var dates = new Dictionary<string, DateTime>
        {
            [@"D:\Téléchargements\plage.jpg"] = new(2020, 1, 1),
            [@"D:\Photos\plage (1).jpg"] = new(2021, 1, 1),
            [@"D:\Archives\plage.jpg"] = new(2024, 1, 1),
            [@"D:\Photos\plage.jpg"] = new(2022, 1, 1),
            // La vieille copie de sauvegarde, à la racine d'un disque : plus ancienne, mais pas rangée.
            [@"C:\Ancien disque\plage.jpg"] = new(2015, 1, 1),
        };
        Assert.Equal([@"D:\Photos\plage.jpg", @"D:\Photos\plage (1).jpg", @"C:\Ancien disque\plage.jpg", @"D:\Archives\plage.jpg", @"D:\Téléchargements\plage.jpg"],
            OrdreExemplaires.Ranger(dates.Keys, @"D:\Téléchargements", [@"D:\Photos"], c => dates[c]));
    }

    // --- Tout régler ---

    private sealed class Essai(string id, int nombre, bool cochee = true, bool admin = false, params string[] bloquants) : ICategorieNettoyage
    {
        public int Nettoyages;
        public string Id => id;
        public string Nom => id;
        public string Description => "";
        public string Groupe => "";
        public bool CocheeParDefaut => cochee;
        public bool NecessiteAdmin => admin;
        public bool ExigeFermeture => false;
        public bool EstPresente => true;
        public IReadOnlyList<string> ProcessusBloquants => bloquants;
        public ResultatAnalyse Analyser(CancellationToken jeton) => new(10 * nombre, nombre, []);
        public ResultatNettoyage Nettoyer(ResultatAnalyse analyse, JournalNettoyage? journal, CancellationToken jeton)
        {
            Nettoyages++;
            return new(analyse.Nombre, 0, analyse.Taille);
        }
    }

    [Fact]
    public void L_apercu_dit_exactement_ce_que_le_passage_fera()
    {
        var ouvert = System.Diagnostics.Process.GetCurrentProcess().ProcessName;
        Essai temp = new("temp", 3), vide = new("vide", 0), decochee = new("decochee", 5), horsDefaut = new("cookies", 5, cochee: false),
            admin = new("admin", 5, admin: true), bloquee = new("bloquee", 5, true, false, ouvert);
        Essai[] toutes = [temp, vide, decochee, horsDefaut, admin, bloquee];
        var cases = new Dictionary<string, bool> { ["decochee"] = false, ["cookies"] = true };

        var apercu = NettoyageAutomatique.Apercevoir(toutes, estAdmin: false, CancellationToken.None, cases);

        Assert.Equal([temp], apercu.Categories);
        Assert.Equal((30, 3), (apercu.Octets, apercu.Elements));
        Assert.Contains("bloquee", Assert.Single(apercu.Sautees));
        Assert.All(toutes, c => Assert.Equal(0, c.Nettoyages));

        var bilan = NettoyageAutomatique.Executer(toutes, estAdmin: false, null, CancellationToken.None, cases);
        Assert.Equal((apercu.Octets, apercu.Elements), (bilan.Octets, bilan.Elements));
        Assert.Equal(apercu.Sautees, bilan.Sautees);
    }

    // --- Outils de Windows ---

    [Fact]
    public void Un_point_de_restauration_dit_s_il_est_neuf()
    {
        DateTime hier = new(2026, 12, 19, 22, 5, 0), maintenant = new(2026, 12, 20, 21, 30, 0);
        Assert.Equal("Point de restauration créé (21:30).", PointDeRestauration.Conclure(null, hier, maintenant));
        Assert.Equal("Point de restauration créé (21:30).", PointDeRestauration.Conclure(null, null, maintenant));
        Assert.Contains("celui du 19/12 à 22:05 sert encore", PointDeRestauration.Conclure(null, hier, hier));
        Assert.Equal("Aucun point de restauration créé. Coupée.", PointDeRestauration.Conclure("Coupée.", hier, hier));
    }

    [Fact]
    public void La_conclusion_de_sfc_suit_son_dernier_pourcentage()
    {
        var sortie = "\r\r\nDébut de l'analyse du système.\r\r\n\r\r\nLa vérification 12% est terminée.\rLa vérification 100% est terminée.\r\r\n\r\r\n"
            + "Le programme a trouvé des fichiers endommagés\r\r\net les a réparés.\r\r\n";
        Assert.Equal("Le programme a trouvé des fichiers endommagés et les a réparés.", OutilsWindows.Conclusion(sortie));
        Assert.Equal("", OutilsWindows.Conclusion("La vérification 40% est terminée."));
        Assert.Equal("Refusé.", OutilsWindows.Conclusion("Refusé.\r\n"));
    }

    [Fact]
    public async Task La_sortie_de_sfc_se_lit_accents_compris()
    {
        // Sans les droits d'administrateur, sfc refuse aussitôt et ne touche à rien ; avec, « /? » suffit.
        var (_, sortie) = await OutilsWindows.ExecuterAsync("sfc.exe", "/?", TimeSpan.FromSeconds(30), page: System.Text.Encoding.Unicode);
        Assert.Contains("sfc", sortie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain('\0', sortie);
    }

    // --- Mots de passe refusés ---

    [Theory]
    [InlineData("-", "-1073740928", "2", "-", "Code PIN refusé sur ce PC", "Au clavier de ce PC")]
    [InlineData("-", "", "", "", "Mot de passe ou code PIN refusé sur ce PC", "")]
    [InlineData("camille", "-1073741718", "7", "127.0.0.1", "Mot de passe refusé pour camille", "Au clavier de ce PC")]
    [InlineData("admin", "3221225572", "3", "192.0.2.7", "Compte inconnu pour admin", "Depuis le réseau, par 192.0.2.7.")]
    [InlineData("camille", "3221225578", "10", "192.0.2.7", "Mot de passe refusé pour camille", "Par le Bureau à distance, depuis 192.0.2.7.")]
    [InlineData("camille", "0", "3", "-", "Mot de passe refusé pour camille", "")]
    public void Un_refus_dit_quoi_et_d_ou(string compte, string raison, string genre, string origine, string titre, string detail)
    {
        var vu = CatalogueSupervision.Refus(compte, raison, genre, origine);
        Assert.Equal(titre, vu.Titre);
        Assert.StartsWith(detail, vu.Detail);
        Assert.Equal(detail.Length == 0, vu.Detail.Length == 0);
    }

    [Fact]
    public void Un_fait_repete_ne_prend_qu_une_ligne()
    {
        Evenement E(int minute, string titre, string detail = "") => new(new(2026, 12, 19, 10, minute, 0), "echecs", Gravite.Attention, titre, detail);
        Evenement[] memes = [E(3, "Code PIN refusé sur ce PC", "Au clavier."), E(2, "Code PIN refusé sur ce PC", "Au clavier."), E(1, "Code PIN refusé sur ce PC", "Au clavier.")];

        Assert.Equal("Code PIN refusé sur ce PC (3 fois)\nAu clavier.", Evenement.Resumer(memes));
        Assert.Equal((memes[0], 3), Assert.Single(Evenement.Regrouper(memes)));
        Assert.Equal("Code PIN refusé sur ce PC (3 fois)\nAutre", Evenement.Resumer([.. memes, E(0, "Autre", "Détail")]));
    }
}
