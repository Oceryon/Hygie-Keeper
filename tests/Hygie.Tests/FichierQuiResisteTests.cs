using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using Hygie.Coeur.Depannage;
using Hygie.Coeur.Sauvegarde;

namespace Hygie.Tests;

public sealed class FichierQuiResisteTests : IDisposable
{
    private readonly string _racine = Directory.CreateTempSubdirectory("hygie-resiste-").FullName;

    public void Dispose() => Directory.Delete(FichierQuiResiste.Entier(_racine), recursive: true);

    private string Poser(string nom, byte[] octets)
    {
        var chemin = Path.Combine(_racine, nom);
        File.WriteAllBytes(FichierQuiResiste.Entier(chemin), octets);
        return chemin;
    }

    private static byte[] Office(string morceau)
    {
        using var memoire = new MemoryStream();
        using (var zip = new ZipArchive(memoire, ZipArchiveMode.Create, true))
            foreach (var nom in new[] { "[Content_Types].xml", morceau })
                using (var e = zip.CreateEntry(nom).Open())
                    e.Write("<x/>"u8);
        return memoire.ToArray();
    }

    private static byte[] Programme()
    {
        var o = new byte[512];
        "MZ"u8.CopyTo(o);
        BitConverter.GetBytes(128).CopyTo(o, 60);
        "PE\0\0"u8.CopyTo(o.AsSpan(128));
        return o;
    }

    private static IReadOnlyList<Obstacle> Juger(string nom, GenreContenu? contenu = null, bool ouvre = true, Degat? degat = null, bool enLigne = false, bool lectureSeule = false, bool refuse = false, bool tenu = false) =>
        FichierQuiResiste.Juger(new(@"C:\Users\moi\" + nom, 1000, contenu, ouvre, degat, enLigne, lectureSeule, refuse), tenu);

    // --- Qui le tient ---

    [Fact]
    public async Task Le_programme_qui_tient_un_fichier_est_nomme_puis_disparait_quand_il_le_rend()
    {
        var fichier = Path.Combine(_racine, "tenu.txt");
        using var tient = Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping -n 60 127.0.0.1 > \"{fichier}\"") { CreateNoWindow = true, UseShellExecute = false })!;
        try
        {
            for (int i = 0; i < 100 && !File.Exists(fichier); i++)
                await Task.Delay(50);
            var etat = FichierQuiResiste.Examiner(fichier, default);
            var lui = Assert.Single(etat.Teneurs, t => t.Numero == tient.Id);
            Assert.True(FichierQuiResiste.EstLeMeme(lui, tient.StartTime));
            Assert.Contains(etat.Obstacles, o => o.Genre == ObstacleFichier.Tenu);
            Assert.Contains(FichierQuiResiste.Examiner(_racine, default).Teneurs, t => t.Numero == tient.Id);
            // Sans fenêtre, il n'y a rien à fermer, et il n'est pas arrêté de force.
            Assert.False(FichierQuiResiste.DemanderDeFermer(lui));
            Assert.False(tient.HasExited);
        }
        finally { tient.Kill(entireProcessTree: true); }
        await tient.WaitForExitAsync();
        for (int i = 0; i < 100 && FichierQuiResiste.Teneurs([fichier]).Count > 0; i++)
            await Task.Delay(50);
        Assert.Empty(FichierQuiResiste.Teneurs([fichier]));
    }

    [Fact]
    public void Un_numero_repris_par_un_autre_programme_ne_se_ferme_pas()
    {
        using var moi = Process.GetCurrentProcess();
        Assert.False(FichierQuiResiste.DemanderDeFermer(new(moi.Id, moi.StartTime.AddMinutes(-5), "x", GenreTeneur.Fenetre)));
        Assert.False(FichierQuiResiste.EstLeMeme(new(1, new(2026, 1, 1, 10, 0, 0), "x", GenreTeneur.Fenetre), new(2026, 1, 1, 10, 0, 2)));
        foreach (var genre in new[] { GenreTeneur.Service, GenreTeneur.Explorateur, GenreTeneur.Windows })
            Assert.False(FichierQuiResiste.DemanderDeFermer(new(moi.Id, moi.StartTime, "x", genre)));
    }

    // --- Le contenu et le nom ---

    [Fact]
    public void Un_nom_qui_ment_se_corrige()
    {
        var word = FichierQuiResiste.Examiner(Poser("devis.pdf", Office("word/document.xml")), default);
        var o = Assert.Single(word.Obstacles, x => x.Genre == ObstacleFichier.MauvaisNom);
        Assert.Equal("devis.docx", o.NomPropose);
        Assert.Contains("un document Word", o.Texte);

        var sansFin = FichierQuiResiste.Examiner(Poser("photo", [0xFF, 0xD8, 0xFF, 0xE0, .. new byte[40]]), default);
        Assert.Equal("photo.jpg", Assert.Single(sansFin.Obstacles, x => x.Genre == ObstacleFichier.MauvaisNom).NomPropose);
    }

