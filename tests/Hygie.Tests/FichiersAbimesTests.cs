using System.IO.Compression;
using Hygie.Coeur.Sauvegarde;

namespace Hygie.Tests;

public sealed class FichiersAbimesTests : IDisposable
{
    private readonly string _racine = Directory.CreateTempSubdirectory("hygie-abimes-").FullName;

    public void Dispose() => Directory.Delete(_racine, recursive: true);

    private string Poser(string nom, byte[] contenu)
    {
        var chemin = Path.Combine(_racine, nom);
        Directory.CreateDirectory(Path.GetDirectoryName(chemin)!);
        File.WriteAllBytes(chemin, contenu);
        return chemin;
    }

    private Degat? Examiner(string nom, byte[] contenu) => FichiersAbimes.Examiner(new(Poser(nom, contenu)));

    private static byte[] Changer(byte[] o, int position) { var c = (byte[])o.Clone(); c[position] ^= 0x55; return c; }

    private static byte[] Hasard(int taille, int graine = 3) { var o = new byte[taille]; new Random(graine).NextBytes(o); return o; }

    /// <summary>Deux en-têtes, une image où 0xFF est suivi de zéro ou d'un repère, un second passage, la marque de fin.</summary>
    private static byte[] Jpeg()
    {
        byte[] Morceau(byte marque, int taille) => [0xFF, marque, (byte)(taille + 2 >> 8), (byte)(taille + 2), .. Hasard(taille, marque)];
        byte[] donnees = [.. Hasard(4000).Select(o => o == 0xFF ? (byte)1 : o), 0xFF, 0x00, 9, 9, 0xFF, 0xD3, 7, 7];
        return [0xFF, 0xD8, .. Morceau(0xE0, 14), .. Morceau(0xE1, 900), .. Morceau(0xDB, 65), .. Morceau(0xC2, 15), .. Morceau(0xDA, 10), .. donnees, .. Morceau(0xC4, 30), .. Morceau(0xDA, 10), .. donnees, 0xFF, 0xD9];
    }

    private static byte[] Png()
    {
        static byte[] Morceau(string nom, byte[] contenu)
        {
            byte[] corps = [.. System.Text.Encoding.ASCII.GetBytes(nom), .. contenu];
            uint somme = ~FichiersAbimes.Crc(uint.MaxValue, corps);
            return [0, 0, (byte)(contenu.Length >> 8), (byte)contenu.Length, .. corps, (byte)(somme >> 24), (byte)(somme >> 16), (byte)(somme >> 8), (byte)somme];
        }
        return [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. Morceau("IHDR", Hasard(13)), .. Morceau("IDAT", Hasard(5000)), .. Morceau("IEND", [])];
    }

    [Fact]
    public void La_somme_de_controle_est_celle_de_tout_le_monde() => Assert.Equal(0xCBF43926u, ~FichiersAbimes.Crc(uint.MaxValue, "123456789"u8));

    [EssaiReel]
    public void Les_images_de_Windows_sont_saines()
    {
        var images = new DirectoryInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Web")).GetFiles("*.*", SearchOption.AllDirectories).Where(f => f.Extension is ".jpg" or ".png").ToList();
        Assert.NotEmpty(images);
        Assert.All(images, f => Assert.Null(FichiersAbimes.Examiner(f)));
    }

