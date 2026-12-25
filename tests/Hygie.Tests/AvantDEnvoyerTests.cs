using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Hygie.Coeur.Confidentialite;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Hygie.Tests;

public sealed class AvantDEnvoyerTests : IDisposable
{
    private readonly string _racine = Directory.CreateTempSubdirectory("hygie-envoi-").FullName;

    public void Dispose() => Directory.Delete(_racine, recursive: true);

    private string Poser(string nom, byte[] octets)
    {
        var chemin = Path.Combine(_racine, nom);
        File.WriteAllBytes(chemin, octets);
        return chemin;
    }

    // --- De quoi fabriquer des fichiers bavards ---

    private static byte[] Court(int n) => [(byte)(n >> 8), (byte)n];
    private static byte[] Long(long n) => [(byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n];

    /// <summary>Marque, modèle, sens 6, et un lieu : 48° 51' 30" N, 2° 17' 40" O.</summary>
    private static byte[] Exif(bool lieu = true, int sens = 6)
    {
        var tete = new List<byte>();
        var suite = new List<byte>();
        int n = lieu ? 4 : 3, apres = 8 + 2 + n * 12 + 4;
        byte[] Entree(int e, int type, int nombre, byte[] valeur) => [.. Court(e), .. Court(type), .. Long(nombre), .. valeur];
        byte[] Loin(byte[] v) { long ou = apres + suite.Count; suite.AddRange(v); if (suite.Count % 2 == 1) suite.Add(0); return Long(ou); }
        tete.AddRange([.. "MM\0*"u8, .. Long(8), .. Court(n)]);
        tete.AddRange(Entree(0x010F, 2, 8, Loin("Exemple\0"u8.ToArray())));
        tete.AddRange(Entree(0x0110, 2, 9, Loin("Phone 12\0"u8.ToArray())));
        tete.AddRange(Entree(0x0112, 3, 1, [.. Court(sens), 0, 0]));
        if (lieu)
        {
            long g = apres + suite.Count, donnees = g + 2 + 4 * 12 + 4;
            tete.AddRange(Entree(0x8825, 4, 1, Long(g)));
            byte[] Triple(int a, int b, int c) => [.. Long(a), .. Long(1), .. Long(b), .. Long(1), .. Long(c), .. Long(1)];
            suite.AddRange([.. Court(4), .. Entree(1, 2, 2, "N\0\0\0"u8.ToArray()), .. Entree(2, 5, 3, Long(donnees)), .. Entree(3, 2, 2, "W\0\0\0"u8.ToArray()), .. Entree(4, 5, 3, Long(donnees + 24)), .. Long(0), .. Triple(48, 51, 30), .. Triple(2, 17, 40)]);
        }
        return [.. tete, .. Long(0), .. suite];
    }

    private static async Task<byte[]> Image(Guid genre)
    {
        using var flux = new InMemoryRandomAccessStream();
        var codeur = await BitmapEncoder.CreateAsync(genre, flux);
        codeur.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, 64, 40, 96, 96, Enumerable.Range(0, 64 * 40 * 4).Select(i => (byte)(i * 7 % 251)).ToArray());
        await codeur.FlushAsync();
        var octets = new byte[flux.Size];
        await flux.AsStreamForRead().ReadExactlyAsync(octets);
        return octets;
    }

    private static byte[] Morceau(byte marque, byte[] contenu) => [0xFF, marque, .. Court(contenu.Length + 2), .. contenu];

    private static async Task<byte[]> Photo(byte[]? exif = null, params byte[][] autres)
    {
        var o = await Image(BitmapEncoder.JpegEncoderId);
        return [0xFF, 0xD8, .. Morceau(0xE1, [.. "Exif\0\0"u8, .. exif ?? Exif()]), .. autres.SelectMany(a => a), .. o[2..]];
    }

    private static async Task<(uint L, uint H, byte[] Pixels)> Peindre(string fichier)
    {
        using var flux = File.OpenRead(fichier);
        var d = await BitmapDecoder.CreateAsync(flux.AsRandomAccessStream());
        var p = await d.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, new(), ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
        return (d.OrientedPixelWidth, d.OrientedPixelHeight, p.DetachPixelData());
    }

