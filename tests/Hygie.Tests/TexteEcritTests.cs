using System.IO.Compression;
using System.Text;
using Hygie.Coeur.Sauvegarde;
using Windows.Data.Pdf;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace Hygie.Tests;

public sealed class TexteEcritTests : IDisposable
{
    private readonly string _racine = Directory.CreateTempSubdirectory("hygie-ecrit-").FullName;

    public void Dispose() => Directory.Delete(_racine, recursive: true);

    private string Poser(string nom, byte[] octets)
    {
        var chemin = Path.Combine(_racine, nom);
        File.WriteAllBytes(chemin, octets);
        return chemin;
    }

    /// <summary>Une page, écrite avec une police que tout lecteur de PDF connaît.</summary>
    internal static byte[] Pdf(params string[] lignes)
    {
        var page = "BT /F1 24 Tf 60 700 Td " + string.Concat(lignes.Select(l => $"({l}) Tj 0 -40 Td ")) + "ET";
        var objets = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {page.Length} >>\nstream\n{page}\nendstream", "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
        };
        var pdf = new StringBuilder("%PDF-1.4\n");
        var ou = new List<int>();
        for (int i = 0; i < objets.Length; i++)
        {
            ou.Add(pdf.Length);
            pdf.Append($"{i + 1} 0 obj\n{objets[i]}\nendobj\n");
        }
        int table = pdf.Length;
        pdf.Append($"xref\n0 {objets.Length + 1}\n0000000000 65535 f \n" + string.Concat(ou.Select(o => $"{o:0000000000} 00000 n \n")) + $"trailer << /Size {objets.Length + 1} /Root 1 0 R >>\nstartxref\n{table}\n%%EOF");
        return Encoding.Latin1.GetBytes(pdf.ToString());
    }

    private static byte[] Zip(string nom, string contenu)
    {
        using var memoire = new MemoryStream();
        using (var zip = new ZipArchive(memoire, ZipArchiveMode.Create, true))
        using (var e = zip.CreateEntry(nom).Open())
            e.Write(Encoding.UTF8.GetBytes(contenu));
        return memoire.ToArray();
    }

    private Task<BilanEcrits> Chercher(string mot) => TexteEcrit.ChercherAsync([_racine], mot, null, default);

    [Fact]
    public async Task Un_mot_se_trouve_dans_chaque_genre_de_document()
    {
        // Word coupe souvent un mot en deux.
        Poser("a.docx", Zip("word/document.xml", "<d xmlns:w=\"w\"><w:p><w:t>La chau</w:t><w:t>dière est vieille</w:t></w:p><w:p><w:t>Fin</w:t></w:p></d>"));
        Poser("b.odt", Zip("content.xml", "<c><p>Chaudière</p></c>"));
        Poser("c.xlsx", Zip("xl/sharedStrings.xml", "<s><si><t>CHAUDIERE</t></si></s>"));
        Poser("d.txt", Encoding.Latin1.GetBytes("Entretien de la chaudière"));
        Poser("e.txt", "Rien ici"u8.ToArray());
        Poser("f.exe", "chaudière"u8.ToArray());
        Poser("~$a.docx", "verrou"u8.ToArray());
        var b = await Chercher("chaudiere");
        Assert.Equal(["a.docx", "b.odt", "c.xlsx", "d.txt"], b.Trouves.Select(t => t.Nom).Order());
        Assert.Equal((5, 0), (b.Lus, b.NonLus));
        Assert.Contains("chaudière est vieille", b.Trouves.Single(t => t.Nom == "a.docx").Extrait);
    }

    [Fact]
    public async Task Un_scan_et_une_photo_se_lisent_sur_ce_PC()
    {
        if (OcrEngine.TryCreateFromUserProfileLanguages() is null)
            return;    // Un Windows sans langue de lecture d'image : la page le dit, il n'y a rien à essayer ici.
        var pdf = Poser("scan.pdf", Pdf("Facture 2025-118", "Entretien annuel", "Total 145 euros"));
        using (var flux = File.OpenRead(pdf))
        {
            var document = await PdfDocument.LoadFromStreamAsync(flux.AsRandomAccessStream());
            using var page = document.GetPage(0);
            using var image = new InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(image);
            var octets = new byte[image.Size];
            await image.AsStreamForRead().ReadExactlyAsync(octets);
            Poser("photo.png", octets);
        }
        var b = await Chercher("entretien facture");
        Assert.Equal(["photo.png", "scan.pdf"], b.Trouves.Select(t => t.Nom).Order());
        Assert.False(b.SansMoteur);
        Assert.Empty((await Chercher("piscine")).Trouves);
    }

    [Fact]
    public async Task Un_fichier_abime_se_compte_et_n_arrete_rien()
    {
        Poser("a.pdf", "%PDF-1.4 cassé"u8.ToArray());
        Poser("b.jpg", "pas une image"u8.ToArray());
        Poser("c.docx", "pas un zip"u8.ToArray());
        Poser("d.txt", "le mot"u8.ToArray());
        var b = await Chercher("mot");
        Assert.Equal((1, 3), (b.Trouves.Count, b.NonLus));
    }

    [Fact]
    public async Task Une_seule_lettre_ne_se_cherche_pas() => await Assert.ThrowsAsync<IOException>(() => Chercher(" a "));

    [Fact]
    public async Task Un_fichier_modifie_se_relit()
    {
        var f = Poser("a.txt", "avant"u8.ToArray());
        Assert.Single((await Chercher("avant")).Trouves);
        File.WriteAllText(f, "apres coup");
        Assert.Empty((await Chercher("avant")).Trouves);
        Assert.Single((await Chercher("coup")).Trouves);
    }

    /// <summary>Un double de tous les papiers de la maison n'a rien à faire dans les données d'Hygie, ni dans son suivi.</summary>
    [Fact]
    public async Task Rien_de_ce_qui_est_lu_n_est_ecrit()
    {
        Poser("a.txt", "motsecretdessai dans une lettre"u8.ToArray());
        Assert.Single((await Chercher("motsecretdessai")).Trouves);
        foreach (var f in Directory.Exists(Hygie.Coeur.Systeme.Produit.Donnees) ? Directory.GetFiles(Hygie.Coeur.Systeme.Produit.Donnees, "*", SearchOption.AllDirectories) : [])
        {
            using var flux = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Assert.DoesNotContain("motsecretdessai", new StreamReader(flux).ReadToEnd());
        }
    }

    [Fact]
    public void L_extrait_montre_les_mots_autour()
    {
        var texte = string.Join(' ', Enumerable.Range(1, 50).Select(i => $"mot{i}")) + " Chaudière fin";
        Assert.Equal("… mot45 mot46 mot47 mot48 mot49 mot50 Chaudière fin", TexteEcrit.Trouver(texte, "chaudiere"));
        Assert.Null(TexteEcrit.Trouver(texte, "chaudiere absente"));
    }
}
