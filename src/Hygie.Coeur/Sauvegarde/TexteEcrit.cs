using System.Collections.Concurrent;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Systeme;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace Hygie.Coeur.Sauvegarde;

/// <param name="Extrait">Les quelques mots autour de ce qui a été cherché.</param>
public sealed record EcritTrouve(string Chemin, string Extrait, DateTime Date, long Taille)
{
    public string Nom => Path.GetFileName(Chemin);
}

/// <param name="Lus">Documents et images dont le texte a été lu.</param>
/// <param name="NonLus">Abîmés, protégés par un mot de passe, ou ouverts ailleurs.</param>
/// <param name="EnLigne">Laissés : les lire les téléchargerait.</param>
/// <param name="SansMoteur">Windows n'a aucune langue de lecture d'image installée : ni photo ni scan n'a été lu.</param>
public sealed record BilanEcrits(IReadOnlyList<EcritTrouve> Trouves, int Lus, int NonLus, int EnLigne, bool SansMoteur);

/// <summary>
/// Chercher un mot écrit dans un document, un scan ou une capture d'écran. La lecture des images est celle de Windows, sur
/// ce PC. Ce qui a été lu reste en mémoire tant qu'Hygie est ouverte, et ne s'écrit nulle part : ce serait un double de tous
/// les papiers de la maison.
/// </summary>
public static class TexteEcrit
{
    private const long TailleImage = 40L << 20, TailleDocument = 100L << 20;
    private const int TailleTexte = 2 << 20, TailleMorceau = 40 << 20, PagesLues = 12, LargeurPage = 1700, Montres = 200;
    internal const long LettresGardees = 60_000_000;

