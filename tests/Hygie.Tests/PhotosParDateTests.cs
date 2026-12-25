using Hygie.Coeur.Espace;
using Windows.Foundation;
using Windows.Graphics.Imaging;

namespace Hygie.Tests;

[Collection("Sauvegardes")]
public sealed class PhotosParDateTests : IDisposable
{
    private readonly string _bac = Directory.CreateTempSubdirectory("hygie-pardate-").FullName, _ancien = PhotosParDate.Carnet;
    private readonly Func<string, bool> _programmes = MisDeCote.DesProgrammes;
    private static readonly DateTime Midi = new(2026, 12, 25, 12, 0, 0);

    public PhotosParDateTests()
    {
        Directory.CreateDirectory(Vrac);
        PhotosParDate.Carnet = Path.Combine(_bac, "carnet", "photos.json");
        MisDeCote.DesProgrammes = _ => false;
    }

    public void Dispose()
    {
        (PhotosParDate.Carnet, MisDeCote.DesProgrammes) = (_ancien, _programmes);
        Directory.Delete(_bac, recursive: true);
    }

    private string Vrac => Path.Combine(_bac, "photos");

    private string Poser(string nom, string contenu = "x", DateTime? date = null)
    {
        var chemin = Path.Combine(Vrac, nom);
        Directory.CreateDirectory(Path.GetDirectoryName(chemin)!);
        File.WriteAllText(chemin, contenu);
        File.SetCreationTime(chemin, date ?? new(2026, 1, 5));
        File.SetLastWriteTime(chemin, date ?? new(2026, 1, 5));
        return chemin;
    }

