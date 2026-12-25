using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Systeme;
using Windows.Graphics.Imaging;
using StorageFile = Windows.Storage.StorageFile;

namespace Hygie.Coeur.Espace;

/// <summary>D'où vient la date, de la plus sûre à la moins sûre.</summary>
public enum SourceDate { Photo, Nom, Fichier }

/// <param name="Sous">Où elle irait dans son dossier : « 2024\2024-07 ».</param>
public sealed record PhotoAPlacer(string Chemin, long Taille, DateTime Date, SourceDate Source)
{
    public string Sous => PhotosParDate.Sous(Date);
}

/// <param name="EnLigne">Gardées en ligne seulement : les lire les ferait toutes revenir.</param>
public sealed record PhotosVues(IReadOnlyList<PhotoAPlacer> Photos, int EnLigne);

/// <summary>
/// Des années de photos en vrac, rangées dans un dossier par année et un par mois, au même endroit. La date est celle que
/// l'appareil a écrite dans la photo, sinon celle que porte son nom. Celle du fichier ne vaut rien après une copie d'un PC
/// à l'autre : ces photos-là se montrent à part. Les sous-dossiers ne bougent pas, un album a déjà été rangé par quelqu'un.
/// </summary>
public static partial class PhotosParDate
{

    private static readonly string[] Images = [".jpg", ".jpeg", ".heic", ".heif", ".png", ".webp", ".avif", ".tif", ".tiff", ".gif", ".dng", ".cr2", ".cr3", ".nef", ".arw", ".orf", ".rw2", ".raf"];
    private static readonly string[] Videos = [".mp4", ".mov", ".m4v", ".avi", ".3gp", ".mts", ".wmv", ".mkv"];

    /// <summary>Retouches d'un iPhone, notes d'un logiciel photo, miniatures d'une caméra : ils ne servent qu'à côté de leur photo.</summary>
    private static readonly string[] Suivants = [".aae", ".xmp", ".thm"];

    /// <summary>Avant, un appareil qui a perdu l'heure ; après, une horloge en avance.</summary>
    private static readonly DateTime Debut = new(1990, 1, 2);

    internal static string Carnet { get; set; } = Path.Combine(Produit.Donnees, "photos-rangees.json");
    private static CarnetDeRangement Moteur => new(Carnet, "");

    /// <summary>Les chiffres se trient tout seuls, et se lisent dans toutes les langues.</summary>
    internal static string Sous(DateTime date) => Path.Combine(date.ToString("yyyy", CultureInfo.InvariantCulture), date.ToString("yyyy-MM", CultureInfo.InvariantCulture));

    public static string? Refus(string dossier)
    {
        if (!Path.IsPathFullyQualified(dossier) || dossier.StartsWith(@"\\", StringComparison.Ordinal) || !Directory.Exists(dossier))
            return "Ce dossier est introuvable sur ce PC.";
        return MisDeCote.DesProgrammes(dossier) ? "C'est le dossier d'un programme ou de Windows : ses images lui servent là où elles sont." : null;
    }