    private static readonly HashSet<string> Images = new([".jpg", ".jpeg", ".png", ".tif", ".tiff", ".bmp", ".webp", ".heic"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Archives = new([".docx", ".docm", ".xlsx", ".xlsm", ".pptx", ".odt", ".ods", ".odp"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Textes = new([".txt", ".csv", ".md", ".eml", ".htm", ".html", ".rtf", ".log"], StringComparer.OrdinalIgnoreCase);

    private static readonly ConcurrentDictionary<(string Chemin, long Taille, DateTime Date), string> Memoire = new();
    private static long _lettres;

    /// <summary>Documents, Bureau, Téléchargements et les captures d'écran. Pas toutes les photos : il y en a des milliers, et rien d'écrit dessus.</summary>
    public static IReadOnlyList<string> DossiersDOrigine()
    {
        var images = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        return new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Suggestions.Examen.DossierTelechargements(),
            Path.Combine(images, "Screenshots"), Path.Combine(images, "Captures d'écran"), Path.Combine(images, "Scans"),
        }.Where(d => Path.IsPathFullyQualified(d) && Directory.Exists(d)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static async Task<BilanEcrits> ChercherAsync(IReadOnlyList<string> dossiers, string cherche, IProgress<(int Vus, int Total)>? avance, CancellationToken jeton)
    {
        if (cherche.Trim().Length < 2)
            throw new IOException("Tape au moins deux lettres du mot à chercher.");
        int enLigne = 0, lus = 0, nonLus = 0, vus = 0;
        var fichiers = new List<FileInfo>();
        foreach (var f in dossiers.Where(Directory.Exists).SelectMany(d => ExplorateurFichiers.Fichiers(new DirectoryInfo(d), "*", recursif: true, jeton, FichierPerdu.Ecarte)).DistinctBy(f => f.FullName, StringComparer.OrdinalIgnoreCase))
            if (!SeLit(f))
                continue;
            else if (CopieSauvegarde.EstEnLigne(f))
                enLigne++;
            else
                fichiers.Add(f);
        var trouves = new ConcurrentBag<EcritTrouve>();
        // Lire une image occupe un cœur entier : la moitié du PC, au plus, reste à cette recherche.
        await Parallel.ForEachAsync(fichiers.OrderByDescending(f => f.LastWriteTimeUtc), new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 6), CancellationToken = jeton }, async (f, _) =>
        {
            if (await LireAsync(f) is { } texte)
            {
                Interlocked.Increment(ref lus);
                if (Trouver(texte, cherche) is { } extrait)
                    trouves.Add(new(f.FullName, extrait, f.LastWriteTime, f.Length));
            }
            else
                Interlocked.Increment(ref nonLus);
            avance?.Report((Interlocked.Increment(ref vus), fichiers.Count));
        });
        // Le mot cherché peut être un nom ou une maladie : il n'entre pas dans le suivi.
        Suivi.Noter("texte écrit", $"{lus} lus, {nonLus} non lus, {trouves.Count} trouvés");
        return new(trouves.OrderByDescending(t => t.Date).Take(Montres).ToList(), lus, nonLus, enLigne, Moteur() is null && fichiers.Any(f => Images.Contains(f.Extension)));
    }

    internal static bool SeLit(FileInfo f) => !f.Name.StartsWith("~$", StringComparison.Ordinal) && f.Length > 0
        && (Images.Contains(f.Extension) ? f.Length <= TailleImage : (Archives.Contains(f.Extension) || Textes.Contains(f.Extension) || f.Extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase)) && f.Length <= TailleDocument);

    /// <summary>Les mots autour du premier trouvé ; nul si l'un des mots cherchés manque.</summary>
    internal static string? Trouver(string texte, string cherche)
    {
        if (!RechercheTexte.Contient(texte, cherche))
            return null;
        var premier = RechercheTexte.Aplatir(cherche).Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
        var mots = texte.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        int ici = Math.Max(0, Array.FindIndex(mots, m => RechercheTexte.Aplatir(m).Contains(premier, StringComparison.Ordinal)));
        int debut = Math.Max(0, ici - 6), fin = Math.Min(mots.Length, ici + 10);
        var extrait = string.Join(' ', mots[debut..fin]);
        if (extrait.Length > 240)
            extrait = extrait[..240];
        return (debut > 0 ? "… " : "") + extrait + (fin < mots.Length ? " …" : "");
    }

    /// <summary>Le texte du fichier ; nul s'il ne se laisse pas lire.</summary>
    internal static async Task<string?> LireAsync(FileInfo f)
    {
        var cle = (f.FullName, f.Length, f.LastWriteTimeUtc);
        if (Memoire.TryGetValue(cle, out var deja))
            return deja;
        try
        {
            var texte = Images.Contains(f.Extension) ? await DImageAsync(f.FullName) : f.Extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase) ? await DePdfAsync(f.FullName)
                : Archives.Contains(f.Extension) ? DArchive(f.FullName) : DeTexte(f);
            // Au-delà, un fichier se relira la prochaine fois : des milliers de journaux rempliraient la mémoire du PC.
            if (texte is not null && Interlocked.Read(ref _lettres) + texte.Length <= LettresGardees && Memoire.TryAdd(cle, texte))
                Interlocked.Add(ref _lettres, texte.Length);
            return texte;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or COMException or ArgumentException or InvalidOperationException or OverflowException or InvalidDataException or NotSupportedException or XmlException or OutOfMemoryException) { return null; }
    }

    // --- Images et scans ---

    /// <summary>Un moteur ne sert qu'à une image à la fois ; nul si Windows n'a pas la langue.</summary>
    private static OcrEngine? Moteur() => OcrEngine.TryCreateFromUserProfileLanguages();

    private static FileStream Ouvrir(string chemin) => new(chemin, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);

    private static async Task<string?> DImageAsync(string chemin)
    {
        if (Moteur() is not { } moteur)
            return null;
        using var flux = Ouvrir(chemin);
        return await DImageAsync(moteur, flux.AsRandomAccessStream());
    }

    private static async Task<string> DImageAsync(OcrEngine moteur, IRandomAccessStream flux)
    {
        var decodeur = await BitmapDecoder.CreateAsync(flux);
        double grand = Math.Max(decodeur.PixelWidth, decodeur.PixelHeight);
        // Une photo de 48 millions de points ne se lit pas mieux à pleine taille, seulement plus lentement.
        double facteur = Math.Min(1, Math.Min(3200, OcrEngine.MaxImageDimension) / grand);
        var reduction = new BitmapTransform { ScaledWidth = (uint)Math.Max(1, decodeur.PixelWidth * facteur), ScaledHeight = (uint)Math.Max(1, decodeur.PixelHeight * facteur), InterpolationMode = BitmapInterpolationMode.Fant };
        using var image = await decodeur.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, reduction, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
        return string.Join('\n', (await moteur.RecognizeAsync(image)).Lines.Select(l => l.Text));
    }

    /// <summary>Un PDF scanné et un PDF écrit se lisent pareil : chaque page est peinte, puis lue.</summary>
    private static async Task<string?> DePdfAsync(string chemin)
    {
        if (Moteur() is not { } moteur)
            return null;
        using var flux = Ouvrir(chemin);
        var document = await PdfDocument.LoadFromStreamAsync(flux.AsRandomAccessStream());
        var texte = new StringBuilder();
        for (uint i = 0; i < Math.Min(document.PageCount, PagesLues); i++)
        {
            using var page = document.GetPage(i);
            using var peinte = new InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(peinte, new PdfPageRenderOptions { DestinationWidth = LargeurPage });
            texte.AppendLine(await DImageAsync(moteur, peinte));
        }
        return texte.ToString();
    }

    // --- Documents ---

    private static string DArchive(string chemin)
    {
        using var flux = Ouvrir(chemin);
        using var archive = new ZipArchive(flux, ZipArchiveMode.Read);
        var texte = new StringBuilder();
        foreach (var e in archive.Entries.Where(e => e.FullName is "word/document.xml" or "xl/sharedStrings.xml" or "content.xml" || e.FullName.StartsWith("ppt/slides/slide", StringComparison.Ordinal)))
        {
            using var lecteur = XmlReader.Create(e.Open(), new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = TailleMorceau });
            while (lecteur.Read() && texte.Length < TailleTexte)
                if (lecteur.NodeType is XmlNodeType.Text or XmlNodeType.SignificantWhitespace)
                    texte.Append(lecteur.Value);
                // Word coupe un mot en plusieurs morceaux ; seule la fin d'un paragraphe ou d'une case sépare.
                else if (lecteur.NodeType == XmlNodeType.EndElement && lecteur.LocalName is "p" or "si" or "tab" or "h")
                    texte.Append('\n');
        }
        return texte.ToString();
    }

    private static string DeTexte(FileInfo f)
    {
        using var flux = Ouvrir(f.FullName);
        var octets = new byte[Math.Min(f.Length, TailleTexte)];
        octets = octets[..flux.ReadAtLeast(octets, octets.Length, throwOnEndOfStream: false)];
        try { return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(octets); }
        // Un texte d'avant : ses accents tiennent sur un octet. Coupé au milieu d'une lettre, un texte récent aussi se lit ainsi.
        catch (DecoderFallbackException) { return Encoding.Latin1.GetString(octets); }
    }

    internal static void Oublier()
    {
        Memoire.Clear();
        Interlocked.Exchange(ref _lettres, 0);
    }
}
