using System.Buffers.Binary;
using System.IO.Compression;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Sauvegarde;

public enum Degat
{
    /// <summary>Aucun octet.</summary>
    Vide,
    /// <summary>Que des zéros, au bon poids : la marque d'une coupure de courant ou d'un disque qui lâche.</summary>
    Zeros,
    /// <summary>La fin manque.</summary>
    Coupe,
    /// <summary>Le contenu ne répond plus à sa propre vérification.</summary>
    Altere,
    /// <summary>Rien de ce que son nom annonce.</summary>
    Meconnaissable,
    /// <summary>Le disque n'arrive plus à le lire.</summary>
    Illisible,
}

public sealed record FichierAbime(string Chemin, long Taille, DateTime Date, Degat Degat);

/// <param name="Regardes">Photos, vidéos et documents ouverts.</param>
/// <param name="EnLigne">Laissés : les lire les téléchargerait.</param>
public sealed record BilanAbimes(IReadOnlyList<FichierAbime> Abimes, int Regardes, int EnLigne)
{
    /// <summary>Un disque qui fatigue abîme quelques fichiers ; un chiffrement malveillant les rend tous méconnaissables.</summary>
    public bool RessembleAUnChiffrement => Abimes.Count(a => a.Degat == Degat.Meconnaissable) is >= 20 and var n && n > Regardes / 5;
}

/// <summary>
/// Les photos, vidéos et documents qui ne s'ouvriront plus. Ouvrir chacun prendrait des jours : on lit seulement sa
/// structure, où presque tous les formats notent leur longueur ou une somme de contrôle. Un fichier jugé bon peut donc avoir
/// un défaut discret, et la page le dit. Rien n'est modifié.
/// </summary>
public static class FichiersAbimes
{
    public const string Page = "Ça ne marche pas › Fichiers abîmés";

    private const double ContenuMaximal = 2L << 30;

    private static readonly Dictionary<string, Func<Stream, Degat?>> Formats = Construire();

    private static Dictionary<string, Func<Stream, Degat?>> Construire()
    {
        var formats = new Dictionary<string, Func<Stream, Degat?>>(StringComparer.OrdinalIgnoreCase);
        void Pour(Func<Stream, Degat?> lire, params string[] extensions) { foreach (var e in extensions) formats[e] = lire; }
        Pour(Jpeg, ".jpg", ".jpeg");
        Pour(Png, ".png");
        Pour(Zip, ".docx", ".xlsx", ".pptx", ".odt", ".ods", ".odp", ".epub", ".zip");
        Pour(Pdf, ".pdf");
        Pour(Boites, ".mp4", ".mov", ".m4v", ".m4a", ".heic");
        Pour(f => Debut(f, 8) is var d && d.AsSpan().SequenceEqual((ReadOnlySpan<byte>)[0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1]) ? null : Connu(d) ? null : Degat.Meconnaissable, ".doc", ".xls", ".ppt");
        return formats;
    }

