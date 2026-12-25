using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Systeme;
using Windows.Data.Pdf;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Hygie.Coeur.Fichiers;

/// <param name="Cote">Longueur du plus grand côté, en points.</param>
public sealed record Allegement(string Nom, int Cote, double Qualite)
{
    public override string ToString() => Nom;
}

/// <param name="Copie">Vide si l'original est déjà aussi léger que ce qu'Hygie en ferait.</param>
public sealed record FichierPrepare(string Copie, long Avant, long Apres);

/// <summary>
/// Ce qu'on demande d'ordinaire à un site inconnu, avec ses propres photos et ses propres papiers : passer un HEIC en JPEG,
/// alléger une photo, réunir des scans en un PDF. Tout se fait sur ce PC, par ce que Windows sait déjà lire et écrire.
/// L'original ne change pas ; la copie garde la date de la photo, et perd le lieu.
/// </summary>
public static class PreparerFichier
{
    public const string Page = "Préparer un fichier";

    public static IReadOnlyList<string> Images { get; } = [".jpg", ".jpeg", ".png", ".heic", ".heif", ".webp", ".avif", ".bmp", ".tif", ".tiff", ".gif"];
    public static IReadOnlyList<Allegement> Allegements { get; } = [new("Pour un courriel", 2048, 0.82), new("Pour une annonce en ligne", 1280, 0.78), new("Presque la même, moins lourde", 4000, 0.85)];

    /// <summary>Au-delà, une image ferme à elle seule la mémoire d'un petit PC.</summary>
    private const long PointsMaximum = 200_000_000;

    private const int PagesMaximum = 500;
    private const string DateDePrise = "System.Photo.DateTaken";

    public static bool EstImage(string chemin) => Images.Contains(Path.GetExtension(chemin), StringComparer.OrdinalIgnoreCase);
    public static bool EstJpeg(string chemin) => Path.GetExtension(chemin).ToLowerInvariant() is ".jpg" or ".jpeg";
    public static bool EstPdf(string chemin) => Path.GetExtension(chemin).Equals(".pdf", StringComparison.OrdinalIgnoreCase);

    // --- Une image ---

    public static async Task<FichierPrepare> EnJpegAsync(string chemin, CancellationToken jeton) => (await CopierAsync(chemin, "", int.MaxValue, 0.92, garderLourde: true, jeton))!;

    /// <summary>Une copie plus petite, à côté de l'original.</summary>
    public static Task<FichierPrepare> AllegerAsync(string chemin, Allegement choix, CancellationToken jeton) => CopierAsync(chemin, $" ({Langue.T("allégée")})", choix.Cote, choix.Qualite, garderLourde: false, jeton);

    private static async Task<FichierPrepare> CopierAsync(string chemin, string suffixe, int cote, double qualite, bool garderLourde, CancellationToken jeton)
    {
        var original = new FileInfo(chemin);
        var copie = await PoserAsync(Path.GetDirectoryName(original.FullName)!, Path.GetFileNameWithoutExtension(chemin) + suffixe, ".jpg", async cible =>
        {
            using var source = Ouvrir(chemin);
            await EcrireJpegAsync(source.AsRandomAccessStream(), cible.AsRandomAccessStream(), cote, qualite, jeton);
            return garderLourde || cible.Length < original.Length;
        }, jeton);
        if (copie is null)
            return new("", original.Length, original.Length);
        // Un dossier de photos se trie par date : une copie du jour s'y perdrait.
        File.SetLastWriteTimeUtc(copie, original.LastWriteTimeUtc);
        return new(copie, original.Length, new FileInfo(copie).Length);
    }

