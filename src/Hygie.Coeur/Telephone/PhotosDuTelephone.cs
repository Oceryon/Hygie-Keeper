using System.Globalization;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Telephone;

/// <summary>Un téléphone, un appareil photo ou une carte mémoire branchés.</summary>
/// <param name="Chemin">Adresse pour l'Explorateur de Windows, valable tant qu'il reste branché.</param>
public sealed record Appareil(string Nom, string Chemin)
{
    public override string ToString() => Nom;
}

/// <summary>Une photo ou une vidéo encore sur l'appareil.</summary>
public sealed class PhotoAPrendre
{
    internal PhotoAPrendre(IElement element, DateTime date) => (Element, Nom, Taille, Date) = (element, element.Nom, element.Taille, date);

    /// <summary>Pour la démonstration : elle ne se copie pas.</summary>
    public static PhotoAPrendre Exemple(string nom, long taille, DateTime date) => new(new Rien(nom, taille, date), date);

    private sealed record Rien(string Nom, long Taille, DateTime? Date) : IElement
    {
        public bool EstDossier => false;
        public IEnumerable<IElement> Enfants() => [];
        public long Lire(Action<byte[], int> recevoir, CancellationToken jeton) => 0;
    }

    internal IElement Element { get; }
    public string Nom { get; }
    public long Taille { get; }
    public DateTime Date { get; }

    /// <summary>« 2026-12 ».</summary>
    public string Mois => Date.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    internal string Cle => PhotosDuTelephone.Cle(Nom, Taille, Date);
}

/// <param name="Nouvelles">Celles qui ne sont ni sur le PC, ni déjà passées par Hygie.</param>
/// <param name="Accessible">Faux si l'appareil n'a rien voulu montrer : verrouillé, ou en simple charge.</param>
public sealed record RelevePhotos(IReadOnlyList<PhotoAPrendre> Nouvelles, int DejaPrises, bool Accessible);

public sealed record AvancePhotos(int Faites, int Total, long Octets, long OctetsTotal);

/// <param name="Incompletes">Arrivées avec une autre taille que celle annoncée : écartées, elles seront reproposées.</param>
public sealed record BilanPhotos(int Copiees, int Refusees, int Incompletes, long Octets, string Dossier, string Arret = "");

/// <summary>
/// Les photos nouvelles d'un téléphone, copiées dans Images et rangées par mois. Un seul sens : rien n'est effacé ni modifié
/// sur l'appareil, qui n'est ouvert qu'en lecture.
/// </summary>
public sealed class PhotosDuTelephone : IDisposable
{
    public const string Page = "Sauvegarde › Téléphone";
    internal const string DossierPhotos = "DCIM";