    public static BilanAbimes Chercher(IReadOnlyList<string> dossiers, IProgress<(int Vus, int Total)>? avance, CancellationToken jeton)
    {
        int enLigne = 0;
        var fichiers = new List<FileInfo>();
        foreach (var f in dossiers.Where(Directory.Exists).SelectMany(d => ExplorateurFichiers.Fichiers(new DirectoryInfo(d), "*", recursif: true, jeton, FichierPerdu.Ecarte)))
            if (!Formats.ContainsKey(f.Extension) || f.Name.StartsWith("~$", StringComparison.Ordinal) || f.Name.StartsWith("._", StringComparison.Ordinal))
                continue;
            else if (CopieSauvegarde.EstEnLigne(f))
                enLigne++;
            else
                fichiers.Add(f);
        var abimes = new System.Collections.Concurrent.ConcurrentBag<FichierAbime>();
        int vus = 0;
        // Deux à la fois : davantage ferait courir la tête d'un disque dur sans rien gagner.
        Parallel.ForEach(fichiers, new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = jeton }, f =>
        {
            if (Examiner(f) is { } degat)
                abimes.Add(new(f.FullName, f.Length, f.LastWriteTime, degat));
            avance?.Report((Interlocked.Increment(ref vus), fichiers.Count));
        });
        Suivi.Noter("fichiers abîmés", $"{fichiers.Count} regardés, {abimes.Count} abîmés");
        return new(abimes.OrderBy(a => a.Chemin, StringComparer.CurrentCultureIgnoreCase).ToList(), fichiers.Count, enLigne);
    }

    /// <summary>Nul si le fichier paraît sain, si son format ne se vérifie pas ici, ou si un programme le tient.</summary>
    public static Degat? Examiner(FileInfo fichier)
    {
        if (!Formats.TryGetValue(fichier.Extension, out var lire))
            return null;
        try
        {
            using var flux = new FileStream(fichier.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
            if (flux.Length == 0)
                return Degat.Vide;
            var debut = Debut(flux, 4096);
            if (debut.AsSpan().IndexOfAnyExcept((byte)0) < 0)
                return Degat.Zeros;
            flux.Position = 0;
            return lire(flux);
        }
        // 23 : erreur de données ; 1117 : erreur d'entrée-sortie. Le reste (ouvert ailleurs, refusé) ne dit rien du contenu.
        catch (IOException e) when ((e.HResult & 0xFFFF) is 23 or 1117) { return Degat.Illisible; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static byte[] Debut(Stream flux, int nombre)
    {
        var debut = new byte[nombre];
        flux.Position = 0;
        return debut[..flux.ReadAtLeast(debut, nombre, throwOnEndOfStream: false)];
    }

    /// <summary>Un autre format connu, sous un mauvais nom : il s'ouvre, il n'est pas abîmé.</summary>
    private static bool Connu(ReadOnlySpan<byte> d) => d.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8]) || d.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]) || d.StartsWith("PK"u8) || d.StartsWith("%PDF"u8) || d.StartsWith("GIF8"u8)
        || d.StartsWith("RIFF"u8) || d.StartsWith("BM"u8) || d.StartsWith("II*\0"u8) || d.StartsWith("MM\0*"u8) || d.StartsWith("{\\rt"u8) || d.StartsWith("Rar!"u8) || d.StartsWith("7z"u8) || d.Length >= 8 && d[4..8].SequenceEqual("ftyp"u8)
        || d.StartsWith((ReadOnlySpan<byte>)[0xD0, 0xCF, 0x11, 0xE0]) || d.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) || d.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]) || Texte(d);

    /// <summary>Du texte ou une page web enregistrés sous l'extension d'un tableur : courant, et ça s'ouvre.</summary>
    private static bool Texte(ReadOnlySpan<byte> d)
    {
        foreach (var o in d)
            if (o is < 9 or (> 13 and < 32) or >= 127)
                return false;
        return d.Length > 0;
    }

    private static Degat? Autre(Stream f) => Connu(Debut(f, 16)) ? null : Degat.Meconnaissable;

    // --- Photos ---

    /// <summary>Des morceaux annoncés par leur longueur, puis l'image, jusqu'à sa marque de fin. Les téléphones ajoutent souvent une vidéo après : elle ne compte pas.</summary>
    internal static Degat? Jpeg(Stream f)
    {
        if (!(Debut(f, 2) is [0xFF, 0xD8]))
            return Autre(f);
        f.Position = 2;
        bool image = false;
        Span<byte> longueur = stackalloc byte[2];
        while (true)
        {
            int o = f.ReadByte();
            if (image)
            {
                // Dans l'image, 0xFF est suivi de zéro ou d'un repère ; toute autre marque en sort.
                while (o >= 0 && o != 0xFF)
                    o = f.ReadByte();
                int suite = o < 0 ? -1 : f.ReadByte();
                while (suite == 0xFF)
                    suite = f.ReadByte();
                if (suite < 0)
                    return Degat.Coupe;
                if (suite is 0 or (>= 0xD0 and <= 0xD7))
                    continue;
                if (suite == 0xD9)
                    return null;
                if (!Sauter(f, longueur))
                    return Degat.Coupe;
                continue;
            }
            if (o < 0)
                return Degat.Coupe;
            if (o != 0xFF)
                return Degat.Altere;
            int marque = f.ReadByte();
            while (marque == 0xFF)
                marque = f.ReadByte();
            if (marque == 0xD9)
                return null;
            if (marque < 0 || !Sauter(f, longueur))
                return Degat.Coupe;
            image = marque == 0xDA;
        }
    }

    private static bool Sauter(Stream f, Span<byte> longueur)
    {
        if (f.ReadAtLeast(longueur, 2, throwOnEndOfStream: false) < 2)
            return false;
        int n = BinaryPrimitives.ReadUInt16BigEndian(longueur);
        if (n < 2 || f.Position + n - 2 > f.Length)
            return false;
        f.Position += n - 2;
        return true;
    }

    /// <summary>Chaque morceau porte sa longueur et sa somme de contrôle.</summary>
    internal static Degat? Png(Stream f)
    {
        if (!Debut(f, 8).AsSpan().SequenceEqual((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
            return Autre(f);
        f.Position = 8;
        var entete = new byte[8];
        var tampon = new byte[1 << 16];
        while (true)
        {
            if (f.ReadAtLeast(entete, 8, throwOnEndOfStream: false) < 8)
                return Degat.Coupe;
            long reste = BinaryPrimitives.ReadUInt32BigEndian(entete);
            if (f.Position + reste + 4 > f.Length)
                return Degat.Coupe;
            uint somme = Crc(uint.MaxValue, entete.AsSpan(4));
            for (; reste > 0;)
            {
                int n = f.Read(tampon, 0, (int)Math.Min(tampon.Length, reste));
                if (n == 0)
                    return Degat.Coupe;
                somme = Crc(somme, tampon.AsSpan(0, n));
                reste -= n;
            }
            var attendue = new byte[4];
            if (f.ReadAtLeast(attendue, 4, throwOnEndOfStream: false) < 4)
                return Degat.Coupe;
            if (BinaryPrimitives.ReadUInt32BigEndian(attendue) != ~somme)
                return Degat.Altere;
            if (entete.AsSpan(4).SequenceEqual("IEND"u8))
                return null;
        }
    }

    // --- Documents ---

    /// <summary>Un document Office est une archive : sa table est à la fin, et chaque morceau a sa somme de contrôle.</summary>
    internal static Degat? Zip(Stream f)
    {
        // Un document protégé par un mot de passe est rangé autrement, et s'ouvre très bien.
        if (!Debut(f, 2).AsSpan().SequenceEqual("PK"u8))
            return Autre(f);
        f.Position = 0;
        try
        {
            using var archive = new ZipArchive(f, ZipArchiveMode.Read, leaveOpen: true);
            // Une archive énorme, ou qui dit l'être, prendrait des heures : sa table lisible suffit.
            if (archive.Entries.Sum(e => (double)e.Length) > ContenuMaximal)
                return null;
            var tampon = new byte[1 << 16];
            foreach (var e in archive.Entries)
            {
                // Chiffrée, son contenu ne se vérifie pas sans le mot de passe.
                if (e.IsEncrypted || e.Length == 0)
                    continue;
                using var contenu = e.Open();
                uint somme = uint.MaxValue;
                long lus = 0;
                while (contenu.Read(tampon) is > 0 and var n)
                {
                    somme = Crc(somme, tampon.AsSpan(0, n));
                    // Une archive piégée annonce peu et rend sans fin.
                    if ((lus += n) > e.Length)
                        return Degat.Altere;
                }
                if (lus != e.Length || ~somme != e.Crc32)
                    return Degat.Altere;
            }
            return null;
        }
        catch (InvalidDataException) { return FinDeZip(f) ? Degat.Altere : Degat.Coupe; }
        // Une méthode de compression que .NET ne connaît pas : le fichier n'y est pour rien.
        catch (NotSupportedException) { return null; }
    }

    private static bool FinDeZip(Stream f) => Fin(f, 66000).AsSpan().LastIndexOf("PK\x05\x06"u8) >= 0;

    /// <summary>Un PDF finit par l'adresse de sa table ; coupé, il la perd.</summary>
    internal static Degat? Pdf(Stream f)
    {
        if (Debut(f, 1024).AsSpan().IndexOf("%PDF-"u8) < 0)
            return Autre(f);
        return Fin(f, 4096).AsSpan().IndexOf("%%EOF"u8) >= 0 ? null : Degat.Coupe;
    }

    private static byte[] Fin(Stream f, int nombre)
    {
        var fin = new byte[Math.Min(nombre, f.Length)];
        f.Position = f.Length - fin.Length;
        f.ReadExactly(fin);
        return fin;
    }

    // --- Vidéos ---

    /// <summary>Des boîtes qui annoncent leur longueur. Il faut la table (« moov » ou « meta ») : sans elle, rien ne se lit.</summary>
    internal static Degat? Boites(Stream f)
    {
        if (Debut(f, 12) is not { Length: 12 } debut || !(debut.AsSpan(4, 4).SequenceEqual("ftyp"u8) || debut.AsSpan(4, 4).SequenceEqual("moov"u8) || debut.AsSpan(4, 4).SequenceEqual("mdat"u8) || debut.AsSpan(4, 4).SequenceEqual("wide"u8) || debut.AsSpan(4, 4).SequenceEqual("free"u8) || debut.AsSpan(4, 4).SequenceEqual("skip"u8)))
            return Autre(f);
        var entete = new byte[16];
        bool table = false;
        long position = 0;
        while (position + 8 <= f.Length)
        {
            f.Position = position;
            int lus = f.ReadAtLeast(entete, 16, throwOnEndOfStream: false);
            long longueur = BinaryPrimitives.ReadUInt32BigEndian(entete);
            if (longueur == 1)
                longueur = lus < 16 ? -1 : BinaryPrimitives.ReadInt64BigEndian(entete.AsSpan(8));
            else if (longueur == 0)
                longueur = f.Length - position;
            table |= entete.AsSpan(4, 4).SequenceEqual("moov"u8) || entete.AsSpan(4, 4).SequenceEqual("meta"u8);
            // Des octets ajoutés après la vidéo par un appareil ne la rendent pas illisible.
            if (longueur < 8 || position > f.Length - longueur)
                return table ? null : Degat.Coupe;
            position += longueur;
        }
        return table ? null : Degat.Coupe;
    }

    // --- Somme de contrôle des PNG et des ZIP ---

    private static readonly uint[] Table = Enumerable.Range(0, 256).Select(i =>
    {
        uint c = (uint)i;
        for (int k = 0; k < 8; k++)
            c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    internal static uint Crc(uint somme, ReadOnlySpan<byte> octets)
    {
        foreach (var o in octets)
            somme = Table[(byte)(somme ^ o)] ^ (somme >> 8);
        return somme;
    }

    // --- La bonne copie ---

    /// <summary>Cherche dans toutes les sauvegardes branchées en ce moment.</summary>
    public static IReadOnlyDictionary<string, VersionSauvee> BonnesCopies(IReadOnlyList<FichierAbime> abimes, CancellationToken jeton)
    {
        var trouvees = new Dictionary<string, VersionSauvee>(StringComparer.OrdinalIgnoreCase);
        foreach (var reglage in Preferences.Lire().Sauvegardes.Where(s => s.EstChoisie))
            if (Volumes.Retrouver(reglage.Volume) is { } lecteur)
                foreach (var a in abimes.Where(a => !trouvees.ContainsKey(a.Chemin)))
                {
                    jeton.ThrowIfCancellationRequested();
                    if (BonneCopie(a, ReglageSauvegarde.Racine(lecteur), reglage.Dossiers) is { } bonne)
                        trouvees[a.Chemin] = bonne;
                }
        return trouvees;
    }

    /// <summary>La version la plus récente de ce fichier, dans la sauvegarde, qui passe le même examen ; nulle s'il n'y en a pas.</summary>
    public static VersionSauvee? BonneCopie(FichierAbime abime, string racine, IReadOnlyList<string> dossiers)
    {
        if (CopieSauvegarde.Noms(dossiers).FirstOrDefault(n => Chemins.EstDans(abime.Chemin, n.Source)) is not { Source: { } source, Nom: { } nom })
            return null;
        var relatif = Path.Combine(nom, Path.GetRelativePath(source, abime.Chemin));
        var versions = Path.Combine(racine, CopieSauvegarde.DossierVersions);
        var candidats = new List<(string Chemin, DateTime? Passage)> { (Path.Combine(racine, relatif), null) };
        if (Directory.Exists(versions))
            candidats.AddRange(new DirectoryInfo(versions).GetDirectories().Select(d => (d, Date: CopieSauvegarde.Passage(d.Name))).Where(d => d.Date is not null).OrderByDescending(d => d.Date).Select(d => (Path.Combine(d.d.FullName, relatif), d.Date)));
        foreach (var (chemin, passage) in candidats)
            if (new FileInfo(chemin) is { Exists: true, Length: > 0 } f && Examiner(f) is null)
                return new(chemin, f.LastWriteTime, f.Length, passage);
        return null;
    }
}