    [Fact]
    public void Un_nom_juste_ou_inconnu_n_est_pas_mis_en_cause()
    {
        var jpeg = Contenus.Reconnaitre([0xFF, 0xD8, 0xFF, 0xE0])!;
        Assert.DoesNotContain(Juger("a.JPEG", jpeg), o => o.Genre == ObstacleFichier.MauvaisNom);
        // Un jeu range ses images sous l'extension qu'il veut : ce n'est pas un mensonge.
        Assert.DoesNotContain(Juger("a.pak", jpeg), o => o.Genre == ObstacleFichier.MauvaisNom);
        Assert.Empty(Juger("lettre.docx", Contenus.Lire(Poser("x.docx", Office("word/document.xml")))));
    }

    [Fact]
    public void Un_programme_deguise_ne_recoit_jamais_son_vrai_nom()
    {
        var o = Assert.Single(FichierQuiResiste.Examiner(Poser("facture.pdf", Programme()), default).Obstacles);
        Assert.Equal((ObstacleFichier.Deguise, null), (o.Genre, o.NomPropose));
        // Sans extension non plus : lui en donner une le rendrait prêt à se lancer.
        Assert.All(Juger("setup", GenreContenu.Programme), x => Assert.Null(x.NomPropose));
        Assert.Null(Contenus.Reconnaitre("MZ, écrit au début d'une lettre."u8));
    }

    [Theory]
    [InlineData("%PDF-1.7", ".pdf")]
    [InlineData("GIF89a", ".gif")]
    [InlineData("{\\rtf1", ".rtf")]
    [InlineData("RIFF____WEBPVP8 ", ".webp")]
    [InlineData("RIFF____WAVEfmt ", ".wav")]
    [InlineData("____ftypheic____", ".heic")]
    [InlineData("____ftypisom____", ".mp4")]
    [InlineData("Rar!\u001a\u0007", ".rar")]
    public void Les_premiers_octets_disent_le_genre(string debut, string extension) => Assert.Equal(extension, Contenus.Reconnaitre(Encoding.Latin1.GetBytes(debut))!.Extensions[0]);

    [Fact]
    public void Un_texte_ordinaire_ne_passe_pour_rien_d_autre()
    {
        Assert.Null(Contenus.Reconnaitre("BMW, notice du véhicule, pages 1 à 12."u8));
        Assert.Null(Contenus.Reconnaitre("Bonjour, voici la liste."u8));
        Assert.Null(Contenus.Reconnaitre([]));
    }