    /// <summary>Écrit sous un nom provisoire, puis donne le premier nom libre. Nul si le travail n'a rien voulu garder.</summary>
    private static async Task<string?> PoserAsync(string dossier, string nom, string extension, Func<FileStream, Task<bool>> ecrire, CancellationToken jeton, string? impose = null)
    {
        using var tenu = DossierTenu.Creer(dossier);
        var provisoire = Path.Combine(dossier, $".{Guid.NewGuid():N}{DossierTenu.Partiel}");
        try
        {
            using (var cible = new FileStream(provisoire, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                if (!await ecrire(cible))
                    return null;
                await cible.FlushAsync(jeton);
            }
            jeton.ThrowIfCancellationRequested();
            var copie = impose ?? Enumerable.Range(1, 99).Select(i => Path.Combine(dossier, $"{nom}{(i == 1 ? "" : $" ({i})")}{extension}")).FirstOrDefault(c => !Path.Exists(c)) ?? throw new IOException($"Aucun nom libre à côté de {nom}{extension}.");
            File.Move(provisoire, copie, overwrite: impose is not null);
            return copie;
        }
        // Le décodeur dit « composant introuvable » quand il manque le format, et mille autres choses quand le fichier est abîmé.
        catch (COMException e) when (e.HResult is unchecked((int)0x88982F50) or unchecked((int)0xC00D5212) or unchecked((int)0x80040154))
        {
            throw new IOException("Windows ne sait pas lire ce format. Pour les photos HEIC, installe « Extensions d'image HEIF » et « Extensions vidéo HEVC » depuis le Microsoft Store.", e);
        }
        catch (Exception e) when (e is COMException or ArgumentException or InvalidOperationException or OverflowException or NotSupportedException or OutOfMemoryException) { throw new IOException("Ce fichier est abîmé, protégé ou trop grand : Windows ne l'ouvre pas.", e); }
        finally
        {
            if (File.Exists(provisoire))
                ExplorateurFichiers.SupprimerFichier(provisoire);
        }
    }

    private static FileStream Ouvrir(string chemin) => new(chemin, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);

    /// <returns>Largeur et hauteur, l'image remise droite.</returns>
    private static async Task<(int Largeur, int Hauteur)> EcrireJpegAsync(IRandomAccessStream source, IRandomAccessStream cible, int cote, double qualite, CancellationToken jeton)
    {
        var decodeur = await BitmapDecoder.CreateAsync(source).AsTask(jeton);
        double facteur = Math.Min(1, (double)cote / Math.Max(decodeur.PixelWidth, decodeur.PixelHeight));
        uint large = (uint)Math.Max(1, decodeur.PixelWidth * facteur), haut = (uint)Math.Max(1, decodeur.PixelHeight * facteur);
        if ((long)large * haut > PointsMaximum)
            throw new IOException("Cette image est trop grande pour être convertie telle quelle : allège-la plutôt.");
        var reduction = new BitmapTransform { ScaledWidth = large, ScaledHeight = haut, InterpolationMode = BitmapInterpolationMode.Fant };
        var lus = await decodeur.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, reduction, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb).AsTask(jeton);
        var points = lus.DetachPixelData();
        // Un JPEG n'a pas de transparence : sans fond blanc, un logo ou une capture sortirait sur du noir.
        for (int i = 0; i < points.Length; i += 4)
            if (points[i + 3] is < 255 and var a)
                (points[i], points[i + 1], points[i + 2], points[i + 3]) = ((byte)Math.Min(255, points[i] + 255 - a), (byte)Math.Min(255, points[i + 1] + 255 - a), (byte)Math.Min(255, points[i + 2] + 255 - a), 255);
        bool couchee = decodeur.PixelWidth == decodeur.OrientedPixelHeight && decodeur.PixelWidth != decodeur.OrientedPixelWidth;
        var (l, h) = couchee ? (haut, large) : (large, haut);
        var encodeur = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, cible, new BitmapPropertySet { ["ImageQuality"] = new((float)qualite, PropertyType.Single) }).AsTask(jeton);
        encodeur.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, l, h, 96, 96, points);
        if (await DateAsync(decodeur) is { } date)
            await encodeur.BitmapProperties.SetPropertiesAsync(new BitmapPropertySet { [DateDePrise] = new(date, PropertyType.DateTime) }).AsTask(jeton);
        await encodeur.FlushAsync().AsTask(jeton);
        return ((int)l, (int)h);
    }

    private static async Task<DateTimeOffset?> DateAsync(BitmapDecoder decodeur)
    {
        try { return (await decodeur.BitmapProperties.GetPropertiesAsync([DateDePrise])).TryGetValue(DateDePrise, out var v) && v.Value is DateTimeOffset d ? d : null; }
        // Un PNG ou un BMP n'a rien à dire là-dessus.
        catch (Exception e) when (e is COMException or ArgumentException or InvalidOperationException or NotSupportedException) { return null; }
    }

    // --- Un PDF de plusieurs scans ---

    /// <summary>Une page A4, en points d'imprimerie.</summary>
    private const double A4Large = 595.28, A4Haut = 841.89;

    /// <summary>Assez pour imprimer un A4 net, trois fois plus léger que l'original d'un téléphone.</summary>
    private const int CoteDeScan = 2480;

    /// <summary>Une page par image, dans l'ordre donné ; les pages d'un PDF y entrent comme des images.</summary>
    /// <param name="cible">Le PDF à écrire, choisi par l'utilisateur : la fenêtre de Windows lui a déjà demandé s'il remplace.</param>
    /// <returns>Le nombre de pages.</returns>
    public static async Task<int> ReunirAsync(IReadOnlyList<string> sources, string cible, IProgress<double>? avance, CancellationToken jeton)
    {
        cible = Path.GetFullPath(cible);
        if (sources.Any(s => Chemins.Egaux(Path.GetFullPath(s), cible)))
            throw new IOException("Ce PDF fait partie des fichiers à réunir : donne un autre nom.");
        int pages = 0;
        await PoserAsync(Path.GetDirectoryName(cible)!, "", ".pdf", async fichier =>
        {
            var pdf = new EcritPdf(fichier);
            for (int i = 0; i < sources.Count; i++)
            {
                using var source = Ouvrir(sources[i]);
                using var flux = source.AsRandomAccessStream();
                try
                {
                    if (EstPdf(sources[i]))
                        await AjouterPdfAsync(pdf, flux, jeton);
                    else
                        await AjouterImageAsync(pdf, flux, null, jeton);
                }
                catch (Exception e) when (e is COMException or ArgumentException or InvalidOperationException) { throw new IOException($"{Path.GetFileName(sources[i])} ne s'ouvre pas : abîmé, protégé par un mot de passe, ou d'un format que Windows ne lit pas.", e); }
                avance?.Report((i + 1.0) / sources.Count);
            }
            pdf.Finir();
            pages = pdf.Pages;
            // Relu par le lecteur de Windows avant d'être montré : un PDF mal formé ne se découvre sinon que chez le destinataire.
            fichier.Position = 0;
            if ((await PdfDocument.LoadFromStreamAsync(fichier.AsRandomAccessStream()).AsTask(jeton)).PageCount != pages)
                throw new IOException("Le PDF relu n'a pas le bon nombre de pages : Hygie ne l'a pas gardé.");
            return true;
        }, jeton, impose: cible);
        return pages;
    }

    private static async Task AjouterImageAsync(EcritPdf pdf, IRandomAccessStream flux, Size? page, CancellationToken jeton)
    {
        if (pdf.Pages >= PagesMaximum)
            throw new IOException($"Plus de {PagesMaximum} pages : fais-en plusieurs PDF.");
        using var jpeg = new MemoryStream();
        var (l, h) = await EcrireJpegAsync(flux, jpeg.AsRandomAccessStream(), CoteDeScan, 0.8, jeton);
        pdf.Ajouter(jpeg.ToArray(), l, h, page?.Width ?? (l > h ? A4Haut : A4Large), page?.Height ?? (l > h ? A4Large : A4Haut));
    }

    private static async Task AjouterPdfAsync(EcritPdf pdf, IRandomAccessStream flux, CancellationToken jeton)
    {
        var document = await PdfDocument.LoadFromStreamAsync(flux).AsTask(jeton);
        for (uint i = 0; i < document.PageCount; i++)
        {
            using var page = document.GetPage(i);
            using var peinte = new InMemoryRandomAccessStream();
            double grand = Math.Max(page.Size.Width, page.Size.Height);
            await page.RenderToStreamAsync(peinte, new() { DestinationWidth = (uint)Math.Max(1, page.Size.Width * CoteDeScan / grand) }).AsTask(jeton);
            // Windows compte en quatre-vingt-seizièmes de pouce, un PDF en soixante-douzièmes.
            await AjouterImageAsync(pdf, peinte, new(page.Size.Width * 0.75, page.Size.Height * 0.75), jeton);
        }
    }

    /// <summary>Le plus petit PDF qui soit : un catalogue, des pages, et sur chacune une image JPEG telle quelle.</summary>
    private sealed class EcritPdf
    {
        private readonly Stream _flux;
        private readonly List<long> _debuts = [0, 0];

        public int Pages => (_debuts.Count - 2) / 3;

        public EcritPdf(Stream flux)
        {
            _flux = flux;
            // Quatre octets non lisibles en commentaire : un logiciel de courriel ne prend pas ce fichier pour du texte.
            _flux.Write([.. "%PDF-1.4\n%"u8, 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n']);
        }

        public void Ajouter(byte[] jpeg, int large, int haut, double pageLarge, double pageHaute)
        {
            double echelle = Math.Min(pageLarge / large, pageHaute / haut);
            double l = large * echelle, h = haut * echelle;
            int page = _debuts.Count + 1;
            Objet($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {N(pageLarge)} {N(pageHaute)}] /Resources << /XObject << /I {page + 2} 0 R >> >> /Contents {page + 1} 0 R >>");
            Contenu("", Encoding.ASCII.GetBytes($"q {N(l)} 0 0 {N(h)} {N((pageLarge - l) / 2)} {N((pageHaute - h) / 2)} cm /I Do Q"));
            Contenu($"/Type /XObject /Subtype /Image /Width {large} /Height {haut} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode ", jpeg);
        }

        public void Finir()
        {
            int pages = Pages;
            Objet("<< /Type /Catalog /Pages 2 0 R >>", 1);
            Objet($"<< /Type /Pages /Count {pages} /Kids [{string.Join(' ', Enumerable.Range(0, pages).Select(i => $"{3 + i * 3} 0 R"))}] >>", 2);
            long table = _flux.Position;
            Texte($"xref\n0 {_debuts.Count + 1}\n0000000000 65535 f \n{string.Concat(_debuts.Select(d => $"{d:0000000000} 00000 n \n"))}trailer\n<< /Size {_debuts.Count + 1} /Root 1 0 R >>\nstartxref\n{table}\n%%EOF\n");
            _flux.Flush();
        }

        private void Objet(string corps, int numero = 0) { Debuter(ref numero); Texte($"{numero} 0 obj\n{corps}\nendobj\n"); }

        private void Contenu(string entete, byte[] octets)
        {
            int numero = 0;
            Debuter(ref numero);
            Texte($"{numero} 0 obj\n<< {entete}/Length {octets.Length} >>\nstream\n");
            _flux.Write(octets);
            Texte("\nendstream\nendobj\n");
        }

        private void Debuter(ref int numero)
        {
            if (numero == 0)
            {
                _debuts.Add(0);
                numero = _debuts.Count;
            }
            _debuts[numero - 1] = _flux.Position;
        }

        private void Texte(string texte) => _flux.Write(Encoding.ASCII.GetBytes(texte));
        private static string N(double n) => n.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