    private static string? Dit(FichierAEnvoyer f, string quoi) => f.Infos.FirstOrDefault(i => i.Quoi == quoi)?.Valeur;

    private static bool Contient(string fichier, string texte) => File.ReadAllBytes(fichier).AsSpan().IndexOf(Encoding.UTF8.GetBytes(texte)) >= 0;

    // --- Photos ---

    [Fact]
    public async Task Une_photo_perd_son_lieu_et_garde_son_sens_et_ses_couleurs()
    {
        var commentaire = Morceau(0xFE, Encoding.UTF8.GetBytes("Chez Camille"));
        var xmp = Morceau(0xE1, [.. "http://ns.adobe.com/xap/1.0/\0"u8, .. "<x><dc:creator><rdf:Seq><rdf:li>Camille Exemple</rdf:li></rdf:Seq></dc:creator></x>"u8]);
        var original = Poser("vélo.jpg", [.. await Photo(null, commentaire, xmp), .. "une petite vidéo collée après"u8]);
        var avant = File.ReadAllBytes(original);
        var lu = AvantDEnvoyer.Examiner(original);
        Assert.Equal("48.8583, -2.2944, à quelques mètres près", Dit(lu, "Lieu de la photo"));
        Assert.Equal("Exemple Phone 12", Dit(lu, "Appareil"));
        Assert.Equal("Camille Exemple", Dit(lu, "Auteur"));
        Assert.Equal("Chez Camille", Dit(lu, "Commentaire"));
        Assert.NotNull(Dit(lu, "Après la photo"));
        Assert.True(lu.Nettoyable);

        var copie = AvantDEnvoyer.FaireLaCopie(original);
        Assert.Equal("vélo (à envoyer).jpg", Path.GetFileName(copie));
        Assert.Empty(AvantDEnvoyer.Examiner(copie).Infos);
        foreach (var secret in new[] { "Camille", "Exemple", "Phone", "vidéo" })
            Assert.False(Contient(copie, secret), secret);
        Assert.Equal(avant, File.ReadAllBytes(original));
        var (a, b) = (await Peindre(original), await Peindre(copie));
        // Couchée puis redressée : 40 sur 64.
        Assert.Equal((40u, 64u), (b.L, b.H));
        Assert.Equal(a.Pixels, b.Pixels);
        Assert.Equal("vélo (à envoyer 2).jpg", Path.GetFileName(AvantDEnvoyer.FaireLaCopie(original)));
        Assert.Equal(3, Directory.GetFiles(_racine).Length);
    }

    /// <summary>Une photo progressive a des tables entre ses passes, dont les octets peuvent ressembler à une fin.</summary>
    [Fact]
    public void Une_photo_progressive_n_est_pas_coupee()
    {
        byte[] passe = [0xFF, 0xDA, 0, 4, 1, 2, 10, 20, 0xFF, 0, 30, 0xFF, 0xD0, 40], table = [0xFF, 0xC4, 0, 6, 0xFF, 0xD9, 1, 2];
        byte[] photo = [.. passe, .. table, .. passe, 0xFF, 0xD9, 9, 9, 9];
        Assert.Equal(photo.Length - 3, AvantDEnvoyer.FinDImage(new MemoryStream(photo), 0));
        Assert.Equal(passe.Length, AvantDEnvoyer.FinDImage(new MemoryStream(passe), 0));
    }

    [Fact]
    public async Task Une_photo_discrete_n_a_rien_a_retirer()
    {
        var f = AvantDEnvoyer.Examiner(Poser("a.jpg", await Image(BitmapEncoder.JpegEncoderId)));
        Assert.Empty(f.Infos);
        Assert.False(f.Nettoyable);
        // Le sens seul ne raconte rien.
        var o = await Image(BitmapEncoder.JpegEncoderId);
        byte[] sens = [.. "Exif\0\0MM\0*"u8, .. Long(8), .. Court(1), .. Court(0x112), .. Court(3), .. Long(1), .. Court(6), 0, 0, .. Long(0)];
        Assert.Empty(AvantDEnvoyer.Examiner(Poser("b.jpg", [0xFF, 0xD8, .. Morceau(0xE1, sens), .. o[2..]])).Infos);
    }

