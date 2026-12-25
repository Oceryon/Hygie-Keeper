using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Confidentialite;

public enum GenreCache { Lieu, Personne, Appareil, Date, Travail, Autre }

/// <param name="Quoi">« Auteur », « Lieu de la photo ».</param>
/// <param name="Valeur">Telle qu'écrite dans le fichier ; elle ne va ni dans le suivi ni ailleurs.</param>
/// <param name="Reste">Hygie sait la montrer, pas la retirer : dit comment faire.</param>
public sealed record InfoCachee(GenreCache Genre, string Quoi, string Valeur, string Reste = "")
{
    public bool SeRetire => Reste.Length == 0;
}

/// <param name="Nettoyable">Hygie sait faire une copie sans ces informations.</param>
public sealed record FichierAEnvoyer(string Chemin, IReadOnlyList<InfoCachee> Infos, bool Nettoyable, string Refus = "")
{
    public string Nom => Path.GetFileName(Chemin);
}

/// <summary>
/// Ce qu'un fichier dit de toi sans le montrer : l'endroit d'une photo, l'auteur d'un document. Hygie en fait une copie
/// sans ces informations ; l'original ne bouge pas. L'image et le texte ne sont ni recompressés ni réécrits.
/// </summary>
public static partial class AvantDEnvoyer
{
    public const string Page = "Vie privée › Avant d'envoyer";
    private const long TailleDocument = 300L << 20;
    private const int EntreeMaximale = 64 << 20;

    public static IReadOnlyList<string> Extensions { get; } = [".jpg", ".jpeg", ".png", ".heic", ".heif", ".mp4", ".mov", ".m4v", ".docx", ".xlsx", ".pptx", ".docm", ".xlsm", ".pptm", ".odt", ".ods", ".odp", ".pdf"];

    private enum Sorte { Jpeg, Png, Boites, Office, Ouvert, Pdf }

