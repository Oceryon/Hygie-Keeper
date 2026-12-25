using Hygie.Coeur.Confidentialite;
using Hygie.Coeur.Fichiers;
using Windows.Data.Pdf;
using Windows.Foundation;
using Windows.Graphics.Imaging;

namespace Hygie.Tests;

/// <summary>De vraies images, écrites puis relues par Windows : les couleurs, le sens, la date et le lieu.</summary>
public sealed class PreparerFichierTests : IDisposable
{
    private readonly string _bac = Directory.CreateTempSubdirectory("hygie-preparer-").FullName;
    private static readonly DateTimeOffset Prise = new(2024, 7, 14, 21, 5, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2024, 7, 14, 21, 5, 0)));

    public void Dispose() => Directory.Delete(_bac, recursive: true);

    /// <summary>Moitié gauche rouge, moitié droite bleue ; du bruit pour qu'elle pèse.</summary>
    private async Task<string> ImageAsync(string nom, int l, int h, Guid? encodeur = null, bool bruit = false, ushort sens = 1, bool notes = false, byte opaque = 255)
    {
        var chemin = Path.Combine(_bac, nom);
        var points = new byte[l * h * 4];
        var hasard = new Random(7);
        for (int i = 0; i < l * h; i++)
        {
            bool gauche = i % l < l / 2;
            byte b = bruit ? (byte)hasard.Next(60) : (byte)0;
            (points[i * 4], points[i * 4 + 1], points[i * 4 + 2], points[i * 4 + 3]) = opaque == 0 ? ((byte)0, (byte)0, (byte)0, (byte)0) : ((byte)((gauche ? b : 255) * opaque / 255), (byte)(b * opaque / 255), (byte)((gauche ? 255 : b) * opaque / 255), opaque);
        }
        using var flux = new FileStream(chemin, FileMode.Create, FileAccess.ReadWrite);
        var e = await BitmapEncoder.CreateAsync(encodeur ?? BitmapEncoder.JpegEncoderId, flux.AsRandomAccessStream());
        e.SetPixelData(BitmapPixelFormat.Bgra8, encodeur == BitmapEncoder.PngEncoderId ? BitmapAlphaMode.Premultiplied : BitmapAlphaMode.Ignore, (uint)l, (uint)h, 96, 96, points);
        if (notes)
            await e.BitmapProperties.SetPropertiesAsync(new BitmapPropertySet
            {
                ["System.Photo.Orientation"] = new(sens, PropertyType.UInt16), ["System.Photo.DateTaken"] = new(Prise, PropertyType.DateTime),
                ["System.GPS.LatitudeRef"] = new("N", PropertyType.String), ["System.GPS.LatitudeNumerator"] = new(new uint[] { 48, 51, 30 }, PropertyType.UInt32Array), ["System.GPS.LatitudeDenominator"] = new(new uint[] { 1, 1, 1 }, PropertyType.UInt32Array),
                ["System.GPS.LongitudeRef"] = new("E", PropertyType.String), ["System.GPS.LongitudeNumerator"] = new(new uint[] { 2, 17, 40 }, PropertyType.UInt32Array), ["System.GPS.LongitudeDenominator"] = new(new uint[] { 1, 1, 1 }, PropertyType.UInt32Array),
            });
        await e.FlushAsync();
        return chemin;
    }

    private static async Task<(int L, int H, Func<int, int, (byte R, byte V, byte B)> Point, DateTimeOffset? Prise)> LireAsync(string chemin)
    {
        using var flux = File.OpenRead(chemin);
        var d = await BitmapDecoder.CreateAsync(flux.AsRandomAccessStream());
        var p = (await d.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, new(), ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage)).DetachPixelData();
        int l = (int)d.OrientedPixelWidth;
        DateTimeOffset? date = null;
        try { date = (await d.BitmapProperties.GetPropertiesAsync(["System.Photo.DateTaken"])).TryGetValue("System.Photo.DateTaken", out var v) ? v.Value as DateTimeOffset? : null; }
        catch (Exception) { }
        return (l, (int)d.OrientedPixelHeight, (x, y) => (p[(y * l + x) * 4 + 2], p[(y * l + x) * 4 + 1], p[(y * l + x) * 4]), date);
    }

    [Fact]
    public async Task Un_png_devient_un_jpeg_a_cote_et_l_original_ne_bouge_pas()
    {
        var png = await ImageAsync("capture.png", 80, 40, BitmapEncoder.PngEncoderId);
        var avant = File.ReadAllBytes(png);

        var fait = await PreparerFichier.EnJpegAsync(png, default);
        var second = await PreparerFichier.EnJpegAsync(png, default);

        Assert.Equal(Path.Combine(_bac, "capture.jpg"), fait.Copie);
        Assert.Equal(Path.Combine(_bac, "capture (2).jpg"), second.Copie);
        Assert.Equal(avant, File.ReadAllBytes(png));
        var lue = await LireAsync(fait.Copie);
        Assert.Equal((80, 40), (lue.L, lue.H));
        Assert.True(lue.Point(10, 20) is { R: > 220, B: < 40 });
        Assert.True(lue.Point(70, 20) is { R: < 40, B: > 220 });
        Assert.Equal(3, Directory.GetFiles(_bac).Length);
    }

    [Fact]
    public async Task Le_transparent_devient_blanc()
    {
        var fait = await PreparerFichier.EnJpegAsync(await ImageAsync("logo.png", 16, 16, BitmapEncoder.PngEncoderId, opaque: 0), default);

        Assert.True((await LireAsync(fait.Copie)).Point(8, 8) is { R: > 250, V: > 250, B: > 250 });
        // Rouge à moitié transparent : rose sur du blanc, et non brun sur du noir.
        fait = await PreparerFichier.EnJpegAsync(await ImageAsync("voile.png", 32, 16, BitmapEncoder.PngEncoderId, opaque: 128), default);
        Assert.True((await LireAsync(fait.Copie)).Point(4, 8) is { R: > 240, V: > 110 and < 145, B: > 110 and < 145 });
    }

    [Fact]
    public async Task Allegee_elle_garde_son_sens_et_sa_date_et_perd_le_lieu()
    {
        // Tournée d'un quart de tour : la gauche rouge de l'image brute se montre en haut.
        var photo = await ImageAsync("IMG_1.jpg", 1600, 800, bruit: true, sens: 6, notes: true);
        File.SetLastWriteTime(photo, new DateTime(2024, 7, 15, 8, 0, 0));
        Assert.Contains(AvantDEnvoyer.Examiner(photo).Infos, i => i.Genre == GenreCache.Lieu);

        var fait = await PreparerFichier.AllegerAsync(photo, new("essai", 400, 0.8), default);

        Assert.Equal("IMG_1 (allégée).jpg", Path.GetFileName(fait.Copie));
        Assert.True(fait.Apres < fait.Avant / 4);
        var lue = await LireAsync(fait.Copie);
        Assert.Equal((200, 400), (lue.L, lue.H));
        Assert.True(lue.Point(100, 50) is { R: > 200, B: < 80 });
        Assert.True(lue.Point(100, 350) is { R: < 80, B: > 200 });
        Assert.Equal(Prise, lue.Prise);
        Assert.DoesNotContain(AvantDEnvoyer.Examiner(fait.Copie).Infos, i => i.Genre == GenreCache.Lieu);
        Assert.Equal(File.GetLastWriteTimeUtc(photo), File.GetLastWriteTimeUtc(fait.Copie));
    }

    [Fact]
    public async Task Une_photo_deja_legere_n_est_pas_recopiee()
    {
        var photo = await ImageAsync("petite.jpg", 64, 64);
        var fait = await PreparerFichier.AllegerAsync(photo, new("essai", 2048, 1), default);

        Assert.Equal("", fait.Copie);
        Assert.Single(Directory.GetFiles(_bac));
    }

    [Fact]
    public async Task Les_scans_font_un_pdf_dans_l_ordre_donne()
    {
        var debout = await ImageAsync("b.jpg", 200, 300);
        var couche = await ImageAsync("a.png", 300, 200, BitmapEncoder.PngEncoderId);
        var cible = Path.Combine(_bac, "dossier.pdf");

        Assert.Equal(2, await PreparerFichier.ReunirAsync([debout, couche], cible, null, default));

        // Un PDF entre à son tour dans un autre, et le nouveau remplace celui qu'on a choisi d'écraser.
        var tout = Path.Combine(_bac, "tout.pdf");
        File.WriteAllText(tout, "ancien");
        Assert.Equal(3, await PreparerFichier.ReunirAsync([couche, cible], tout, null, default));
        using var flux = File.OpenRead(tout);
        var pdf = await PdfDocument.LoadFromStreamAsync(flux.AsRandomAccessStream());
        bool Couchee(uint i) { using var p = pdf.GetPage(i); return p.Size.Width > p.Size.Height; }
        Assert.Equal(new[] { true, false, true }, new[] { Couchee(0), Couchee(1), Couchee(2) });
        Assert.Equal(4, Directory.GetFiles(_bac).Length);
    }

    [Fact]
    public async Task La_page_du_pdf_montre_l_image()
    {
        var cible = Path.Combine(_bac, "un.pdf");
        await PreparerFichier.ReunirAsync([await ImageAsync("b.jpg", 200, 300)], cible, null, default);

        using var flux = File.OpenRead(cible);
        using var page = (await PdfDocument.LoadFromStreamAsync(flux.AsRandomAccessStream())).GetPage(0);
        var png = Path.Combine(_bac, "page.png");
        using (var f = new FileStream(png, FileMode.Create, FileAccess.ReadWrite))
            await page.RenderToStreamAsync(f.AsRandomAccessStream());
        var lue = await LireAsync(png);
        Assert.True(lue.Point(lue.L / 4, lue.H / 2) is { R: > 220, B: < 40 });
        Assert.True(lue.Point(lue.L * 3 / 4, lue.H / 2) is { R: < 40, B: > 220 });
    }

    [Fact]
    public async Task Un_fichier_abime_se_dit_et_ne_laisse_rien()
    {
        var faux = Path.Combine(_bac, "faux.heic");
        File.WriteAllText(faux, "rien d'une photo");
        var bon = await ImageAsync("b.jpg", 20, 20);
        var ancien = Path.Combine(_bac, "ancien.pdf");
        File.WriteAllText(ancien, "à garder");

        await Assert.ThrowsAsync<IOException>(() => PreparerFichier.EnJpegAsync(faux, default));
        await Assert.ThrowsAsync<IOException>(() => PreparerFichier.ReunirAsync([bon, faux], ancien, null, default));
        await Assert.ThrowsAsync<IOException>(() => PreparerFichier.ReunirAsync([bon, ancien], ancien.ToUpperInvariant(), null, default));
        Assert.Equal("à garder", File.ReadAllText(ancien));
        Assert.Equal(3, Directory.GetFiles(_bac, "*", new EnumerationOptions { AttributesToSkip = 0 }).Length);
    }

    [Fact]
    public async Task Arreter_ne_laisse_pas_de_moitie()
    {
        using var arret = new CancellationTokenSource();
        arret.Cancel();
        var photo = await ImageAsync("b.jpg", 200, 200);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PreparerFichier.EnJpegAsync(photo, arret.Token));
        Assert.Single(Directory.GetFiles(_bac, "*", new EnumerationOptions { AttributesToSkip = 0 }));
    }
}