    [Fact]
    public async Task Un_EXIF_trafique_ne_fait_rien_tomber()
    {
        var exif = Exif();
        var alea = new Random(5);
        for (int i = 0; i < 400; i++)
        {
            var casse = (byte[])exif.Clone();
            for (int k = 0; k < 6; k++)
                casse[alea.Next(casse.Length)] = (byte)alea.Next(256);
            var f = Poser("x.jpg", await Photo(casse));
            _ = AvantDEnvoyer.Examiner(f);
        }
    }

    [Fact]
    public async Task Une_image_PNG_perd_ses_textes()
    {
        static byte[] M(string nom, byte[] contenu) => [.. Long(contenu.Length), .. Encoding.ASCII.GetBytes(nom), .. contenu, 0, 0, 0, 0];
        var o = await Image(BitmapEncoder.PngEncoderId);
        int fin = o.AsSpan().LastIndexOf("IEND"u8) - 4;
        var original = Poser("a.png", [.. o[..fin], .. M("tEXt", [.. "Author\0"u8, .. "Camille"u8]), .. M("eXIf", Exif()), .. o[fin..]]);
        var lu = AvantDEnvoyer.Examiner(original);
        Assert.Equal("Camille", Dit(lu, "Auteur"));
        Assert.NotNull(Dit(lu, "Lieu de la photo"));
        var copie = AvantDEnvoyer.FaireLaCopie(original);
        Assert.Empty(AvantDEnvoyer.Examiner(copie).Infos);
        Assert.False(Contient(copie, "Camille"));
        Assert.Equal((await Peindre(original)).Pixels, (await Peindre(copie)).Pixels);
    }

    // --- HEIC et vidéos ---

    private static byte[] Boite(string nom, params byte[][] contenu) { var c = contenu.SelectMany(x => x).ToArray(); return [.. Long(c.Length + 8), .. Encoding.Latin1.GetBytes(nom), .. c]; }

    private static byte[] Heic(byte methode = 0)
    {
        byte[] note = [.. Long(6), .. "Exif\0\0"u8, .. Exif()], image = Enumerable.Repeat((byte)0xAB, 300).ToArray();
        byte[] Meta(long exif, long pixels) => Boite("meta", [0, 0, 0, 0],
            Boite("iinf", [0, 0, 0, 0], Court(2), Boite("infe", [2, 0, 0, 0], Court(1), Court(0), "hvc1"u8.ToArray(), [0]), Boite("infe", [2, 0, 0, 1], Court(2), Court(0), "Exif"u8.ToArray(), [0])),
            Boite("iloc", [1, 0, 0, 0], [0x44, 0x00], Court(2), Court(1), Court(0), Court(0), Court(1), Long(pixels), Long(image.Length), Court(2), Court(methode), Court(0), Court(1), Long(exif), Long(note.Length)));
        var tete = Boite("ftyp", "heic"u8.ToArray(), Long(0));
        long corps = tete.Length + Meta(0, 0).Length + 8;
        return [.. tete, .. Meta(corps + image.Length, corps), .. Boite("mdat", image, note)];
    }

    [Fact]
    public void Une_photo_d_iPhone_perd_son_lieu_sans_bouger_d_un_octet()
    {
        var original = Poser("a.heic", Heic());
        Assert.NotNull(Dit(AvantDEnvoyer.Examiner(original), "Lieu de la photo"));
        var copie = AvantDEnvoyer.FaireLaCopie(original);
        Assert.Empty(AvantDEnvoyer.Examiner(copie).Infos);
        Assert.False(Contient(copie, "Phone"));
        var (a, b) = (File.ReadAllBytes(original), File.ReadAllBytes(copie));
        Assert.Equal(a.Length, b.Length);
        Assert.Equal(300, b.Count(x => x == 0xAB));
        int note = a.AsSpan().LastIndexOf("Exif"u8) - 4;
        Assert.Equal(a[..note], b[..note]);
    }