    private static Sorte? Deviner(string chemin) => Path.GetExtension(chemin).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => Sorte.Jpeg,
        ".png" => Sorte.Png,
        ".heic" or ".heif" or ".mp4" or ".mov" or ".m4v" => Sorte.Boites,
        ".docx" or ".xlsx" or ".pptx" or ".docm" or ".xlsm" or ".pptm" => Sorte.Office,
        ".odt" or ".ods" or ".odp" => Sorte.Ouvert,
        ".pdf" => Sorte.Pdf,
        _ => null,
    };

    /// <summary>Lit, sans rien changer.</summary>
    public static FichierAEnvoyer Examiner(string chemin)
    {
        if (Deviner(chemin) is not { } sorte)
            return new(chemin, [], false, "Hygie ne sait pas lire ce genre de fichier.");
        try
        {
            using var flux = Ouvrir(chemin);
            var infos = Lire(sorte, flux);
            return new(chemin, infos, infos.Any(i => i.SeRetire));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or XmlException or NotSupportedException) { return new(chemin, [], false, $"Il ne se laisse pas lire : {e.Message.Trim()}"); }
    }

    private static FileStream Ouvrir(string chemin) => new(chemin, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);

    private static IReadOnlyList<InfoCachee> Lire(Sorte sorte, Stream flux) => sorte switch
    {
        Sorte.Jpeg => DuJpeg(flux),
        Sorte.Png => DuPng(flux),
        Sorte.Boites => DesBoites(flux),
        Sorte.Office => DOffice(flux),
        Sorte.Ouvert => DOpenDocument(flux),
        _ => DuPdf(flux),
    };

    /// <summary>Écrit « nom (à envoyer) » à côté de l'original, puis la relit : il ne doit plus rien y avoir à retirer.</summary>
    /// <returns>Le chemin de la copie.</returns>
    /// <exception cref="IOException">Le fichier ne se lit pas, ou la copie dit encore quelque chose.</exception>
    public static string FaireLaCopie(string chemin)
    {
        if (Deviner(chemin) is not { } sorte || sorte == Sorte.Pdf)
            throw new IOException("Hygie ne sait pas retirer les informations de ce genre de fichier.");
        var dossier = Path.GetDirectoryName(Path.GetFullPath(chemin))!;
        var (nom, extension) = (Path.GetFileNameWithoutExtension(chemin), Path.GetExtension(chemin));
        using var tenu = DossierTenu.Creer(dossier);
        var provisoire = Path.Combine(dossier, $".{Guid.NewGuid():N}{DossierTenu.Partiel}");
        try
        {
            using (var source = Ouvrir(chemin))
            using (var cible = new FileStream(provisoire, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                switch (sorte)
                {
                    case Sorte.Jpeg: SansInfosJpeg(source, cible); break;
                    case Sorte.Png: SansInfosPng(source, cible); break;
                    case Sorte.Boites: SansInfosBoites(source, cible); break;
                    default: SansInfosArchive(source, cible, sorte == Sorte.Ouvert); break;
                }
                cible.Flush();
                cible.Position = 0;
                if (Lire(sorte, cible).FirstOrDefault(i => i.SeRetire) is { } reste)
                    throw new IOException($"La copie disait encore « {reste.Quoi} » : Hygie ne l'a pas gardée.");
            }
            var copie = Enumerable.Range(1, 99).Select(i => Path.Combine(dossier, $"{nom} ({Langue.T("à envoyer")}{(i == 1 ? "" : $" {i}")}){extension}")).FirstOrDefault(c => !Path.Exists(c)) ?? throw new IOException($"Aucun nom libre à côté de {nom}{extension}.");
            File.Move(provisoire, copie, overwrite: false);
            return copie;
        }
        catch (Exception e) when (e is InvalidDataException or XmlException or NotSupportedException) { throw new IOException($"Ce fichier est abîmé ou protégé : {e.Message.Trim()}", e); }
        finally
        {
            if (File.Exists(provisoire))
                ExplorateurFichiers.SupprimerFichier(provisoire);
        }
    }

    // --- JPEG ---

    /// <summary>Les morceaux qui précèdent l'image, puis l'adresse où elle commence.</summary>
    private static (List<(byte Marque, byte[] Contenu)> Morceaux, long Image) Decouper(Stream f)
    {
        f.Position = 0;
        if (f.ReadByte() != 0xFF || f.ReadByte() != 0xD8)
            throw new InvalidDataException("Ce n'est pas une photo JPEG.");
        var morceaux = new List<(byte, byte[])>();
        var longueur = new byte[2];
        while (true)
        {
            long debut = f.Position;
            int o = f.ReadByte();
            int marque = f.ReadByte();
            while (marque == 0xFF)
                marque = f.ReadByte();
            if (o != 0xFF || marque < 0)
                throw new InvalidDataException("La photo est abîmée.");
            if (marque == 0xDA)
                return (morceaux, debut);
            f.ReadExactly(longueur);
            var contenu = new byte[Math.Max(0, BinaryPrimitives.ReadUInt16BigEndian(longueur) - 2)];
            f.ReadExactly(contenu);
            morceaux.Add(((byte)marque, contenu));
        }
    }

    private static ReadOnlySpan<byte> EnTeteExif => "Exif\0\0"u8;
    private static ReadOnlySpan<byte> EnTeteXmp => "http://ns.adobe.com/xap/1.0/\0"u8;

    /// <summary>JFIF, Adobe et le profil de couleurs disent comment peindre l'image ; tout le reste parle d'autre chose.</summary>
    private static bool SertALImage(byte marque, ReadOnlySpan<byte> c) => marque switch
    {
        0xE0 => c.StartsWith("JFIF\0"u8),
        0xE2 => c.StartsWith("ICC_PROFILE\0"u8),
        0xEE => c.StartsWith("Adobe"u8),
        0xFE or (>= 0xE1 and <= 0xEF) => false,
        _ => true,
    };

    private static List<InfoCachee> DuJpeg(Stream f)
    {
        var (morceaux, image) = Decouper(f);
        var infos = new List<InfoCachee>();
        bool autre = false;
        foreach (var (marque, c) in morceaux.Where(m => !SertALImage(m.Marque, m.Contenu)))
            if (marque == 0xE1 && c.AsSpan().StartsWith(EnTeteExif))
                infos.AddRange(DuTiff(c.AsSpan(EnTeteExif.Length)));
            else if (marque == 0xE1 && c.AsSpan().StartsWith(EnTeteXmp))
                infos.AddRange(DuXmp(Encoding.UTF8.GetString(c, EnTeteXmp.Length, c.Length - EnTeteXmp.Length)));
            else if (marque == 0xFE && Lisible(Encoding.UTF8.GetString(c)) is { Length: > 0 } note)
                infos.Add(new(GenreCache.Autre, "Commentaire", note));
            else
                autre = true;
        if (FinDImage(f, image) is var fin && fin < f.Length)
            infos.Add(new(GenreCache.Autre, "Après la photo", $"{FormatTaille.Texte(f.Length - fin)} ajoutés par l'appareil, souvent une courte vidéo avec le son"));
        if (autre && infos.Count == 0)
            infos.Add(new(GenreCache.Autre, "Notes de l'appareil ou du logiciel", "sans détail lisible"));
        return Uniques(infos);
    }

    /// <summary>
    /// Juste après la marque de fin. Entre deux passes d'une photo progressive, des tables portent leur longueur : on les saute,
    /// car leurs octets peuvent ressembler à une fin, et la copie serait coupée là.
    /// </summary>
    internal static long FinDImage(Stream f, long image)
    {
        f.Position = image;
        while (true)
        {
            int o = f.ReadByte();
            while (o >= 0 && o != 0xFF)
                o = f.ReadByte();
            while (o == 0xFF)
                o = f.ReadByte();
            if (o < 0)
                return f.Length;
            if (o == 0xD9)
                return f.Position;
            if (o is 0 or (>= 0xD0 and <= 0xD7))
                continue;
            int haut = f.ReadByte(), bas = f.ReadByte();
            if (bas < 0 || (haut << 8 | bas) is var n && (n < 2 || f.Position + n - 2 > f.Length))
                return f.Length;
            f.Position += n - 2;
        }
    }

    private static void SansInfosJpeg(Stream source, Stream cible)
    {
        var (morceaux, image) = Decouper(source);
        // Sans le sens de la photo, un portrait arriverait couché.
        int sens = morceaux.Where(m => m.Marque == 0xE1 && m.Contenu.AsSpan().StartsWith(EnTeteExif)).Select(m => Sens(m.Contenu.AsSpan(EnTeteExif.Length))).FirstOrDefault(s => s is > 1 and <= 8);
        long fin = FinDImage(source, image);
        cible.Write([0xFF, 0xD8]);
        var gardes = morceaux.Where(m => SertALImage(m.Marque, m.Contenu)).ToList();
        // JFIF doit venir en premier ; le sens se place juste après.
        int apres = gardes.Count > 0 && gardes[0].Marque == 0xE0 ? 1 : 0;
        if (sens > 1)
            gardes.Insert(apres, (0xE1, [.. EnTeteExif, .. "MM\0*"u8, 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, (byte)sens, 0, 0, 0, 0, 0, 0]));
        var longueur = new byte[2];
        foreach (var (marque, contenu) in gardes)
        {
            cible.Write([0xFF, marque]);
            BinaryPrimitives.WriteUInt16BigEndian(longueur, (ushort)(contenu.Length + 2));
            cible.Write(longueur);
            cible.Write(contenu);
        }
        Recopier(source, image, fin - image, cible);
    }

    private static void Recopier(Stream source, long debut, long nombre, Stream cible)
    {
        source.Position = debut;
        var tampon = new byte[1 << 16];
        while (nombre > 0 && source.Read(tampon, 0, (int)Math.Min(tampon.Length, nombre)) is > 0 and var n)
        {
            cible.Write(tampon, 0, n);
            nombre -= n;
        }
        if (nombre > 0)
            throw new InvalidDataException("Le fichier s'arrête avant sa fin.");
    }

    // --- EXIF ---

    private readonly ref struct Tiff(ReadOnlySpan<byte> octets)
    {
        private readonly ReadOnlySpan<byte> _o = octets;
        private readonly bool _petit = octets.Length > 1 && octets[0] == 'I';

        public bool EstLisible => _o.Length >= 8 && (_o.StartsWith("II*\0"u8) || _o.StartsWith("MM\0*"u8));
        public uint Premier => Long(4);
        public ushort Court(long p) => p < 0 || p + 2 > _o.Length ? (ushort)0 : _petit ? BinaryPrimitives.ReadUInt16LittleEndian(_o[(int)p..]) : BinaryPrimitives.ReadUInt16BigEndian(_o[(int)p..]);
        public uint Long(long p) => p < 0 || p + 4 > _o.Length ? 0 : _petit ? BinaryPrimitives.ReadUInt32LittleEndian(_o[(int)p..]) : BinaryPrimitives.ReadUInt32BigEndian(_o[(int)p..]);

        /// <summary>Étiquette, type, nombre et adresse des valeurs.</summary>
        public List<(ushort Etiquette, ushort Type, uint Nombre, long Ou)> Table(uint debut)
        {
            var table = new List<(ushort, ushort, uint, long)>();
            int n = debut == 0 ? 0 : Math.Min((int)Court(debut), 512);
            for (int i = 0; i < n; i++)
            {
                long p = debut + 2L + 12L * i;
                var (type, nombre) = (Court(p + 2), Long(p + 4));
                int poids = type switch { 1 or 2 or 7 => 1, 3 => 2, 4 or 9 => 4, 5 or 10 => 8, _ => 0 };
                table.Add((Court(p), type, nombre, poids == 0 ? -1 : (double)nombre * poids <= 4 ? p + 8 : Long(p + 8)));
            }
            return table;
        }

        public string Texte((ushort Etiquette, ushort Type, uint Nombre, long Ou) e) =>
            e.Type != 2 || e.Ou < 0 || e.Nombre > 4096 || e.Ou + e.Nombre > _o.Length ? "" : Lisible(Encoding.UTF8.GetString(_o.Slice((int)e.Ou, (int)e.Nombre)));

        public double? Rapport(long p) => p < 0 || p + 8 > _o.Length || Long(p + 4) is not (> 0 and var bas) ? null : (double)Long(p) / bas;
    }

    private static List<InfoCachee> DuTiff(ReadOnlySpan<byte> octets)
    {
        var infos = new List<InfoCachee>();
        var t = new Tiff(octets);
        if (!t.EstLisible)
            return infos;
        var principale = t.Table(t.Premier);
        // La table de l'appareil photo et celle du lieu sont rangées à part.
        var detail = principale.Where(e => e.Etiquette == 0x8769).Select(e => e.Ou).FirstOrDefault(-1) is >= 0 and var d ? t.Table(t.Long(d)) : [];
        var lieu = principale.Where(e => e.Etiquette == 0x8825).Select(e => e.Ou).FirstOrDefault(-1) is >= 0 and var g ? t.Table(t.Long(g)) : [];
        string marque = "", modele = "";
        foreach (var e in principale.Concat(detail))
        {
            var texte = t.Texte(e);
            if (texte.Length == 0)
                continue;
            switch (e.Etiquette)
            {
                case 0x010F: marque = texte; break;
                case 0x0110: modele = texte; break;
                case 0x013B: infos.Add(new(GenreCache.Personne, "Auteur", texte)); break;
                case 0x8298: infos.Add(new(GenreCache.Personne, "Droits d'auteur", texte)); break;
                case 0xA430: infos.Add(new(GenreCache.Personne, "Propriétaire de l'appareil", texte)); break;
                case 0xA431: infos.Add(new(GenreCache.Appareil, "Numéro de série de l'appareil", texte)); break;
                case 0xA435: infos.Add(new(GenreCache.Appareil, "Numéro de série de l'objectif", texte)); break;
                case 0x0131: infos.Add(new(GenreCache.Appareil, "Logiciel", texte)); break;
                case 0x010E: infos.Add(new(GenreCache.Autre, "Description", texte)); break;
                case 0x9003: infos.Add(new(GenreCache.Date, "Prise le", DateExif(texte))); break;
            }
        }
        if (modele.Length > 0 || marque.Length > 0)
            infos.Add(new(GenreCache.Appareil, "Appareil", modele.StartsWith(marque, StringComparison.OrdinalIgnoreCase) ? modele : $"{marque} {modele}".Trim()));
        if (Position(t, lieu) is { } ou)
            infos.Add(new(GenreCache.Lieu, "Lieu de la photo", ou));
        else if (lieu.Any(e => e.Etiquette is 2 or 4))
            infos.Add(new(GenreCache.Lieu, "Lieu de la photo", "présent, illisible"));
        if (infos.Count == 0 && (principale.Any(e => e.Etiquette is not (0x0112 or 0x0213 or 0x011A or 0x011B or 0x0128)) || detail.Count > 0))
            infos.Add(new(GenreCache.Autre, "Réglages de l'appareil", "sans nom ni lieu"));
        return infos;
    }

    private static int Sens(ReadOnlySpan<byte> octets)
    {
        var t = new Tiff(octets);
        foreach (var e in t.EstLisible ? t.Table(t.Premier) : [])
            if (e.Etiquette == 0x0112 && e.Type == 3)
                return t.Court(e.Ou);
        return 0;
    }

    private static string? Position(Tiff t, List<(ushort Etiquette, ushort Type, uint Nombre, long Ou)> table)
    {
        double? nord = null, est = null;
        string sud = "", ouest = "";
        foreach (var e in table)
            switch (e.Etiquette)
            {
                case 1: sud = t.Texte(e); break;
                case 2: nord = Degres(t, e); break;
                case 3: ouest = t.Texte(e); break;
                case 4: est = Degres(t, e); break;
            }
        return nord is not { } n || est is not { } l || n == 0 && l == 0 ? null : DireLieu(sud.StartsWith('S') ? -n : n, ouest.StartsWith('W') ? -l : l);
    }

    private static double? Degres(Tiff t, (ushort Etiquette, ushort Type, uint Nombre, long Ou) e) =>
        e.Nombre != 3 || e.Type != 5 || e.Ou < 0 || t.Rapport(e.Ou) is not { } d || t.Rapport(e.Ou + 8) is not { } m ? null : d + m / 60 + (t.Rapport(e.Ou + 16) ?? 0) / 3600;

    private static string DireLieu(double latitude, double longitude) => string.Create(CultureInfo.InvariantCulture, $"{latitude:0.0000}, {longitude:0.0000}, à quelques mètres près");

    private static string DateExif(string texte) =>
        DateTime.TryParseExact(texte, "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? $"{date:dd/MM/yyyy à HH:mm}" : texte;

    private static string Lisible(string texte)
    {
        var net = new string([.. texte.TrimEnd('\0').Where(c => !char.IsControl(c) && c != '\uFFFD')]).Trim();
        return net.Length > 200 ? net[..200] + "…" : net;
    }

    private static List<InfoCachee> Uniques(IEnumerable<InfoCachee> infos) => infos.Where(i => i.Valeur.Length > 0).DistinctBy(i => (i.Quoi, i.Valeur)).OrderBy(i => i.Genre).ToList();

    // --- XMP : du XML que glissent les logiciels de retouche ---

    [GeneratedRegex(@"(?:exif:GPSLatitude|GPSLatitude)(?:>|=[""'])([^<""']+)", RegexOptions.CultureInvariant)]
    private static partial Regex LatitudeXmp();
    [GeneratedRegex(@"dc:creator>\s*<rdf:Seq>\s*<rdf:li[^>]*>([^<]+)", RegexOptions.CultureInvariant)]
    private static partial Regex AuteurXmp();
    [GeneratedRegex(@"xmp:CreatorTool(?:>|=[""'])([^<""']+)", RegexOptions.CultureInvariant)]
    private static partial Regex OutilXmp();

    private static List<InfoCachee> DuXmp(string xmp)
    {
        var infos = new List<InfoCachee>();
        if (LatitudeXmp().Match(xmp) is { Success: true } lieu)
            infos.Add(new(GenreCache.Lieu, "Lieu de la photo", Lisible(lieu.Groups[1].Value)));
        if (AuteurXmp().Match(xmp) is { Success: true } auteur)
            infos.Add(new(GenreCache.Personne, "Auteur", Lisible(System.Net.WebUtility.HtmlDecode(auteur.Groups[1].Value))));
        if (OutilXmp().Match(xmp) is { Success: true } outil)
            infos.Add(new(GenreCache.Appareil, "Logiciel", Lisible(System.Net.WebUtility.HtmlDecode(outil.Groups[1].Value))));
        if (infos.Count == 0)
            infos.Add(new(GenreCache.Autre, "Notes d'un logiciel de retouche", "sans nom ni lieu"));
        return infos;
    }

    // --- PNG ---

    private static IEnumerable<(string Nom, long Debut, uint Longueur)> MorceauxPng(Stream f)
    {
        var entete = new byte[8];
        f.Position = 0;
        f.ReadExactly(entete);
        if (!entete.AsSpan().SequenceEqual((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
            throw new InvalidDataException("Ce n'est pas une image PNG.");
        for (long p = 8; ;)
        {
            f.Position = p;
            f.ReadExactly(entete);
            var (longueur, nom) = (BinaryPrimitives.ReadUInt32BigEndian(entete), Encoding.ASCII.GetString(entete, 4, 4));
            if (p + 12 + longueur > f.Length)
                throw new InvalidDataException("L'image est coupée.");
            yield return (nom, p, longueur);
            if (nom == "IEND")
                yield break;
            p += 12 + longueur;
        }
    }

    private static readonly HashSet<string> TextesPng = ["tEXt", "zTXt", "iTXt", "eXIf", "tIME"];

    private static List<InfoCachee> DuPng(Stream f)
    {
        var infos = new List<InfoCachee>();
        long fin = 0;
        foreach (var (nom, debut, longueur) in MorceauxPng(f).ToList())
        {
            fin = debut + 12 + longueur;
            if (!TextesPng.Contains(nom))
                continue;
            var c = new byte[Math.Min(longueur, 1 << 20)];
            f.Position = debut + 8;
            f.ReadExactly(c);
            if (nom == "eXIf")
                infos.AddRange(DuTiff(c));
            else if (nom == "tIME")
                infos.Add(new(GenreCache.Date, "Modifiée le", c.Length >= 5 ? $"{c[3]:00}/{c[2]:00}/{BinaryPrimitives.ReadUInt16BigEndian(c)}" : "date"));
            else
            {
                var texte = Encoding.UTF8.GetString(c);
                var cle = Lisible(texte.Split('\0')[0]);
                if (cle == "XML:com.adobe.xmp")
                    infos.AddRange(DuXmp(texte));
                else
                    infos.Add(new(cle is "Author" ? GenreCache.Personne : cle is "Software" ? GenreCache.Appareil : GenreCache.Autre, cle is "Author" ? "Auteur" : cle is "Software" ? "Logiciel" : "Commentaire",
                        nom == "tEXt" ? Lisible(texte[(texte.IndexOf('\0') + 1)..]) is { Length: > 0 } valeur ? cle is "Author" or "Software" ? valeur : $"{cle} : {valeur}" : cle : cle));
            }
        }
        if (fin < f.Length)
            infos.Add(new(GenreCache.Autre, "Après l'image", $"{FormatTaille.Texte(f.Length - fin)} ajoutés par un logiciel"));
        return Uniques(infos);
    }

    private static void SansInfosPng(Stream source, Stream cible)
    {
        Recopier(source, 0, 8, cible);
        foreach (var (nom, debut, longueur) in MorceauxPng(source).ToList())
            if (!TextesPng.Contains(nom))
                Recopier(source, debut, 12 + longueur, cible);
    }

    // --- HEIC, MP4, MOV : des boîtes dans des boîtes ---

    private readonly record struct Boite(string Nom, long Debut, long Contenu, long Fin);

    private static List<Boite> Boites(Stream f, long debut, long fin)
    {
        var boites = new List<Boite>();
        var entete = new byte[16];
        while (debut + 8 <= fin && boites.Count < 10_000)
        {
            f.Position = debut;
            int lus = f.ReadAtLeast(entete, 16, throwOnEndOfStream: false);
            long longueur = BinaryPrimitives.ReadUInt32BigEndian(entete);
            int devant = 8;
            if (longueur == 1)
                (longueur, devant) = (lus < 16 ? -1 : BinaryPrimitives.ReadInt64BigEndian(entete.AsSpan(8)), 16);
            else if (longueur == 0)
                longueur = fin - debut;
            if (longueur < devant || longueur > fin - debut)
                break;
            boites.Add(new(Encoding.Latin1.GetString(entete, 4, 4), debut, debut + devant, debut + longueur));
            debut += longueur;
        }
        return boites;
    }

    private static byte[] Octets(Stream f, long debut, long fin)
    {
        var o = new byte[Math.Clamp(fin - debut, 0, 16 << 20)];
        f.Position = debut;
        f.ReadExactly(o);
        return o;
    }

    /// <summary>Dans une vidéo, le lieu et l'appareil vivent dans « udta » et « meta », sous « moov » et sous chaque piste.</summary>
    private static List<Boite> NotesDeVideo(Stream f)
    {
        var notes = new List<Boite>();
        foreach (var moov in Boites(f, 0, f.Length).Where(b => b.Nom == "moov"))
        {
            var dedans = Boites(f, moov.Contenu, moov.Fin);
            notes.AddRange(dedans.Where(b => b.Nom is "udta" or "meta"));
            notes.AddRange(dedans.Where(b => b.Nom == "trak").SelectMany(t => Boites(f, t.Contenu, t.Fin)).Where(b => b.Nom is "udta" or "meta"));
        }
        notes.AddRange(Boites(f, 0, f.Length).Where(b => b.Nom == "uuid"));
        return notes;
    }

    [GeneratedRegex(@"[+-]\d{2}\.\d+[+-]\d{3}\.\d+")]
    private static partial Regex Iso6709();

    private static List<InfoCachee> DesBoites(Stream f)
    {
        var infos = new List<InfoCachee>();
        foreach (var (debut, fin, exif) in NotesDePhoto(f))
        {
            var o = Octets(f, debut, fin);
            if (!exif)
                infos.AddRange(o.AsSpan().IndexOfAnyExcept((byte)0, (byte)' ') < 0 ? [] : DuXmp(Encoding.UTF8.GetString(o)));
            // Quatre octets disent où commence la table ; « Exif » la précède souvent.
            else if (o.Length > 12 && o.AsSpan(4).IndexOf("MM\0*"u8) is var gros && o.AsSpan(4).IndexOf("II*\0"u8) is var petit && (gros < 0 ? petit : petit < 0 ? gros : Math.Min(gros, petit)) is >= 0 and < 64 and var ou)
                infos.AddRange(DuTiff(o.AsSpan(4 + ou)));
        }
        foreach (var note in NotesDeVideo(f))
        {
            var texte = Encoding.Latin1.GetString(Octets(f, note.Contenu, note.Fin));
            int avant = infos.Count;
            if (Iso6709().Match(texte) is { Success: true } lieu)
                infos.Add(new(GenreCache.Lieu, "Lieu de la vidéo", lieu.Value));
            if (texte.Contains("com.apple.quicktime.model", StringComparison.Ordinal) || texte.Contains("com.apple.quicktime.make", StringComparison.Ordinal))
                infos.Add(new(GenreCache.Appareil, "Appareil", "un iPhone ou un iPad, avec sa version"));
            else if (texte.Contains("com.android.version", StringComparison.Ordinal))
                infos.Add(new(GenreCache.Appareil, "Appareil", "un téléphone Android, avec sa version"));
            if (infos.Count == avant && note.Fin > note.Contenu + 8)
                infos.Add(new(GenreCache.Autre, "Notes de l'appareil ou du logiciel", "sans détail lisible"));
        }
        // Une caméra d'action écrit son trajet dans une piste, à côté de l'image et du son.
        foreach (var piste in Boites(f, 0, f.Length).Where(b => b.Nom == "moov").SelectMany(m => Boites(f, m.Contenu, m.Fin)).Where(b => b.Nom == "trak"))
            if (Octets(f, piste.Contenu, Math.Min(piste.Fin, piste.Contenu + 4096)) is var debut && (debut.AsSpan().IndexOf("gpmd"u8) >= 0 || debut.AsSpan().IndexOf("camm"u8) >= 0 || debut.AsSpan().IndexOf("location.ISO6709"u8) >= 0))
                infos.Add(new(GenreCache.Lieu, "Trajet de la caméra", "noté tout au long de la vidéo", "Hygie ne sait pas le retirer : exporte la vidéo depuis un logiciel de montage."));
        return Uniques(infos);
    }

    /// <summary>Une photo HEIC note ses éléments dans « iinf » et leur place dans « iloc » : l'EXIF en est un, le XMP un autre.</summary>
    private static List<(long Debut, long Fin, bool Exif)> NotesDePhoto(Stream f)
    {
        var notes = new List<(long, long, bool)>();
        if (Boites(f, 0, f.Length).FirstOrDefault(b => b.Nom == "meta") is not { Nom: "meta" } meta)
            return notes;
        var dedans = Boites(f, meta.Contenu + 4, meta.Fin);
        if (dedans.FirstOrDefault(b => b.Nom == "iinf") is not { Nom: "iinf" } iinf || dedans.FirstOrDefault(b => b.Nom == "iloc") is not { Nom: "iloc" } iloc)
            return notes;
        var tete = Octets(f, iinf.Contenu, iinf.Contenu + 1);
        var elements = new Dictionary<uint, bool>();
        foreach (var e in Boites(f, iinf.Contenu + (tete[0] == 0 ? 6 : 8), iinf.Fin).Where(b => b.Nom == "infe"))
        {
            var o = Octets(f, e.Contenu, e.Fin);
            if (o.Length < 12 || o[0] is not (2 or 3))
                continue;
            int large = o[0] == 3 ? 4 : 2;
            uint id = large == 4 ? BinaryPrimitives.ReadUInt32BigEndian(o.AsSpan(4)) : BinaryPrimitives.ReadUInt16BigEndian(o.AsSpan(4));
            var genre = o.AsSpan(4 + large + 2, 4);
            if (genre.SequenceEqual("Exif"u8))
                elements[id] = true;
            else if (genre.SequenceEqual("mime"u8) && Encoding.Latin1.GetString(o).Contains("rdf+xml", StringComparison.Ordinal))
                elements[id] = false;
        }
        if (elements.Count == 0)
            return notes;
        var l = Octets(f, iloc.Contenu, iloc.Fin);
        int p = 4, tours = 0;
        long Nombre(int large)
        {
            // Une table piégée annonce des milliards de parts vides : aucune vraie photo n'en approche.
            if (l.Length < 8 || ++tours > 1_000_000)
                throw new InvalidDataException("La table de la photo n'a pas de sens.");
            long n = 0;
            for (int i = 0; i < large; i++)
                n = (n << 8) | (p < l.Length ? l[p++] : throw new InvalidDataException("La table de la photo est coupée."));
            return n;
        }
        int tailles = (int)Nombre(2), version = l[0], nombre = (int)Nombre(version == 2 ? 4 : 2);
        int lAdresse = tailles >> 12, lLongueur = (tailles >> 8) & 15, lBase = (tailles >> 4) & 15, lIndice = version is 1 or 2 ? tailles & 15 : 0;
        for (int i = 0; i < nombre; i++)
        {
            uint id = (uint)Nombre(version == 2 ? 4 : 2);
            int methode = version is 1 or 2 ? (int)Nombre(2) & 15 : 0;
            _ = Nombre(2);
            long depart = Nombre(lBase);
            int parts = (int)Nombre(2);
            for (int k = 0; k < parts; k++)
            {
                _ = Nombre(lIndice);
                long adresse = depart + Nombre(lAdresse), longueur = Nombre(lLongueur);
                if (!elements.TryGetValue(id, out bool exif))
                    continue;
                // Rangé ailleurs que dans le corps du fichier : on ne saurait pas l'effacer, donc on ne prétend pas.
                if (methode != 0 || adresse < 0 || longueur <= 0 || adresse > f.Length - longueur)
                    throw new InvalidDataException("Les notes de cette photo sont rangées d'une façon qu'Hygie ne connaît pas.");
                notes.Add((adresse, adresse + longueur, exif));
            }
        }
        return notes;
    }

    /// <summary>Rien ne change de place, les adresses écrites dans le fichier restent donc bonnes : les notes deviennent du vide.</summary>
    private static void SansInfosBoites(Stream source, Stream cible)
    {
        Recopier(source, 0, source.Length, cible);
        foreach (var (debut, fin, exif) in NotesDePhoto(source))
        {
            var vide = new byte[fin - debut];
            if (!exif)
                vide.AsSpan().Fill((byte)' ');
            else if (vide.Length >= 18)
                // Une table vide, mais juste : quelques lecteurs refuseraient la photo sans elle.
                "MM\0*\0\0\0\x08"u8.CopyTo(vide.AsSpan(4));
            cible.Position = debut;
            cible.Write(vide);
        }
        foreach (var note in NotesDeVideo(source))
        {
            cible.Position = note.Debut + 4;
            cible.Write("free"u8);
            cible.Position = note.Contenu;
            var vide = new byte[1 << 16];
            for (long reste = note.Fin - note.Contenu; reste > 0; reste -= vide.Length)
                cible.Write(vide, 0, (int)Math.Min(vide.Length, reste));
        }
    }

    // --- Documents Office et LibreOffice ---

    private const string Resume = "docProps/core.xml", Etendu = "docProps/app.xml", Perso = "docProps/custom.xml", Meta = "meta.xml", Classeur = "xl/workbook.xml", Modele = "word/_rels/settings.xml.rels";

    /// <summary>Ceux qui ont un jour commenté ou corrigé : leur nom reste ici après le retrait de leurs commentaires.</summary>
    private static readonly string[] Relecteurs = ["word/people.xml", "xl/persons/person.xml", "ppt/commentAuthors.xml"];

    /// <summary>Excel note où le classeur a été enregistré, donc souvent le nom du compte et ses dossiers.</summary>
    [GeneratedRegex(@"<mc:AlternateContent\b(?:(?!</mc:AlternateContent>).)*?absPath\b[^>]*?\burl=""([^""]*)(?:(?!</mc:AlternateContent>).)*</mc:AlternateContent>", RegexOptions.Singleline)]
    private static partial Regex DossierDuClasseur();
    [GeneratedRegex(@"Target=""file:///([^""]*[\\/])([^""\\/]+)""")]
    private static partial Regex DossierDuModele();

    private static readonly Dictionary<string, (GenreCache Genre, string Quoi)> Champs = new(StringComparer.Ordinal)
    {
        ["creator"] = (GenreCache.Personne, "Auteur"), ["initial-creator"] = (GenreCache.Personne, "Auteur"), ["lastModifiedBy"] = (GenreCache.Personne, "Dernière personne à l'avoir modifié"), ["printed-by"] = (GenreCache.Personne, "Imprimé par"),
        ["Manager"] = (GenreCache.Travail, "Responsable"), ["Company"] = (GenreCache.Travail, "Entreprise"), ["title"] = (GenreCache.Autre, "Titre d'origine"), ["subject"] = (GenreCache.Autre, "Sujet"), ["description"] = (GenreCache.Autre, "Commentaire"),
        ["keywords"] = (GenreCache.Autre, "Mots-clés"), ["keyword"] = (GenreCache.Autre, "Mots-clés"), ["category"] = (GenreCache.Travail, "Catégorie"), ["TotalTime"] = (GenreCache.Travail, "Temps passé dessus"), ["editing-duration"] = (GenreCache.Travail, "Temps passé dessus"),
        ["Template"] = (GenreCache.Travail, "Modèle"), ["HyperlinkBase"] = (GenreCache.Travail, "Dossier des liens"), ["created"] = (GenreCache.Date, "Créé le"), ["creation-date"] = (GenreCache.Date, "Créé le"),
    };

    private static ZipArchive Archive(Stream f)
    {
        if (f.Length > TailleDocument)
            throw new IOException($"Il dépasse {FormatTaille.Texte(TailleDocument)}.");
        f.Position = 0;
        try { return new(f, ZipArchiveMode.Read, leaveOpen: true); }
        catch (InvalidDataException) { throw new IOException("Il est protégé par un mot de passe, ou abîmé."); }
    }

    /// <summary>Une archive piégée annonce peu et rend sans fin.</summary>
    private static byte[] Contenu(ZipArchiveEntry e, int maximum = EntreeMaximale)
    {
        using var flux = e.Open();
        using var memoire = new MemoryStream();
        var tampon = new byte[1 << 16];
        while (flux.Read(tampon) is > 0 and var n)
        {
            memoire.Write(tampon, 0, n);
            if (memoire.Length > maximum)
                throw new IOException("Un morceau de ce document est démesuré.");
        }
        return memoire.ToArray();
    }

    private static XDocument Xml(byte[] octets)
    {
        using var lecteur = XmlReader.Create(new MemoryStream(octets), new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        return XDocument.Load(lecteur);
    }

    private static IEnumerable<InfoCachee> DesChamps(ZipArchive archive, params string[] fichiers)
    {
        foreach (var nom in fichiers)
            if (archive.GetEntry(nom) is { } entree)
                foreach (var e in Xml(Contenu(entree)).Descendants().Where(e => !e.HasElements && Champs.ContainsKey(e.Name.LocalName)))
                {
                    var (genre, quoi) = Champs[e.Name.LocalName];
                    if (Lisible(e.Value) is { Length: > 0 } valeur && valeur != "0" && !(e.Name.LocalName == "Template" && valeur.StartsWith("Normal", StringComparison.OrdinalIgnoreCase)))
                        yield return new(genre, quoi, DireChamp(e.Name.LocalName, valeur));
                }
    }

    private static string DireChamp(string champ, string valeur) => champ switch
    {
        "TotalTime" when int.TryParse(valeur, out int minutes) => Mots.Duree(TimeSpan.FromMinutes(minutes)),
        "editing-duration" => Duree(valeur),
        "created" or "creation-date" => DateTime.TryParse(valeur, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? $"{date:dd/MM/yyyy à HH:mm}" : valeur,
        _ => valeur,
    };

    private static string Duree(string iso)
    {
        try { return Mots.Duree(XmlConvert.ToTimeSpan(iso)); }
        catch (FormatException) { return iso; }
    }

    private static List<InfoCachee> DOffice(Stream f)
    {
        using var archive = Archive(f);
        if (archive.Entries.Any(e => e.FullName.StartsWith("_xmlsignatures/", StringComparison.OrdinalIgnoreCase)))
            throw new IOException("il est signé, et le changer casserait la signature.");
        var infos = DesChamps(archive, Resume, Etendu).ToList();
        if (archive.GetEntry(Perso) is { } perso)
            infos.AddRange(Xml(Contenu(perso)).Descendants().Where(e => e.Name.LocalName == "property").Select(e => new InfoCachee(GenreCache.Travail, "Propriété ajoutée", Lisible($"{e.Attribute("name")?.Value} : {e.Value}"))));
        var commentaires = archive.Entries.Where(e => e.FullName is "word/comments.xml" || e.FullName.StartsWith("xl/comments", StringComparison.Ordinal) || e.FullName.StartsWith("xl/threadedComments/", StringComparison.Ordinal) || e.FullName.StartsWith("ppt/comments/", StringComparison.Ordinal)).ToList();
        if (commentaires.Count > 0)
            infos.Add(new(GenreCache.Autre, "Commentaires dans la marge", "avec le nom de qui les a écrits", "Ils font partie du document : supprime-les dans le logiciel, onglet Révision."));
        bool suivies = archive.GetEntry("word/document.xml") is { } texte && Suivies(Encoding.UTF8.GetString(Contenu(texte)));
        if (suivies)
            infos.Add(new(GenreCache.Autre, "Modifications suivies", "le texte d'avant y est encore", "Dans Word, onglet Révision, accepte ou refuse toutes les modifications."));
        if (commentaires.Count == 0 && !suivies)
            foreach (var r in Relecteurs)
                if (archive.GetEntry(r) is { } entree)
                    infos.AddRange(Xml(Contenu(entree)).Descendants().SelectMany(e => e.Attributes()).Where(a => a.Name.LocalName is "author" or "displayName" or "name").Select(a => new InfoCachee(GenreCache.Personne, "A relu ou commenté", Lisible(a.Value))));
        if (archive.GetEntry(Classeur) is { } classeur && DossierDuClasseur().Match(Encoding.UTF8.GetString(Contenu(classeur))) is { Success: true, Groups: var g })
            infos.Add(new(GenreCache.Personne, "Dossier d'origine", Lisible(System.Net.WebUtility.HtmlDecode(g[1].Value))));
        if (archive.GetEntry(Modele) is { } modele)
            infos.AddRange(DossierDuModele().Matches(Encoding.UTF8.GetString(Contenu(modele))).Select(m => new InfoCachee(GenreCache.Personne, "Dossier du modèle", Lisible(Uri.UnescapeDataString(System.Net.WebUtility.HtmlDecode(m.Groups[1].Value))))));
        infos.AddRange(PhotosDedans(archive));
        return Uniques(infos);
    }

    private static bool Suivies(string xml) => xml.Contains("<w:ins ", StringComparison.Ordinal) || xml.Contains("<w:del ", StringComparison.Ordinal);

    private static List<InfoCachee> DOpenDocument(Stream f)
    {
        using var archive = Archive(f);
        if (archive.GetEntry("META-INF/documentsignatures.xml") is not null)
            throw new IOException("il est signé, et le changer casserait la signature.");
        if (archive.GetEntry("META-INF/manifest.xml") is { } manifeste && Encoding.UTF8.GetString(Contenu(manifeste)).Contains("encryption-data", StringComparison.Ordinal))
            throw new IOException("il est protégé par un mot de passe.");
        var infos = DesChamps(archive, Meta).ToList();
        if (archive.GetEntry("content.xml") is { } contenu && Encoding.UTF8.GetString(Contenu(contenu)) is var texte)
        {
            if (texte.Contains("<text:tracked-changes", StringComparison.Ordinal))
                infos.Add(new(GenreCache.Autre, "Modifications suivies", "le texte d'avant y est encore", "Dans LibreOffice, menu Édition, Suivi des modifications, accepte-les ou refuse-les toutes."));
            if (texte.Contains("<office:annotation", StringComparison.Ordinal))
                infos.Add(new(GenreCache.Autre, "Commentaires dans la marge", "avec le nom de qui les a écrits", "Ils font partie du document : supprime-les dans LibreOffice."));
        }
        infos.AddRange(PhotosDedans(archive));
        return Uniques(infos);
    }

    private static bool EstUnePhoto(ZipArchiveEntry e) => e.FullName.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || e.FullName.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase);

    /// <summary>Une photo collée dans un document y garde souvent son lieu.</summary>
    private static IEnumerable<InfoCachee> PhotosDedans(ZipArchive archive)
    {
        foreach (var e in archive.Entries.Where(EstUnePhoto))
        {
            List<InfoCachee> infos;
            try { infos = DuJpeg(new MemoryStream(Contenu(e))); }
            catch (Exception x) when (x is InvalidDataException or EndOfStreamException) { continue; }
            foreach (var i in infos.Where(i => i.Genre is GenreCache.Lieu or GenreCache.Personne))
                yield return i with { Quoi = $"{i.Quoi}, dans une image" };
        }
    }

    private static void SansInfosArchive(Stream source, Stream cible, bool ouvert)
    {
        using var avant = Archive(source);
        using var apres = new ZipArchive(cible, ZipArchiveMode.Create, leaveOpen: true);
        // Les noms des relecteurs ne partent que si plus rien ne les cite dans le document.
        bool cites = !ouvert && DOffice(source).Any(i => !i.SeRetire);
        foreach (var e in avant.Entries)
        {
            // « mimetype » s'écrit en premier et sans compression : c'est à lui qu'on reconnaît ces documents.
            var neuve = apres.CreateEntry(e.FullName, e.FullName == "mimetype" ? CompressionLevel.NoCompression : CompressionLevel.Optimal);
            // La date des morceaux dirait encore quand il a été fait.
            neuve.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
            if (e.FullName.EndsWith('/'))
                continue;
            using var flux = neuve.Open();
            if (e.FullName is Resume or Etendu or Perso || ouvert && e.FullName == Meta)
                flux.Write(Vider(Xml(Contenu(e))));
            else if (!cites && Relecteurs.Contains(e.FullName))
                flux.Write(Vider(Xml(Contenu(e))));
            else if (e.FullName == Classeur)
                flux.Write(new UTF8Encoding(false).GetBytes(DossierDuClasseur().Replace(Encoding.UTF8.GetString(Contenu(e)), "")));
            else if (e.FullName == Modele)
                flux.Write(new UTF8Encoding(false).GetBytes(DossierDuModele().Replace(Encoding.UTF8.GetString(Contenu(e)), "Target=\"file:///$2\"")));
            else if (EstUnePhoto(e) && Contenu(e) is var photo)
            {
                using var nette = new MemoryStream();
                try { SansInfosJpeg(new MemoryStream(photo), nette); }
                catch (Exception x) when (x is InvalidDataException or EndOfStreamException) { nette.SetLength(0); nette.Write(photo); }
                nette.Position = 0;
                nette.CopyTo(flux);
            }
            else
                using (var lu = e.Open())
                    lu.CopyTo(flux);
        }
    }

    /// <summary>La racine et ses espaces de noms restent : Word refuserait un document à qui ce morceau manque.</summary>
    private static byte[] Vider(XDocument xml)
    {
        if (xml.Root is { } racine)
        {
            // LibreOffice veut retrouver « office:meta » sous la racine.
            var garde = racine.Elements().Where(e => e.Name.LocalName == "meta").ToList();
            foreach (var g in garde)
                g.RemoveNodes();
            racine.ReplaceNodes(garde);
        }
        using var memoire = new MemoryStream();
        using (var ecrivain = XmlWriter.Create(memoire, new() { Encoding = new UTF8Encoding(false) }))
            xml.Save(ecrivain);
        return memoire.ToArray();
    }

    // --- PDF : lire seulement ---

    private const string ResteDuPdf = "Hygie ne sait pas récrire un PDF. Refais-le depuis le document nettoyé.";

    [GeneratedRegex(@"/(Author|Creator|Title|Company)\s*(\((?:\\.|[^\\()])*\)|<[0-9A-Fa-f\s]*>)")]
    private static partial Regex ChampPdf();

    private static List<InfoCachee> DuPdf(Stream f)
    {
        // Le résumé est au début ou à la fin ; un PDF de 500 Mo ne se lit pas en entier pour autant.
        const int Bout = 4 << 20;
        var texte = Encoding.Latin1.GetString(Octets(f, 0, Math.Min(f.Length, Bout))) + (f.Length > Bout ? Encoding.Latin1.GetString(Octets(f, Math.Max(Bout, f.Length - Bout), f.Length)) : "");
        if (!texte.Contains("%PDF-", StringComparison.Ordinal))
            throw new InvalidDataException("Ce n'est pas un PDF.");
        var infos = ChampPdf().Matches(texte).Select(m => (Nom: m.Groups[1].Value, Valeur: Lisible(ChainePdf(m.Groups[2].Value)))).Where(c => c.Valeur.Length > 0)
            .Select(c => c.Nom switch
            {
                "Author" => new InfoCachee(GenreCache.Personne, "Auteur", c.Valeur, ResteDuPdf),
                "Company" => new(GenreCache.Travail, "Entreprise", c.Valeur, ResteDuPdf),
                "Title" => new(GenreCache.Autre, "Titre d'origine", c.Valeur, ResteDuPdf),
                _ => new(GenreCache.Appareil, "Logiciel", c.Valeur, ResteDuPdf),
            }).ToList();
        if (AuteurXmp().Match(texte) is { Success: true } auteur)
            infos.Add(new(GenreCache.Personne, "Auteur", Lisible(System.Net.WebUtility.HtmlDecode(Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(auteur.Groups[1].Value)))), ResteDuPdf));
        return Uniques(infos);
    }

    internal static string ChainePdf(string ecrit)
    {
        byte[] octets;
        if (ecrit[0] == '<')
        {
            var hexa = new string([.. ecrit.Where(Uri.IsHexDigit)]);
            octets = Convert.FromHexString(hexa.Length % 2 == 0 ? hexa : hexa + "0");
        }
        else
        {
            var sortie = new List<byte>();
            for (int i = 1; i < ecrit.Length - 1; i++)
            {
                if (ecrit[i] != '\\')
                {
                    sortie.Add((byte)ecrit[i]);
                    continue;
                }
                char c = ecrit[++i];
                if (c is >= '0' and <= '7')
                {
                    int n = 0, k = 0;
                    for (; k < 3 && i + k < ecrit.Length - 1 && ecrit[i + k] is >= '0' and <= '7'; k++)
                        n = n * 8 + (ecrit[i + k] - '0');
                    i += k - 1;
                    sortie.Add((byte)n);
                }
                else if (c is not ('\r' or '\n'))
                    sortie.Add((byte)(c switch { 'n' => '\n', 'r' => '\r', 't' => '\t', 'b' => '\b', 'f' => '\f', _ => c }));
            }
            octets = [.. sortie];
        }
        return octets is [0xFE, 0xFF, ..] ? Encoding.BigEndianUnicode.GetString(octets, 2, octets.Length - 2) : octets is [0xEF, 0xBB, 0xBF, ..] ? Encoding.UTF8.GetString(octets, 3, octets.Length - 3) : Encoding.Latin1.GetString(octets);
    }
}