    [Fact]
    public void Chaque_empechement_se_dit()
    {
        Assert.Contains("heif", Assert.Single(Juger("vacances.heic", ouvre: false)).Texte, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(ObstacleFichier.SansLogiciel, Assert.Single(Juger("plan.xyz", ouvre: false)).Genre);
        Assert.Equal(ObstacleFichier.EnLigne, Assert.Single(Juger("a.docx", enLigne: true)).Genre);
        Assert.Equal(ObstacleFichier.Refuse, Assert.Single(Juger("a.xyz", ouvre: false, refuse: true)).Genre);
        Assert.Equal(ObstacleFichier.LectureSeule, Assert.Single(Juger("a.docx", lectureSeule: true)).Genre);
        Assert.Equal(ObstacleFichier.Abime, Assert.Single(Juger("a.docx", degat: Degat.Vide)).Genre);
        Assert.Empty(Juger("a.docx"));
    }

    [Fact]
    public void Windows_dit_si_un_logiciel_ouvre_cette_extension()
    {
        Assert.True(FichierQuiResiste.OuvertPar(".txt"));
        Assert.False(FichierQuiResiste.OuvertPar(".extensioninconnuedhygie"));
        Assert.False(FichierQuiResiste.OuvertPar(""));
    }

    // --- Les noms interdits ou trop longs ---

    [Theory]
    [InlineData("rapport.", "rapport")]
    [InlineData("rapport ", "rapport")]
    [InlineData("con.txt", "_con.txt")]
    [InlineData("LPT1", "_LPT1")]
    [InlineData("...", "Sans nom")]
    public void Un_nom_que_l_Explorateur_ne_sait_pas_ouvrir_se_remplace(string nom, string propose)
    {
        var chemin = Poser(nom, "texte"u8.ToArray());
        var o = Assert.Single(FichierQuiResiste.Examiner(_racine, default).Obstacles);
        Assert.Equal((ObstacleFichier.NomInterdit, propose), (o.Genre, o.NomPropose));
        var nouveau = FichierQuiResiste.Renommer(o.Chemin, o.NomPropose!);
        Assert.Equal(Path.Combine(_racine, propose), nouveau);
        Assert.Equal("texte", File.ReadAllText(nouveau));
        Assert.False(File.Exists(FichierQuiResiste.Entier(chemin)));
    }

    /// <summary>Windows lit « dossier\... » comme « dossier » : sans précaution, c'est le dossier entier qui changerait de nom.</summary>
    [Fact]
    public void Un_nom_que_Windows_corrige_ne_fait_jamais_toucher_le_voisin()
    {
        var bon = Poser("lettre", "le bon"u8.ToArray());
        var mauvais = Poser("lettre.", "l'autre"u8.ToArray());
        Assert.True(Hygie.Coeur.Systeme.CheminReel.Supprimer(mauvais));
        Assert.Equal("le bon", File.ReadAllText(bon));
        mauvais = Poser("lettre.", "l'autre"u8.ToArray());
        Assert.Equal(Path.Combine(_racine, "lettre (2)"), FichierQuiResiste.Renommer(mauvais, "lettre"));
        Assert.Equal("le bon", File.ReadAllText(bon));
        Assert.True(Directory.Exists(_racine));
        Assert.Equal(@"C:\b", Hygie.Coeur.Systeme.CheminReel.Exact(@"C:\a\..\b"));
        Assert.Equal(@"\\serveur\partage\b", Hygie.Coeur.Systeme.CheminReel.Exact(@"\\?\UNC\serveur\partage\b"));
    }

    [Fact]
    public async Task Un_chemin_trop_long_dans_le_dossier_n_empeche_pas_de_trouver_qui_en_tient_un_autre()
    {
        Poser(new string('a', 270 - _racine.Length) + ".txt", [1]);
        Poser("fin.", [1]);
        var fichier = Path.Combine(_racine, "tenu.txt");
        using var tient = Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping -n 60 127.0.0.1 > \"{fichier}\"") { CreateNoWindow = true, UseShellExecute = false })!;
        try
        {
            for (int i = 0; i < 100 && !File.Exists(fichier); i++)
                await Task.Delay(50);
            Assert.Contains(FichierQuiResiste.Examiner(_racine, default).Teneurs, t => t.Numero == tient.Id);
        }
        finally
        {
            tient.Kill(entireProcessTree: true);
            await tient.WaitForExitAsync();
            for (int i = 0; i < 100 && FichierQuiResiste.Teneurs([fichier]).Count > 0; i++)
                await Task.Delay(50);
        }
    }

    [Theory]
    [InlineData("console.txt")]
    [InlineData("nul part.txt")]
    [InlineData("COM10.txt")]
    [InlineData(".gitignore")]
    public void Un_nom_qui_y_ressemble_reste(string nom) => Assert.Null(FichierQuiResiste.ParLeNom(@"C:\x\" + nom));

    [Fact]
    public void Un_chemin_trop_long_se_raccourcit_sans_perdre_l_extension()
    {
        var chemin = Poser(new string('a', 260 - _racine.Length) + ".txt", "long"u8.ToArray());
        var o = Assert.Single(FichierQuiResiste.Examiner(chemin, default).Obstacles, x => x.Genre == ObstacleFichier.TropLong);
        var nouveau = FichierQuiResiste.Renommer(chemin, o.NomPropose!);
        Assert.True(nouveau.Length <= FichierQuiResiste.LongueurMaximale);
        Assert.EndsWith(".txt", nouveau);
        Assert.Equal("long", File.ReadAllText(nouveau));
        // Quand ce sont les dossiers qui sont longs, un nom de trois lettres n'aiderait personne.
        Assert.Null(FichierQuiResiste.ParLeNom(@"C:\" + new string('d', 255) + @"\lettre.txt")!.NomPropose);
    }

    [Fact]
    public void Renommer_n_ecrase_rien_et_ne_sort_pas_du_dossier()
    {
        var (a, b) = (Poser("a.pdf", "un"u8.ToArray()), Poser("a.docx", "deux"u8.ToArray()));
        Assert.Equal(Path.Combine(_racine, "a (2).docx"), FichierQuiResiste.Renommer(a, "a.docx"));
        Assert.Equal("deux", File.ReadAllText(b));
        foreach (var mauvais in new[] { @"..\b.txt", @"C:\b.txt", "a:b", "" })
            Assert.Throws<IOException>(() => FichierQuiResiste.Renommer(b, mauvais));
    }

    [Fact]
    public void Un_fichier_absent_le_dit()
    {
        Assert.Throws<IOException>(() => FichierQuiResiste.Examiner(Path.Combine(_racine, "absent.txt"), default));
        Assert.Throws<IOException>(() => FichierQuiResiste.Examiner("relatif.txt", default));
    }
}