    private async Task PhotoAsync(string nom, DateTime prise)
    {
        using var flux = new FileStream(Path.Combine(Vrac, nom), FileMode.Create, FileAccess.ReadWrite);
        var e = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, flux.AsRandomAccessStream());
        e.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, 8, 8, 96, 96, new byte[256]);
        await e.BitmapProperties.SetPropertiesAsync(new BitmapPropertySet { ["System.Photo.DateTaken"] = new(new DateTimeOffset(prise), PropertyType.DateTime) });
        await e.FlushAsync();
    }

    private Task<PhotosVues> PrevoirAsync() => PhotosParDate.PrevoirAsync(Vrac, Midi, null, CancellationToken.None);

    [Theory]
    [InlineData("IMG_20240714_210500.jpg", "2024-07-14")]
    [InlineData("IMG-20240714-WA0003.jpg", "2024-07-14")]
    [InlineData("PXL_20240714_190500123.jpg", "2024-07-14")]
    [InlineData("2024-07-14 21.05.00.png", "2024-07-14")]
    [InlineData("Screenshot_2024.07.14.png", "2024-07-14")]
    [InlineData("DSC_0042.jpg", null)]
    [InlineData("20241399.jpg", null)] // Ni mois treize ni jour quatre-vingt-dix-neuf.
    [InlineData("facture 120240714.jpg", null)] // Un numéro plus long n'est pas une date.
    [InlineData("2024-0714.jpg", null)]
    public void La_date_se_lit_dans_le_nom(string nom, string? attendue) => Assert.Equal(attendue, PhotosParDate.DuNom(nom)?.ToString("yyyy-MM-dd"));

    [Fact]
    public async Task La_photo_parle_avant_son_nom_et_son_nom_avant_le_fichier()
    {
        await PhotoAsync("IMG_20200101_000000.jpg", new(2023, 8, 31, 23, 30, 0));
        await PhotoAsync("horloge perdue 20210305.jpg", new(1980, 1, 1));
        Poser("WhatsApp 2022-02-03.jpg");
        Poser("sans rien.jpg", date: new(2025, 6, 7));
        Poser("notes.txt");
        Poser(@"Album\IMG_20210101.jpg");

        var vues = (await PrevoirAsync()).Photos.ToDictionary(p => Path.GetFileName(p.Chemin), p => (p.Sous, p.Source));

        Assert.Equal(4, vues.Count);
        Assert.Equal((@"2023\2023-08", SourceDate.Photo), vues["IMG_20200101_000000.jpg"]);
        Assert.Equal((@"2021\2021-03", SourceDate.Nom), vues["horloge perdue 20210305.jpg"]);
        Assert.Equal((@"2022\2022-02", SourceDate.Nom), vues["WhatsApp 2022-02-03.jpg"]);
        Assert.Equal((@"2025\2025-06", SourceDate.Fichier), vues["sans rien.jpg"]);
    }

    [Fact]
    public async Task Le_film_et_les_retouches_suivent_leur_photo()
    {
        await PhotoAsync("IMG_12.jpg", new(2024, 5, 31, 23, 59, 0));
        Poser("IMG_12.mov", date: new(2024, 6, 1));
        Poser("IMG_12.AAE", date: new(2026, 1, 1));
        Poser("seul.aae");

        var vues = (await PrevoirAsync()).Photos;

        Assert.Equal(3, vues.Count);
        Assert.All(vues, p => Assert.Equal((@"2024\2024-05", SourceDate.Photo), (p.Sous, p.Source)));
    }

    [Fact]
    public async Task Tout_se_range_et_tout_revient()
    {
        Poser("IMG_20240714.jpg", "a");
        Poser("IMG_20240802.jpg", "b");
        Poser(@"2024\2024-07\IMG_20240714.jpg", "déjà là");

        var bilan = PhotosParDate.Ranger(Vrac, (await PrevoirAsync()).Photos, Midi, CancellationToken.None);

        Assert.Equal((2, 0), (bilan.Faits, bilan.Laisses.Count));
        Assert.Equal("déjà là", File.ReadAllText(Path.Combine(Vrac, @"2024\2024-07\IMG_20240714.jpg")));
        Assert.Equal("a", File.ReadAllText(Path.Combine(Vrac, @"2024\2024-07\IMG_20240714 (2).jpg")));
        Assert.Empty((await PrevoirAsync()).Photos);

        Assert.Equal(2, PhotosParDate.Defaire(PhotosParDate.Dernier(Vrac)!).Faits);
        Assert.Equal("a", File.ReadAllText(Path.Combine(Vrac, "IMG_20240714.jpg")));
        Assert.True(File.Exists(Path.Combine(Vrac, @"2024\2024-07\IMG_20240714.jpg")));
        Assert.False(Directory.Exists(Path.Combine(Vrac, @"2024\2024-08")));
        Assert.Null(PhotosParDate.Dernier(Vrac));
    }

    [Fact]
    public async Task Defaire_ne_retire_jamais_le_dossier_des_photos()
    {
        Poser("IMG_20240714.jpg");
        PhotosParDate.Ranger(Vrac, (await PrevoirAsync()).Photos, Midi, CancellationToken.None);
        File.Delete(Path.Combine(Vrac, @"2024\2024-07\IMG_20240714.jpg"));

        PhotosParDate.Defaire(PhotosParDate.Dernier(Vrac)!);

        Assert.True(Directory.Exists(Vrac));
        Assert.Empty(Directory.GetFileSystemEntries(Vrac));
    }

    [Fact]
    public void Un_carnet_truque_ne_sort_rien_d_ailleurs()
    {
        Poser(@"Album\prive.jpg");
        Poser(@"2024\2023-07\autre.jpg");

        var bilan = PhotosParDate.Defaire(new(Midi, Vrac, [new("a.jpg", @"Album\prive.jpg"), new("b.jpg", @"2024\2023-07\autre.jpg"), new("c.jpg", @"2024\2024-07\..\..\Album\prive.jpg"), new("d.jpg", null!)]));

        Assert.Equal(0, bilan.Faits);
        Assert.Empty(Directory.GetFiles(Vrac));
        MisDeCote.DesProgrammes = _ => true;
        Assert.Throws<IOException>(() => PhotosParDate.Defaire(new(Midi, Vrac, [])));
        Assert.Throws<IOException>(() => PhotosParDate.Ranger(Vrac, [], Midi, CancellationToken.None));
    }

    [Fact]
    public async Task Arreter_garde_de_quoi_revenir()
    {
        Poser("IMG_20240714.jpg");
        var photos = (await PrevoirAsync()).Photos;
        using var arret = new CancellationTokenSource();
        arret.Cancel();

        Assert.Equal(0, PhotosParDate.Ranger(Vrac, photos, Midi, arret.Token).Faits);
        Assert.True(File.Exists(Path.Combine(Vrac, "IMG_20240714.jpg")));
    }
}
