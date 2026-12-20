using System.Numerics;
using System.Runtime.InteropServices;
using Hygie.Coeur.Nettoyage;
using Windows.Graphics.Imaging;

namespace Hygie.Coeur.Espace;

/// <summary>Empreinte visuelle de 256 bits ; deux images qui se ressemblent diffèrent de peu de bits.</summary>
public readonly record struct EmpreinteVisuelle(ulong A, ulong B, ulong C, ulong D)
{
    public int Distance(EmpreinteVisuelle autre) =>
        BitOperations.PopCount(A ^ autre.A) + BitOperations.PopCount(B ^ autre.B)
        + BitOperations.PopCount(C ^ autre.C) + BitOperations.PopCount(D ^ autre.D);
}

public sealed record Photo(string Chemin, long Taille, int Largeur, int Hauteur, EmpreinteVisuelle Empreinte, DateTimeOffset? PriseLe)
{
    public long Pixels => (long)Largeur * Hauteur;
}

/// <summary>La première est la meilleure : plus de pixels, puis fichier le moins compressé.</summary>
public sealed record GroupePhotos(IReadOnlyList<Photo> Photos)
{
    public long Recuperable => Photos.Skip(1).Sum(p => p.Taille);
}

/// <summary>
/// Une même photo en plusieurs exemplaires : redimensionnée, recompressée, passée par une messagerie.
/// Méthode : dHash, l'image réduite à 17 × 17 points de gris, un bit par comparaison de deux voisins.
/// Deux photos d'une rafale se ressemblent aussi : celles qui portent des heures de prise de vue
/// différentes ne sont jamais rapprochées.
/// </summary>
public static class PhotosProches
{
    private const int Cote = 17;

    /// <summary>Écart admis entre deux définitions différentes, en bits sur 256.</summary>
    public const int EcartMaximal = 8;

    /// <summary>
    /// À définition égale, une simple recompression change très peu l'empreinte. Mesuré sur 6 300 photos :
    /// au-delà, ce sont surtout les vues d'une rafale passées par une messagerie, donc sans heure.
    /// </summary>
    public const int EcartMemeDefinition = 3;

    /// <summary>Sous ce contraste, une image presque unie ressemble à n'importe quelle autre.</summary>
    private const int ContrasteMinimal = 16;

    /// <summary>
    /// Différence de gris à partir de laquelle un voisin compte comme plus clair : sans elle, le bruit de
    /// la compression inverse des bits au hasard dans un ciel ou un mur uni.
    /// </summary>
    private const int Marge = 3;

    private const int CoteMinimal = 200;
    private const long TailleMinimale = 20 * 1024;

    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
        { ".jpg", ".jpeg", ".png", ".webp", ".heic", ".heif", ".bmp", ".tif", ".tiff" };