    private const int Profondeur = 5;
    private const long Marge = 2L << 30;

    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".heic", ".heif", ".png", ".gif", ".webp", ".avif", ".dng", ".raw", ".cr2", ".cr3", ".nef", ".arw", ".orf", ".rw2", ".tif", ".tiff",
        ".mp4", ".mov", ".m4v", ".3gp", ".avi", ".mts", ".webm", ".mkv",
    };

    private readonly FilExplorateur _fil = new();

    /// <summary>Ce qui est déjà passé par Hygie : une photo jetée sur le PC ne revient pas au branchement suivant.</summary>
    public static string Fichier { get; set; } = Path.Combine(Produit.Donnees, "telephone.txt");

    /// <summary>Où vont les photos, d'origine : sous Images, que la sauvegarde copie déjà.</summary>
    public static string DossierDOrigine => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Téléphone");

    public Task<IReadOnlyList<Appareil>> ListerAsync() => _fil.Faire<IReadOnlyList<Appareil>>(() =>
        [.. ElementShell.DeCePc().Where(e => e.EstDossier && !e.SurUnDisque && EstUnAppareil(e.Chemin)).Select(e => new Appareil(e.Nom, e.Chemin)), .. Cartes()]);

    /// <summary>Branché en USB. « Ce PC » montre aussi des téléviseurs et des lecteurs du réseau.</summary>
    internal static bool EstUnAppareil(string chemin) => chemin.Contains(@"\\?\usb#", StringComparison.OrdinalIgnoreCase);

    /// <summary>Une carte d'appareil photo est un disque ordinaire, avec le même dossier dedans.</summary>
    private static IEnumerable<Appareil> Cartes() => DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Removable && d.IsReady && Directory.Exists(Path.Combine(d.Name, DossierPhotos)))
        .Select(d => new Appareil($"{d.Name[..2]} {d.VolumeLabel}".TrimEnd(), d.Name));

    /// <param name="cible">Dossier où elles iraient.</param>
    /// <param name="images">Dossiers du PC où chercher si elles n'y sont pas déjà.</param>
    public Task<RelevePhotos> ChercherAsync(Appareil appareil, string cible, IReadOnlyList<string> images, IProgress<int>? avance, CancellationToken jeton) => _fil.Faire(() =>
    {
        var racine = ElementShell.Ouvrir(appareil.Chemin);
        return Trier(Trouver(racine, jeton), DejaLa([cible, .. images], jeton), DejaPassees(), avance);
    });

    internal static RelevePhotos Trier(IEnumerable<IElement>? trouvees, IReadOnlySet<(string, long)> presentes, IReadOnlySet<string> passees, IProgress<int>? avance)
    {
        if (trouvees is null)
            return new([], 0, false);
        var nouvelles = new List<PhotoAPrendre>();
        int deja = 0, vues = 0;
        foreach (var e in trouvees)
        {
            if (++vues % 50 == 0)
                avance?.Report(vues);
            var photo = new PhotoAPrendre(e, e.Date ?? DateTime.Today);
            if (presentes.Contains((photo.Nom.ToUpperInvariant(), photo.Taille)) || passees.Contains(photo.Cle))
                deja++;
            else
                nouvelles.Add(photo);
        }
        return new(nouvelles.OrderBy(p => p.Date).ToList(), deja, true);
    }

    /// <summary>
    /// Nul si l'appareil ne montre rien. Les photos sont dans DCIM, dans chaque mémoire de l'appareil ; un iPhone récent
    /// montre directement un dossier par mois (« 202612_a »).
    /// </summary>
    internal static IEnumerable<IElement>? Trouver(IElement racine, CancellationToken jeton)
    {
        var premiers = racine.Enfants().Where(e => e.EstDossier).ToList();
        if (premiers.Count == 0)
            return null;
        // Une carte d'appareil photo a DCIM à sa racine, un téléphone une mémoire au-dessus.
        var memoires = premiers.Any(EstDcim) ? [racine] : premiers;
        return memoires.SelectMany(m =>
        {
            var dossiers = m.Enfants().Where(e => e.EstDossier).ToList();
            return dossiers.Any(EstDcim) ? dossiers.Where(EstDcim) : dossiers.Where(EstUnMois);
        }).SelectMany(d => Descendre(d, Profondeur, jeton)).ToList();
    }

    private static bool EstDcim(IElement e) => e.Nom.Equals(DossierPhotos, StringComparison.OrdinalIgnoreCase);

    private static bool EstUnMois(IElement e) => e.Nom.Length >= 6 && e.Nom[..6].All(char.IsAsciiDigit) && e.Nom[..2] is "19" or "20";

    private static IEnumerable<IElement> Descendre(IElement dossier, int reste, CancellationToken jeton)
    {
        foreach (var e in dossier.Enfants())
        {
            jeton.ThrowIfCancellationRequested();
            // « .thumbnails » et « .trashed-… » : les vignettes et la corbeille du téléphone.
            if (e.Nom.StartsWith('.'))
                continue;
            if (!e.EstDossier && Extensions.Contains(Path.GetExtension(e.Nom)))
                yield return e;
            else if (e.EstDossier && reste > 0)
                foreach (var dedans in Descendre(e, reste - 1, jeton))
                    yield return dedans;
        }
    }

    /// <summary>Nom et taille de ce qui est déjà sur le PC : une photo prise autrement, ou rangée ailleurs dans Images, ne revient pas en double.</summary>
    private static HashSet<(string, long)> DejaLa(IEnumerable<string> dossiers, CancellationToken jeton) =>
        dossiers.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists)
            .SelectMany(d => ExplorateurFichiers.Fichiers(new DirectoryInfo(d), "*", true, jeton))
            .Where(f => Extensions.Contains(f.Extension)).Select(f => (f.Name.ToUpperInvariant(), f.Length)).ToHashSet();

    internal static string Cle(string nom, long taille, DateTime date) => $"{nom.ToUpperInvariant()}|{taille}|{date.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}";

    private static HashSet<string> DejaPassees()
    {
        try { return File.Exists(Fichier) ? [.. File.ReadAllLines(Fichier)] : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    public Task<BilanPhotos> CopierAsync(IReadOnlyList<PhotoAPrendre> photos, string cible, IProgress<AvancePhotos>? avance, CancellationToken jeton) =>
        _fil.Faire(() => Copier(photos, cible, avance, jeton));

    internal static BilanPhotos Copier(IReadOnlyList<PhotoAPrendre> photos, string cible, IProgress<AvancePhotos>? avance, CancellationToken jeton)
    {
        long total = photos.Sum(p => p.Taille), octets = 0;
        if (Libre(cible) is { } libre && total + Marge > libre)
            return new(0, photos.Count, 0, 0, cible, $"Il faudrait {FormatTaille.Texte(total)}, et le disque n'a que {FormatTaille.Texte(libre)} de libres.");
        int copiees = 0, refusees = 0, incompletes = 0, faites = 0, deSuite = 0;
        var passees = new List<string>();
        using var tenus = new DossiersTenus();
        try
        {
            foreach (var p in photos)
            {
                jeton.ThrowIfCancellationRequested();
                try
                {
                    var dossier = Path.Combine(cible, p.Mois);
                    tenus.Tenir(dossier);
                    long avantElle = octets;
                    long recus = Prendre(p, dossier, n => avance?.Report(new(faites, photos.Count, avantElle + n, total)), jeton);
                    deSuite = 0;
                    if (recus < 0)
                        incompletes++;
                    else
                    {
                        copiees++;
                        octets += recus;
                        passees.Add(p.Cle);
                    }
                }
                catch (Exception e) when (e is not OperationCanceledException && ErreurWindows.Est(e))
                {
                    Suivi.NoterErreur("téléphone", e);
                    refusees++;
                    // Débranché ou reverrouillé : la suite échouerait photo par photo.
                    if (++deSuite >= 5)
                        return new(copiees, photos.Count - copiees - incompletes, incompletes, octets, cible, "L'appareil ne répond plus. Rebranche-le, déverrouille-le, puis recommence : Hygie reprendra où elle en était.");
                }
                faites++;
                avance?.Report(new(faites, photos.Count, octets, total));
            }
            return new(copiees, refusees, incompletes, octets, cible);
        }
        catch (OperationCanceledException) { return new(copiees, photos.Count - copiees - incompletes, incompletes, octets, cible, "Arrêté à ta demande."); }
        finally
        {
            if (passees.Count > 0)
                DossierDonnees.Ajouter(Fichier, string.Concat(passees.Select(c => c + Environment.NewLine)));
        }
    }

    /// <summary>Le disque où ce dossier serait, même s'il n'existe pas encore.</summary>
    private static long? Libre(string dossier)
    {
        var d = dossier;
        while (!Directory.Exists(d) && Path.GetDirectoryName(d) is { } parent)
            d = parent;
        return Sauvegarde.Volumes.Libre(d);
    }

    /// <summary>Sous un nom provisoire, puis le vrai : une copie coupée au milieu ne passe jamais pour une photo. Rend -1 si elle est arrivée tronquée.</summary>
    private static long Prendre(PhotoAPrendre p, string dossier, Action<long> avance, CancellationToken jeton)
    {
        var provisoire = Path.Combine(dossier, $"{Guid.NewGuid():N}{DossierTenu.Partiel}");
        try
        {
            long recus = 0;
            using (var sortie = new FileStream(provisoire, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16))
                p.Element.Lire((octets, n) =>
                {
                    sortie.Write(octets, 0, n);
                    avance(recus += n);
                }, jeton);
            if (recus != p.Taille || recus == 0)
                return -1;
            File.SetLastWriteTime(provisoire, p.Date);
            File.Move(provisoire, Libre(dossier, NomSur(p.Nom)));
            return recus;
        }
        finally { ExplorateurFichiers.SupprimerFichier(provisoire); }
    }

    private static string Libre(string dossier, string nom)
    {
        var cible = Path.Combine(dossier, nom);
        for (int i = 2; File.Exists(cible) || Directory.Exists(cible); i++)
            cible = Path.Combine(dossier, $"{Path.GetFileNameWithoutExtension(nom)} ({i}){Path.GetExtension(nom)}");
        return cible;
    }

    /// <summary>Le nom vient de l'appareil : il ne choisit ni le dossier, ni un nom que Windows réserve.</summary>
    internal static string NomSur(string nom)
    {
        var propre = string.Concat(nom.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim().TrimEnd('.');
        if (propre.Length > 150)
            propre = propre[..100] + Path.GetExtension(propre);
        var tronc = propre.Split('.')[0].TrimEnd().ToUpperInvariant();
        return propre.Length == 0 || tronc is "" or "CON" or "PRN" or "AUX" or "NUL" || tronc.Length == 4 && (tronc.StartsWith("COM", StringComparison.Ordinal) || tronc.StartsWith("LPT", StringComparison.Ordinal))
            ? "photo_" + propre : propre;
    }

    public void Dispose() => _fil.Dispose();
}