    /// <summary>Mieux vaut refuser que rendre une copie qu'on croit propre.</summary>
    [Fact]
    public void Des_notes_rangees_autrement_font_refuser_la_photo()
    {
        var f = AvantDEnvoyer.Examiner(Poser("a.heic", Heic(methode: 1)));
        Assert.False(f.Nettoyable);
        Assert.NotEmpty(f.Refus);
        Assert.Throws<IOException>(() => AvantDEnvoyer.FaireLaCopie(f.Chemin));
        Assert.Single(Directory.GetFiles(_racine));
    }

    [Fact]
    public void Une_video_perd_son_lieu_et_garde_ses_images()
    {
        var images = Enumerable.Repeat((byte)0xCD, 500).ToArray();
        var original = Poser("a.mp4", [.. Boite("ftyp", "isom"u8.ToArray()), .. Boite("moov", Boite("mvhd", new byte[100]), Boite("udta", Boite("\u00A9xyz", "+48.8584+002.2945/"u8.ToArray())), Boite("trak", Boite("udta", "caméra de Camille"u8.ToArray()))), .. Boite("mdat", images)]);
        Assert.Equal("+48.8584+002.2945", Dit(AvantDEnvoyer.Examiner(original), "Lieu de la vidéo"));
        var copie = AvantDEnvoyer.FaireLaCopie(original);
        Assert.Empty(AvantDEnvoyer.Examiner(copie).Infos);
        Assert.False(Contient(copie, "48.8584"));
        Assert.False(Contient(copie, "Camille"));
        Assert.Equal(new FileInfo(original).Length, new FileInfo(copie).Length);
        Assert.Equal(500, File.ReadAllBytes(copie).Count(o => o == 0xCD));
    }

    [Fact]
    public void Le_trajet_d_une_camera_d_action_est_dit_et_ne_se_retire_pas()
    {
        var f = AvantDEnvoyer.Examiner(Poser("a.mp4", [.. Boite("ftyp", "isom"u8.ToArray()), .. Boite("moov", Boite("trak", Boite("mdia", "....gpmd...."u8.ToArray())))]));
        Assert.Contains(f.Infos, i => i is { Genre: GenreCache.Lieu, SeRetire: false });
        Assert.False(f.Nettoyable);
    }

    // --- Documents ---

    private static byte[] Zip(params (string Nom, byte[] Contenu)[] morceaux)
    {
        using var memoire = new MemoryStream();
        using (var zip = new ZipArchive(memoire, ZipArchiveMode.Create, true))
            foreach (var (nom, contenu) in morceaux)
                using (var e = zip.CreateEntry(nom, nom == "mimetype" ? CompressionLevel.NoCompression : CompressionLevel.Optimal).Open())
                    e.Write(contenu);
        return memoire.ToArray();
    }

    private static byte[] U(string t) => Encoding.UTF8.GetBytes(t);

    private const string Core = """<?xml version="1.0"?><cp:coreProperties xmlns:cp="http://schemas.openxmlformats.org/package/2006/metadata/core-properties" xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:dcterms="http://purl.org/dc/terms/"><dc:creator>Camille Exemple</dc:creator><cp:lastModifiedBy>Dominique</cp:lastModifiedBy><dcterms:created>2025-03-04T10:00:00Z</dcterms:created></cp:coreProperties>""";
    private const string App = """<?xml version="1.0"?><Properties xmlns="http://schemas.openxmlformats.org/officeDocument/2006/extended-properties"><Template>Normal.dotm</Template><TotalTime>95</TotalTime><Company>Société Exemple</Company></Properties>""";