    public static async Task<IReadOnlyList<GroupePhotos>> ChercherAsync(string racine, IProgress<int>? progression, CancellationToken jeton)
    {
        var photos = new List<Photo>();
        int compte = 0;
        var perimetre = PerimetrePersonnel.DuPc(racine);
        if (perimetre.EcarteRacine(racine))
            return [];
        var fichiers = ExplorateurFichiers.Fichiers(new DirectoryInfo(racine), "*", true, jeton, perimetre.Ecarte)
            .Where(f => Extensions.Contains(f.Extension) && f.Length >= TailleMinimale);
        await Parallel.ForEachAsync(fichiers, new ParallelOptions { CancellationToken = jeton, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) },
            async (f, _) =>
            {
                if (await LireAsync(f.FullName, f.Length) is { } photo)
                    lock (photos)
                        photos.Add(photo);
                int n = Interlocked.Increment(ref compte);
                if (n % 100 == 0)
                    progression?.Report(n);
            });
        return await Task.Run(() => Regrouper(photos, jeton), jeton);
    }

    /// <summary>
    /// Chaque groupe se forme autour de sa meilleure photo, jamais de proche en proche : sinon A
    /// ressemblant à B et B à C rassemblerait A et C qui n'ont rien à voir.
    /// </summary>
    internal static IReadOnlyList<GroupePhotos> Regrouper(IEnumerable<Photo> photos, CancellationToken jeton = default)
    {
        var liste = photos.OrderByDescending(p => p.Pixels).ThenByDescending(p => p.Taille).ThenBy(p => p.Chemin.Length)
            .ThenBy(p => p.Chemin, StringComparer.OrdinalIgnoreCase).ToArray();
        var prises = new bool[liste.Length];
        var groupes = new List<GroupePhotos>();
        for (int i = 0; i < liste.Length; i++)
        {
            jeton.ThrowIfCancellationRequested();
            if (prises[i])
                continue;
            List<Photo>? groupe = null;
            for (int j = i + 1; j < liste.Length; j++)
                if (!prises[j] && Proches(liste[i], liste[j]))
                {
                    (groupe ??= [liste[i]]).Add(liste[j]);
                    prises[j] = true;
                }
            if (groupe is not null)
                groupes.Add(new GroupePhotos(groupe));
        }
        return groupes.OrderByDescending(g => g.Recuperable).ToList();
    }

    internal static bool Proches(Photo a, Photo b)
    {
        bool memeDefinition = a.Largeur == b.Largeur && a.Hauteur == b.Hauteur;
        if (a.Empreinte.Distance(b.Empreinte) > (memeDefinition ? EcartMemeDefinition : EcartMaximal))
            return false;
        if (a.PriseLe is { } da && b.PriseLe is { } db && da != db)
            return false;
        double ra = (double)a.Largeur / a.Hauteur, rb = (double)b.Largeur / b.Hauteur;
        return Math.Abs(ra - rb) <= 0.02 * ra;
    }

    /// <summary>Nul si l'image est illisible, trop petite ou presque unie.</summary>
    internal static async Task<Photo?> LireAsync(string chemin, long taille)
    {
        try
        {
            using var flux = new FileStream(chemin, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
            var decodeur = await BitmapDecoder.CreateAsync(flux.AsRandomAccessStream());
            if (decodeur.OrientedPixelWidth < CoteMinimal || decodeur.OrientedPixelHeight < CoteMinimal)
                return null;
            // Carré : une photo tournée par son étiquette EXIF garde ainsi la même taille réduite.
            var reduction = new BitmapTransform { ScaledWidth = Cote, ScaledHeight = Cote, InterpolationMode = BitmapInterpolationMode.Fant };
            var pixels = await decodeur.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, reduction,
                ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
            return Empreinte(pixels.DetachPixelData()) is { } empreinte
                ? new Photo(chemin, taille, (int)decodeur.OrientedPixelWidth, (int)decodeur.OrientedPixelHeight, empreinte, await PriseLeAsync(decodeur))
                : null;
        }
        // Image abîmée, format sans décodeur installé (HEIC), fichier ouvert ailleurs : elle est laissée de côté.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or COMException or ArgumentException or InvalidOperationException or OverflowException)
        {
            return null;
        }
    }

    private static EmpreinteVisuelle? Empreinte(byte[] bgra)
    {
        var gris = new int[Cote * Cote];
        for (int i = 0; i < gris.Length; i++)
            gris[i] = (bgra[i * 4] * 114 + bgra[i * 4 + 1] * 587 + bgra[i * 4 + 2] * 299) / 1000;
        if (gris.Max() - gris.Min() < ContrasteMinimal)
            return null;
        Span<ulong> mots = stackalloc ulong[4];
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
                if (gris[y * Cote + x] + Marge <= gris[y * Cote + x + 1])
                    mots[(y * 16 + x) / 64] |= 1UL << ((y * 16 + x) % 64);
        return new EmpreinteVisuelle(mots[0], mots[1], mots[2], mots[3]);
    }

    private static async Task<DateTimeOffset?> PriseLeAsync(BitmapDecoder decodeur)
    {
        const string Cle = "System.Photo.DateTaken";
        try
        {
            var proprietes = await decodeur.BitmapProperties.GetPropertiesAsync([Cle]);
            return proprietes.TryGetValue(Cle, out var v) && v.Value is DateTimeOffset d ? d : null;
        }
        catch (Exception e) when (e is COMException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return null;    // Format sans métadonnées (PNG, BMP) ou abîmées.
        }
    }
}