    private static byte[] Archive()
    {
        using var sortie = new MemoryStream();
        using (var zip = new ZipArchive(sortie, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var nom in new[] { "[Content_Types].xml", "word/document.xml" })
            {
                using var e = zip.CreateEntry(nom, CompressionLevel.NoCompression).Open();
                e.Write(Enumerable.Range(0, 4000).Select(i => (byte)('a' + i % 26)).ToArray());
            }
        return sortie.ToArray();
    }

    [Fact]
    public void Une_photo_jpeg_coupee_se_voit_et_une_video_ajoutee_apres_ne_gene_pas()
    {
        var bonne = Jpeg();
        Assert.Null(Examiner("a.jpg", bonne));
        Assert.Null(Examiner("b.jpeg", [.. bonne, .. "suite ajoutée par un téléphone"u8]));
        foreach (int garde in new[] { 3, 40, bonne.Length / 2, bonne.Length - 2 })
            Assert.Equal(Degat.Coupe, Examiner("c.jpg", bonne[..garde]));
        Assert.Equal(Degat.Altere, Examiner("d.jpg", Changer(bonne, 2)));
    }

    [Fact]
    public void Un_png_a_sa_somme_de_controle()
    {
        var bonne = Png();
        Assert.Null(Examiner("a.png", bonne));
        Assert.Equal(Degat.Altere, Examiner("b.png", Changer(bonne, bonne.Length / 2)));
        Assert.Equal(Degat.Coupe, Examiner("c.png", bonne[..(bonne.Length / 2)]));
        Assert.Equal(Degat.Coupe, Examiner("d.png", bonne[..^12]));
    }

    [Fact]
    public void Un_document_office_se_relit_en_entier()
    {
        var bon = Archive();
        Assert.Null(Examiner("a.docx", bon));
        Assert.Equal(Degat.Altere, Examiner("b.docx", Changer(bon, bon.AsSpan().LastIndexOf("abcdef"u8) is var i ? i - 500 : 0)));
        Assert.Equal(Degat.Coupe, Examiner("c.xlsx", bon[..(bon.Length / 2)]));
        // Protégé par un mot de passe, Office range le document autrement.
        Assert.Null(Examiner("d.docx", [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, .. new byte[600]]));
    }

    [Fact]
    public void Un_pdf_et_une_video_ont_une_fin()
    {
        byte[] pdf = [.. "%PDF-1.7\n"u8, .. Enumerable.Repeat((byte)'x', 9000), .. "startxref\n12\n%%EOF\n"u8];
        Assert.Null(Examiner("a.pdf", pdf));
        Assert.Equal(Degat.Coupe, Examiner("b.pdf", pdf[..^5000]));
        static byte[] Boite(string nom, int taille) => [0, 0, (byte)(taille >> 8), (byte)taille, .. System.Text.Encoding.ASCII.GetBytes(nom), .. Enumerable.Repeat((byte)7, taille - 8)];
        byte[] video = [.. Boite("ftyp", 24), .. Boite("mdat", 3000), .. Boite("moov", 200)];
        Assert.Null(Examiner("a.mp4", video));
        Assert.Null(Examiner("b.mov", [.. Boite("ftyp", 24), .. Boite("moov", 200), .. Boite("mdat", 3000)]));
        // La caméra coupée avant d'écrire la table.
        Assert.Equal(Degat.Coupe, Examiner("c.mp4", video[..^200]));
        Assert.Equal(Degat.Coupe, Examiner("d.mp4", video[..1500]));
    }

    [Fact]
    public void Vide_zeros_meconnaissable_et_mauvais_nom_se_distinguent()
    {
        var hasard = new byte[5000];
        new Random(11).NextBytes(hasard);
        hasard[0] = 0x9C;
        Assert.Equal(Degat.Vide, Examiner("a.jpg", []));
        Assert.Equal(Degat.Zeros, Examiner("b.docx", new byte[9000]));
        foreach (var nom in new[] { "c.jpg", "c.png", "c.docx", "c.pdf", "c.mp4", "c.xls" })
            Assert.Equal(Degat.Meconnaissable, Examiner(nom, hasard));
        // Une image PNG nommée .jpg, une page web nommée .xls : elles s'ouvrent.
        Assert.Null(Examiner("d.jpg", Png()));
        Assert.Null(Examiner("e.xls", "<html><body>tableau</body></html>"u8.ToArray()));
        // Un format qu'Hygie ne connaît pas ne se juge pas.
        Assert.Null(Examiner("f.xyz", hasard));
    }

    [Fact]
    public void Un_fichier_tenu_par_un_programme_n_est_pas_juge()
    {
        var chemin = Poser("tenu.jpg", []);
        using var tenu = new FileStream(chemin, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Null(FichiersAbimes.Examiner(new(chemin)));
    }

    [Fact]
    public void La_recherche_compte_et_laisse_les_fichiers_de_travail()
    {
        Poser(@"photos\bonne.jpg", Jpeg());
        Poser(@"photos\vide.png", []);
        Poser(@"photos\~$lettre.docx", []);
        Poser(@"photos\._mac.jpg", []);
        Poser(@"photos\note.txt", []);
        Poser(@"photos\AppData\x.jpg", []);
        var bilan = FichiersAbimes.Chercher([Path.Combine(_racine, "photos"), Path.Combine(_racine, "absent")], null, default);
        Assert.Equal((2, 0), (bilan.Regardes, bilan.EnLigne));
        Assert.Equal("vide.png", Path.GetFileName(Assert.Single(bilan.Abimes).Chemin));
        Assert.False(bilan.RessembleAUnChiffrement);
    }

    [Theory]
    [InlineData(20, 90, true)]
    [InlineData(19, 20, false)]
    [InlineData(20, 1000, false)]
    public void Seuls_beaucoup_de_fichiers_meconnaissables_evoquent_un_chiffrement(int nombre, int regardes, bool attendu) =>
        Assert.Equal(attendu, new BilanAbimes([.. Enumerable.Range(0, nombre).Select(i => new FichierAbime($"{i}", 1, default, Degat.Meconnaissable)), new("x", 1, default, Degat.Coupe)], regardes, 0).RessembleAUnChiffrement);

    [Fact]
    public void La_bonne_copie_est_la_plus_recente_qui_soit_saine()
    {
        var bonne = Jpeg();
        var source = Path.Combine(_racine, "Images");
        var abime = Poser(@"Images\été\plage.jpg", bonne[..300]);
        var copie = Path.Combine(_racine, "copie");
        var f = new FichierAbime(abime, 300, default, Degat.Coupe);
        Assert.Null(FichiersAbimes.BonneCopie(f, copie, [source]));
        // Le fichier abîmé a déjà été sauvegardé par-dessus : la bonne est dans les versions gardées.
        Poser(@"copie\Images\été\plage.jpg", bonne[..300]);
        string Version(string jour, byte[] contenu) => Poser($@"copie\{CopieSauvegarde.DossierVersions}\{jour}\Images\été\plage.jpg", contenu);
        var noms = new[] { new DateTime(2026, 12, 1, 9, 0, 0), new(2026, 12, 10, 9, 0, 0), new(2026, 12, 20, 9, 0, 0) }.Select(d => d.ToString(CopieSauvegarde.FormatPassage, System.Globalization.CultureInfo.InvariantCulture)).ToList();
        Version(noms[0], bonne);
        var attendue = Version(noms[1], bonne);
        Version(noms[2], bonne[..200]);
        var trouvee = FichiersAbimes.BonneCopie(f, copie, [source])!;
        Assert.Equal(attendue, trouvee.Chemin);
        var pose = RetrouverSauvegarde.Rendre(trouvee, abime);
        Assert.NotEqual(abime, pose);
        Assert.Equal((300, bonne.Length), (File.ReadAllBytes(abime).Length, File.ReadAllBytes(pose).Length));
        Assert.Null(FichiersAbimes.BonneCopie(f with { Chemin = @"C:\Ailleurs\plage.jpg" }, copie, [source]));
    }
}