    /// <summary>Lit les dates sans rien toucher.</summary>
    public static async Task<PhotosVues> PrevoirAsync(string dossier, DateTime maintenant, IProgress<double>? avance, CancellationToken jeton)
    {
        if (Refus(dossier) is { } refus)
            throw new IOException(refus);
        var tous = new DirectoryInfo(dossier).EnumerateFiles("*", new EnumerationOptions { AttributesToSkip = FileAttributes.Hidden | FileAttributes.System, IgnoreInaccessible = true })
            .Where(f => f.Length > 0 && Extensions.Contains(f.Extension.ToLowerInvariant()) && !CopieSauvegarde.EstUnLien(f)).ToList();
        var ici = tous.Where(f => !CopieSauvegarde.EstEnLigne(f)).ToList();
        var lues = new (DateTime Date, SourceDate Source)?[ici.Count];
        int faites = 0;
        await Parallel.ForAsync(0, ici.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4), CancellationToken = jeton }, async (i, _) =>
        {
            lues[i] = await DaterAsync(ici[i], maintenant);
            avance?.Report((double)Interlocked.Increment(ref faites) / ici.Count);
        });
        return new(Accorder(ici.Select((f, i) => (f, lues[i]))), tous.Count - ici.Count);
    }

    private static readonly HashSet<string> Extensions = [.. Images, .. Videos, .. Suivants];

    /// <summary>« IMG_12.heic », son film « IMG_12.mov » et ses retouches « IMG_12.aae » vont ensemble, à la date de la photo.</summary>
    private static IReadOnlyList<PhotoAPlacer> Accorder(IEnumerable<(FileInfo Fichier, (DateTime Date, SourceDate Source)? Lue)> lues) => lues
        .GroupBy(x => Path.GetFileNameWithoutExtension(x.Fichier.Name), StringComparer.CurrentCultureIgnoreCase)
        .SelectMany(g =>
        {
            var tete = g.Where(x => x.Lue is not null).OrderBy(x => x.Lue!.Value.Source).ThenBy(x => Array.IndexOf(Images, x.Fichier.Extension.ToLowerInvariant()) is var rang && rang < 0 ? int.MaxValue : rang).FirstOrDefault();
            // Des notes sans leur photo n'ont rien à faire ailleurs que là où on les a laissées.
            return tete.Lue is not { } date ? [] : g.Select(x => new PhotoAPlacer(x.Fichier.FullName, x.Fichier.Length, date.Date, date.Source));
        })
        .OrderBy(p => p.Date).ThenBy(p => p.Chemin, StringComparer.CurrentCultureIgnoreCase).ToList();

    private static async Task<(DateTime, SourceDate)?> DaterAsync(FileInfo f, DateTime maintenant)
    {
        var extension = f.Extension.ToLowerInvariant();
        if (Suivants.Contains(extension))
            return null;
        if ((Images.Contains(extension) ? await DeLaPhotoAsync(f.FullName) : await DeLaVideoAsync(f.FullName)) is { } prise && Plausible(prise, maintenant))
            return (prise, SourceDate.Photo);
        if (DuNom(f.Name) is { } nommee && Plausible(nommee, maintenant))
            return (nommee, SourceDate.Nom);
        return (f.LastWriteTime < f.CreationTime ? f.LastWriteTime : f.CreationTime, SourceDate.Fichier);
    }

    private static bool Plausible(DateTime date, DateTime maintenant) => date >= Debut && date <= maintenant.AddDays(1);

    private static async Task<DateTime?> DeLaPhotoAsync(string chemin)
    {
        const string Cle = "System.Photo.DateTaken";
        try
        {
            using var flux = new FileStream(chemin, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
            var decodeur = await BitmapDecoder.CreateAsync(flux.AsRandomAccessStream());
            return (await decodeur.BitmapProperties.GetPropertiesAsync([Cle])).TryGetValue(Cle, out var v) && v.Value is DateTimeOffset d ? d.LocalDateTime : null;
        }
        // Format sans notes, sans décodeur sur ce PC, ou abîmé : son nom parlera peut-être.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or COMException or ArgumentException or InvalidOperationException or NotSupportedException or OverflowException) { return null; }
    }

    private static async Task<DateTime?> DeLaVideoAsync(string chemin)
    {
        const string Cle = "System.Media.DateEncoded";
        try
        {
            var fichier = await StorageFile.GetFileFromPathAsync(chemin);
            return (await fichier.Properties.RetrievePropertiesAsync([Cle])).TryGetValue(Cle, out var v) && v is DateTimeOffset d ? d.LocalDateTime : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or COMException or ArgumentException or InvalidOperationException or NotSupportedException) { return null; }
    }

    /// <summary>« IMG_20240714_210500.jpg », « IMG-20240714-WA0003.jpg », « 2024-07-14 21.05.00.png » : téléphones et messageries écrivent la date dans le nom.</summary>
    internal static DateTime? DuNom(string nom)
    {
        foreach (Match m in DateDansLeNom().Matches(Path.GetFileNameWithoutExtension(nom)))
            if (DateTime.TryParseExact($"{m.Groups[1].Value}{m.Groups[3].Value}{m.Groups[4].Value}", "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                return date;
        return null;
    }

    [GeneratedRegex(@"(?<!\d)((?:19|20)\d\d)([-_.]?)(\d\d)\2(\d\d)(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex DateDansLeNom();

    // --- Ranger, et revenir ---

    public static BilanRangement Ranger(string dossier, IReadOnlyList<PhotoAPlacer> choisies, DateTime maintenant, CancellationToken jeton)
    {
        Exiger(dossier);
        return Moteur.Ranger(dossier, choisies.Select(p => (p.Chemin, p.Sous)).ToList(), maintenant, jeton);
    }

    public static RangementFait? Dernier(string dossier) => Moteur.Dernier(dossier);

    public static BilanRangement Defaire(RangementFait rangement)
    {
        Exiger(rangement.Dossier);
        // Le carnet est dans le profil, où n'importe quel programme écrit : seul un dossier de mois rend ce qu'il contient.
        return Moteur.Defaire(rangement with { Deplacements = rangement.Deplacements.Where(d => d.Nouveau is { } n && DossierDuMois().IsMatch(n)).ToList() });
    }

    private static void Exiger(string dossier)
    {
        if (Refus(dossier) is { } refus)
            throw new IOException(refus);
    }

    [GeneratedRegex(@"^(\d{4})\\\1-\d\d\\[^\\]+$", RegexOptions.CultureInvariant)]
    private static partial Regex DossierDuMois();
}
