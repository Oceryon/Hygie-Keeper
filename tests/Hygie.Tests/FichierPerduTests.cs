using System.Text;
using Hygie.Coeur.Sauvegarde;

namespace Hygie.Tests;

public sealed class FichierPerduTests : IDisposable
{
    private readonly string _racine = Directory.CreateTempSubdirectory("hygie-perdu-").FullName;
    private static readonly DateTime Jour = new(2026, 12, 20, 10, 30, 0);

    public void Dispose() => Directory.Delete(_racine, recursive: true);

    private string Poser(string chemin, string texte = "contenu")
    {
        var complet = Path.Combine(_racine, chemin);
        Directory.CreateDirectory(Path.GetDirectoryName(complet)!);
        File.WriteAllText(complet, texte);
        return complet;
    }

    private static byte[] Fiche(string origine, long version = 2)
    {
        var texte = Encoding.Unicode.GetBytes(origine + "\0");
        return [.. BitConverter.GetBytes(version), .. BitConverter.GetBytes(7L), .. BitConverter.GetBytes(Jour.ToFileTime()), .. version == 2 ? BitConverter.GetBytes(origine.Length + 1) : [], .. version == 2 ? texte : [.. texte, .. new byte[520 - texte.Length]]];
    }

    // --- La Corbeille ---

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Une_fiche_de_la_Corbeille_dit_d_ou_vient_le_fichier(long version) =>
        Assert.Equal((@"C:\Users\moi\Documents\lettre à Éric.docx", Jour), FichierPerdu.LireFiche(Fiche(@"C:\Users\moi\Documents\lettre à Éric.docx", version)));

    [Fact]
    public void Une_fiche_abimee_ou_piegee_est_laissee()
    {
        Assert.Null(FichierPerdu.LireFiche(new byte[12]));
        Assert.Null(FichierPerdu.LireFiche(new byte[40]));
        Assert.Null(FichierPerdu.LireFiche(Fiche("relatif.txt")));
        Assert.Null(FichierPerdu.LireFiche(Fiche(@"\\serveur\partage\lettre.docx")));
        Assert.Null(FichierPerdu.LireFiche(Fiche(@"C:\x.txt", 9)));
        var futur = Fiche(@"C:\x.txt");
        BitConverter.GetBytes(long.MaxValue).CopyTo(futur, 16);
        Assert.Null(FichierPerdu.LireFiche(futur));
    }

    [Fact]
    public void Un_fichier_se_trouve_aussi_dans_un_dossier_jete()
    {
        File.WriteAllBytes(Path.Combine(_racine, "$IA1.docx"), Fiche(@"C:\moi\lettre.docx")); Poser("$RA1.docx");
        File.WriteAllBytes(Path.Combine(_racine, "$IB2"), Fiche(@"C:\moi\Impôts")); Poser(@"$RB2\2025\lettre du fisc.pdf");
        // La fiche d'un élément déjà vidé reste parfois.
        File.WriteAllBytes(Path.Combine(_racine, "$IC3.docx"), Fiche(@"C:\moi\lettre perdue.docx"));
        var trouves = FichierPerdu.DansLaCorbeille(_racine, "LETTRE", default).OrderBy(p => p.Nom).ToList();
        Assert.Equal([@"C:\moi\Impôts\2025\lettre du fisc.pdf", @"C:\moi\lettre.docx"], trouves.Select(p => p.Origine));
        Assert.All(trouves, p => Assert.Equal(Jour, p.Date));
        // Le nom du dossier jeté compte aussi.
        Assert.Single(FichierPerdu.DansLaCorbeille(_racine, "impots", default));
    }

    // --- Ce que les logiciels gardent ---

    [Fact]
    public void Un_document_jamais_enregistre_se_montre_quoi_qu_on_cherche()
    {
        Poser(@"local\Microsoft\Office\UnsavedFiles\Document1((Unsaved-3098)).asd");
        Poser(@"loin\Microsoft\Word\Rapport((Autosaved-31)).asd"); Poser(@"loin\Microsoft\Word\STARTUP\modele.docx"); Poser(@"loin\Microsoft\Excel\Excel15.xlb");
        List<Piste> Chercher(string mot) => [.. FichierPerdu.Recuperations(Path.Combine(_racine, "local"), Path.Combine(_racine, "loin"), mot, default)];
        Assert.Equal("Document1.asd", Assert.Single(Chercher("facture")).Nom);
        Assert.Equal(["Document1.asd", "Rapport.asd"], Chercher("rapport").Select(p => p.Nom));
        Assert.Equal(2, Chercher("").Count);
    }