    [Fact]
    public async Task Un_document_Word_perd_son_auteur_et_garde_son_texte()
    {
        var texte = U("<w:document>Bonjour</w:document>");
        var original = Poser("cv.docx", Zip(("[Content_Types].xml", U("<Types/>")), ("docProps/core.xml", U(Core)), ("docProps/app.xml", U(App)), ("word/document.xml", texte), ("word/media/image1.jpg", await Photo())));
        var lu = AvantDEnvoyer.Examiner(original);
        Assert.Equal("Camille Exemple", Dit(lu, "Auteur"));
        Assert.Equal("Société Exemple", Dit(lu, "Entreprise"));
        Assert.Equal("1 h 35", Dit(lu, "Temps passé dessus"));
        Assert.Null(Dit(lu, "Modèle"));
        Assert.NotNull(Dit(lu, "Lieu de la photo, dans une image"));
        var copie = AvantDEnvoyer.FaireLaCopie(original);
        Assert.Empty(AvantDEnvoyer.Examiner(copie).Infos);
        using var zip = ZipFile.OpenRead(copie);
        Assert.Equal(5, zip.Entries.Count);
        Assert.All(zip.Entries, e => Assert.Equal(1980, e.LastWriteTime.Year));
        using var memoire = new MemoryStream();
        using (var e = zip.GetEntry("word/document.xml")!.Open())
            e.CopyTo(memoire);
        Assert.Equal(texte, memoire.ToArray());
        using var lecteur = new StreamReader(zip.GetEntry("docProps/core.xml")!.Open());
        Assert.Contains("coreProperties", lecteur.ReadToEnd());
    }

    private const string ClasseurXl = """<workbook xmlns:mc="m"><mc:AlternateContent><mc:Choice Requires="x15"><x15ac:absPath url="C:\Users\camille\Documents\" xmlns:x15ac="a"/></mc:Choice></mc:AlternateContent><sheets/></workbook>""";