    [Fact]
    public void Le_dernier_enregistrement_d_un_editeur_se_retrouve_par_le_nom_du_fichier()
    {
        Poser(@"h\1a\entries.json", """{"version":1,"resource":"file:///c%3A/Projets/m%C3%A9t%C3%A9o/plan.md","entries":[{"id":"aa.md","timestamp":1766000000000},{"id":"bb.md","timestamp":1766100000000}]}""");
        Poser(@"h\1a\aa.md"); Poser(@"h\1a\bb.md", "le dernier");
        // Un nom qui remonte ailleurs, un partage du réseau, un fichier abîmé.
        Poser(@"h\2b\entries.json", """{"resource":"file:///c%3A/plan.md","entries":[{"id":"..\\1a\\aa.md","timestamp":1}]}""");
        Poser(@"h\3c\entries.json", """{"resource":"file://serveur/partage/plan.md","entries":[{"id":"aa.md","timestamp":1}]}""");
        Poser(@"h\4d\entries.json", "{");
        Poser(@"h\5e\entries.json", """{"resource":"file:///c%3A/plan.md","entries":[]}""");
        var p = Assert.Single(FichierPerdu.HistoriqueEditeur(Path.Combine(_racine, "h"), "Éditeur", "meteo plan", default));
        Assert.Equal((@"c:\Projets\météo\plan.md", "bb.md"), (p.Origine, Path.GetFileName(p.Chemin)));
        Assert.Single(FichierPerdu.HistoriqueEditeur(Path.Combine(_racine, "h"), "Éditeur", "plan", default));
    }

    // --- Ailleurs ---

    [Fact]
    public void Sur_le_PC_les_donnees_des_logiciels_ne_se_cherchent_pas()
    {
        Poser(@"Documents\notes.txt"); Poser(@"AppData\Local\notes.txt"); Poser(@"projet\node_modules\notes.txt"); Poser(@".outil\notes.txt");
        Assert.EndsWith(@"Documents\notes.txt", Assert.Single(FichierPerdu.SurLePc([_racine], "notes", default)).Chemin);
    }

    [Fact]
    public void Les_fichiers_temporaires_ne_se_lisent_qu_en_surface()
    {
        Poser(@"t\note.docx"); Poser(@"t\A1\note 2.docx"); Poser(@"t\A1\B\note 3.docx"); Poser(@"t\note vide.docx", "");
        Assert.Equal(["note 2.docx", "note.docx"], FichierPerdu.Temporaires([(Path.Combine(_racine, "t"), 1)], "note", default).Select(p => p.Nom).Order());
    }

    [Fact]
    public void L_Historique_des_fichiers_rend_le_chemin_d_origine()
    {
        Assert.Equal(@"E:\FileHistory\moi\PC\Data", FichierPerdu.DossierHistorique("<Config xmlns=\"x\"><Target><TargetBackupStorePath>E:\\FileHistory\\moi\\PC\\Data</TargetBackupStorePath></Target></Config>"));
        Assert.Null(FichierPerdu.DossierHistorique("<Config>"));
        Assert.Null(FichierPerdu.DossierHistorique("<Config/>"));
        Poser(@"Data\C\Users\moi\lettre (2026_12_24 09_10_11 UTC).docx"); Poser(@"Data\C\Users\moi\sans extension (2026_12_24 09_10_11 UTC)"); Poser(@"Data\$OF\1\lettre.docx");
        Assert.Equal([@"C:\Users\moi\lettre.docx"], FichierPerdu.DansLHistorique(Path.Combine(_racine, "Data"), "lettre", default).Select(p => p.Origine));
        Assert.Equal([@"C:\Users\moi\sans extension"], FichierPerdu.DansLHistorique(Path.Combine(_racine, "Data"), "extension", default).Select(p => p.Origine));
    }