    /// <summary>Excel et Word notent le dossier d'où vient le document : il porte souvent le nom du compte.</summary>
    [Fact]
    public void Les_dossiers_d_origine_partent_sans_abimer_le_reste()
    {
        var classeur = Poser("a.xlsx", Zip(("[Content_Types].xml", U("<T/>")), ("xl/workbook.xml", U(ClasseurXl))));
        Assert.Equal(@"C:\Users\camille\Documents\", Dit(AvantDEnvoyer.Examiner(classeur), "Dossier d'origine"));
        Assert.Equal("""<workbook xmlns:mc="m"><sheets/></workbook>""", Lu(AvantDEnvoyer.FaireLaCopie(classeur), "xl/workbook.xml"));

        var lettre = Poser("b.docx", Zip(("[Content_Types].xml", U("<T/>")), ("word/_rels/settings.xml.rels", U("""<R><r Id="1" Target="file:///C:\Users\camille\Mod%C3%A8les\lettre.dotx" TargetMode="External"/></R>"""))));
        Assert.Equal(@"C:\Users\camille\Modèles\", Dit(AvantDEnvoyer.Examiner(lettre), "Dossier du modèle"));
        Assert.Equal("""<R><r Id="1" Target="file:///lettre.dotx" TargetMode="External"/></R>""", Lu(AvantDEnvoyer.FaireLaCopie(lettre), "word/_rels/settings.xml.rels"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Le_nom_d_un_ancien_relecteur_part_si_plus_rien_ne_le_cite(bool commente)
    {
        var morceaux = new List<(string, byte[])> { ("[Content_Types].xml", U("<T/>")), ("docProps/core.xml", U(Core)), ("word/people.xml", U("""<w15:people xmlns:w15="w"><w15:person w15:author="Dominique Relit"/></w15:people>""")) };
        if (commente)
            morceaux.Add(("word/comments.xml", U("<c/>")));
        var f = Poser("a.docx", Zip([.. morceaux]));
        Assert.Equal(commente ? null : "Dominique Relit", Dit(AvantDEnvoyer.Examiner(f), "A relu ou commenté"));
        var people = Lu(AvantDEnvoyer.FaireLaCopie(f), "word/people.xml");
        Assert.Equal(commente, people.Contains("Dominique"));
        Assert.Contains("w15:people", people);
    }

    private static string Lu(string archive, string morceau)
    {
        using var zip = ZipFile.OpenRead(archive);
        using var lecteur = new StreamReader(zip.GetEntry(morceau)!.Open());
        return lecteur.ReadToEnd();
    }

    /// <summary>Des fichiers reçus d'inconnus passent par cette page : aucun ne doit la faire tomber ni tourner sans fin.</summary>
    [Fact]
    public async Task Un_fichier_trafique_est_lu_ou_refuse_jamais_plus()
    {
        var modeles = new (string Nom, byte[] Octets)[]
        {
            ("x.jpg", await Photo()), ("x.heic", Heic()), ("x.png", await Image(BitmapEncoder.PngEncoderId)), ("x.docx", Zip(("[Content_Types].xml", U("<T/>")), ("docProps/core.xml", U(Core)))),
            ("x.mp4", [.. Boite("ftyp", "isom"u8.ToArray()), .. Boite("moov", Boite("udta", "+48.8584+002.2945/"u8.ToArray()), Boite("trak", new byte[40]))]), ("x.pdf", Encoding.Latin1.GetBytes("%PDF-1.4 << /Author (Ca\\351 \\(moi\\)) /Title <FEFF00C9> >>")),
        };
        var alea = new Random(7);
        var montre = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 1500; i++)
        {
            var (nom, modele) = modeles[i % modeles.Length];
            var casse = (byte[])modele.Clone();
            for (int k = 0; k <= i % 5; k++)
                casse[alea.Next(i % 2 == 0 ? Math.Min(300, casse.Length) : casse.Length)] = (byte)(i % 3 == 0 ? 0xFF : alea.Next(256));
            var f = Poser(nom, i % 7 == 0 ? casse[..alea.Next(casse.Length)] : casse);
            _ = AvantDEnvoyer.Examiner(f);
            try { File.Delete(AvantDEnvoyer.FaireLaCopie(f)); }
            catch (IOException) { }
        }
        Assert.True(montre.Elapsed < TimeSpan.FromSeconds(40), montre.Elapsed.ToString());
        Assert.Equal(modeles.Length, Directory.GetFiles(_racine).Length);
    }

    [Fact]
    public void Une_table_de_photo_sans_fin_est_refusee()
    {
        byte[] Table(byte[] iloc) => [.. Boite("ftyp", "heic"u8.ToArray()), .. Boite("meta", [0, 0, 0, 0], Boite("iinf", [0, 0, 0, 0], Court(1), Boite("infe", [2, 0, 0, 1], Court(2), Court(0), "Exif"u8.ToArray(), [0])), Boite("iloc", iloc))];
        Assert.NotEmpty(AvantDEnvoyer.Examiner(Poser("a.heic", Table([]))).Refus);
        // Trois cent mille éléments, soixante mille parts chacun, de largeur nulle.
        Assert.NotEmpty(AvantDEnvoyer.Examiner(Poser("b.heic", Table([0, 0, 0, 0, 0, 0, 0xFF, 0xFF, .. Enumerable.Repeat((byte)0xFF, 400_000)]))).Refus);
    }

    [Fact]
    public void Commentaires_et_modifications_suivies_sont_dits_et_laisses()
    {
        var f = Poser("a.docx", Zip(("[Content_Types].xml", U("<Types/>")), ("docProps/core.xml", U(Core)), ("word/document.xml", U("<w:document><w:del w:id=\"1\"/></w:document>")), ("word/comments.xml", U("<c/>"))));
        Assert.Equal(2, AvantDEnvoyer.Examiner(f).Infos.Count(i => !i.SeRetire));
        Assert.Equal(2, AvantDEnvoyer.Examiner(AvantDEnvoyer.FaireLaCopie(f)).Infos.Count);
    }

    [Fact]
    public void Un_document_signe_ou_protege_est_refuse()
    {
        Assert.Contains("signé", AvantDEnvoyer.Examiner(Poser("a.docx", Zip(("[Content_Types].xml", U("<T/>")), ("docProps/core.xml", U(Core)), ("_xmlsignatures/sig1.xml", U("<s/>"))))).Refus);
        // Un document Word à mot de passe n'est plus un ZIP.
        Assert.Contains("mot de passe", AvantDEnvoyer.Examiner(Poser("b.docx", [0xD0, 0xCF, 0x11, 0xE0, .. new byte[600]])).Refus);
        Assert.Contains("mot de passe", AvantDEnvoyer.Examiner(Poser("c.odt", Zip(("mimetype", U("application/vnd.oasis.opendocument.text")), ("META-INF/manifest.xml", U("<m><encryption-data/></m>"))))).Refus);
    }

    [Fact]
    public void Un_document_piege_n_ouvre_rien_ailleurs()
    {
        var secret = Poser("secret.txt", U("SECRET"));
        var xml = $"<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY e SYSTEM \"file:///{secret.Replace('\\', '/')}\">]><x xmlns:dc=\"d\"><dc:creator>&e;</dc:creator></x>";
        var f = AvantDEnvoyer.Examiner(Poser("a.docx", Zip(("[Content_Types].xml", U("<T/>")), ("docProps/core.xml", U(xml)))));
        Assert.NotEmpty(f.Refus);
        Assert.DoesNotContain("SECRET", f.Refus);
    }

    [Fact]
    public void Un_texte_LibreOffice_reste_reconnaissable()
    {
        const string Meta = """<?xml version="1.0"?><office:document-meta xmlns:office="urn:o" xmlns:meta="urn:m" xmlns:dc="urn:d"><office:meta><meta:initial-creator>Camille</meta:initial-creator><meta:editing-duration>PT1H5M</meta:editing-duration></office:meta></office:document-meta>""";
        var copie = AvantDEnvoyer.FaireLaCopie(Poser("a.odt", Zip(("mimetype", U("application/vnd.oasis.opendocument.text")), ("content.xml", U("<c>Bonjour</c>")), ("meta.xml", U(Meta)))));
        Assert.Empty(AvantDEnvoyer.Examiner(copie).Infos);
        // Le genre du document se lit à une place fixe, au début du fichier, sans compression.
        Assert.Equal("mimetypeapplication/vnd.oasis.opendocument.text", Encoding.ASCII.GetString(File.ReadAllBytes(copie), 30, 47));
        using var zip = ZipFile.OpenRead(copie);
        using var lecteur = new StreamReader(zip.GetEntry("meta.xml")!.Open());
        Assert.Contains("office:meta", lecteur.ReadToEnd());
    }

    [Fact]
    public void Un_PDF_se_lit_et_ne_se_change_pas()
    {
        var f = AvantDEnvoyer.Examiner(Poser("a.pdf", Encoding.Latin1.GetBytes("%PDF-1.4\n1 0 obj << /Author (Camille \\(moi\\)) /Creator <FEFF00C9> /Title () >> endobj\n%%EOF")));
        Assert.Equal("Camille (moi)", Dit(f, "Auteur"));
        Assert.Equal("É", Dit(f, "Logiciel"));
        Assert.All(f.Infos, i => Assert.False(i.SeRetire));
        Assert.False(f.Nettoyable);
        Assert.Throws<IOException>(() => AvantDEnvoyer.FaireLaCopie(f.Chemin));
        Assert.Equal("Aé", AvantDEnvoyer.ChainePdf("(A\\351)"));
    }

    [Fact]
    public void Ce_qui_ne_se_lit_pas_le_dit_et_ne_laisse_pas_de_reste()
    {
        foreach (var nom in new[] { "a.jpg", "a.png", "a.docx", "a.odt", "a.pdf", "a.xyz" })
        {
            var f = Poser(nom, U("n'importe quoi, mais pas une image"));
            Assert.NotEmpty(AvantDEnvoyer.Examiner(f).Refus);
            Assert.Throws<IOException>(() => AvantDEnvoyer.FaireLaCopie(f));
        }
        Assert.Equal(6, Directory.GetFiles(_racine).Length);
    }
}