    /// <summary>Un instantané se lit comme un disque de plus : ce qui n'a pas changé depuis n'est pas une ancienne version.</summary>
    [Fact]
    public void Un_instantane_ne_montre_que_ce_qui_a_change()
    {
        var disque = Path.Combine(_racine, "disque") + @"\";
        foreach (var i in new[] { "un", "deux" })
            foreach (var (nom, texte) in new[] { ("lettre pareille.txt", "a"), ("lettre changée.txt", "avant"), ("lettre effacée.txt", "b") })
                File.SetLastWriteTime(Poser($@"{i}\moi\{nom}", texte), Jour);
        File.SetLastWriteTime(Poser(@"disque\moi\lettre pareille.txt", "a"), Jour);
        Poser(@"disque\moi\lettre changée.txt", "après");
        var instantanes = new[] { "un", "deux" }.Select(i => new FichierPerdu.Instantane(Path.Combine(_racine, i) + @"\", disque, Jour));
        var trouves = FichierPerdu.DansLesInstantanes(instantanes, [disque + "moi"], "lettre", default).ToList();
        // Les deux instantanés portent la même version : elle ne se montre qu'une fois.
        Assert.Equal([disque + @"moi\lettre changée.txt", disque + @"moi\lettre effacée.txt"], trouves.Select(p => p.Origine).Order());
    }

    // --- Rendre ---

    [Fact]
    public void La_place_d_origine_n_ouvre_pas_les_dossiers_du_systeme()
    {
        string? Vers(string origine, LieuPerdu lieu = LieuPerdu.Corbeille) => FichierPerdu.Destination(new(lieu, "x", @"C:\c", origine, Jour, 1));
        var profil = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.Equal(profil + @"\Documents\x.docx", Vers(profil + @"\Documents\x.docx"));
        Assert.Null(Vers(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + @"\System32\x.dll"));
        Assert.Null(Vers(profil + @"\Documents\..\..\..\Windows\x.dll"));
        Assert.Null(Vers(Environment.GetFolderPath(Environment.SpecialFolder.Startup) + @"\x.lnk"));
        Assert.Null(Vers(@"\\serveur\partage\x"));
        Assert.Null(Vers(""));
        Assert.Null(Vers(profil + @"\x.docx", LieuPerdu.SurLePc));
    }

    [Fact]
    public void Rendre_recopie_sans_rien_ecraser()
    {
        var copie = Poser("$R1.txt", "retrouvé");
        var cible = Poser(@"Documents\lettre.txt", "nouveau");
        var pose = FichierPerdu.Rendre(new(LieuPerdu.Corbeille, "lettre.txt", copie, cible, Jour, 8), cible);
        Assert.Equal(("nouveau", "retrouvé", true), (File.ReadAllText(cible), File.ReadAllText(pose), File.Exists(copie)));
    }

    [Fact]
    public void Les_pistes_les_plus_sures_viennent_d_abord_et_chaque_lieu_a_sa_part()
    {
        var pistes = Enumerable.Range(0, 100).Select(i => new Piste(LieuPerdu.Temporaire, $"{i}", "", "", Jour.AddMinutes(i), 1)).Append(new(LieuPerdu.Corbeille, "c", "", "", Jour, 1)).ToList();
        var e = FichierPerdu.Reunir(pistes, []);
        Assert.Equal((101, 61, "c", "99"), (e.Total, e.Pistes.Count, e.Pistes[0].Nom, e.Pistes[1].Nom));
    }

    [EssaiReel]
    public void La_recherche_sur_ce_PC_aboutit()
    {
        long depart = System.Diagnostics.Stopwatch.GetTimestamp();
        var e = FichierPerdu.Chercher("hygie", null, default);
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "perdu-reel.txt"), $"{System.Diagnostics.Stopwatch.GetElapsedTime(depart)} {string.Join(", ", e.Pistes.GroupBy(p => p.Lieu).Select(g => $"{g.Key} {g.Count()}"))} {string.Join(" | ", e.NonLus)}");
        Assert.True(e.Total > 0);
    }
}
