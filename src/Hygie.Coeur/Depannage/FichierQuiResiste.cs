using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Depannage;

public enum GenreTeneur { Fenetre, SansFenetre, Service, Explorateur, Windows }

/// <summary>Un programme qui garde un fichier ouvert.</summary>
/// <param name="Depuis">Quand il a été lancé : Windows redonne le même numéro à un autre programme.</param>
public sealed record Teneur(int Numero, DateTime Depuis, string Nom, GenreTeneur Genre)
{
    public override string ToString() => Nom;
}

public enum ObstacleFichier
{
    /// <summary>Un programme le tient ouvert.</summary>
    Tenu,
    /// <summary>Rien dedans, ou rien de lisible.</summary>
    Abime,
    /// <summary>Son contenu n'est pas ce que son nom annonce.</summary>
    MauvaisNom,
    /// <summary>Un programme déguisé en document.</summary>
    Deguise,
    /// <summary>Aucun logiciel de ce PC n'ouvre ce genre de fichier.</summary>
    SansLogiciel,
    /// <summary>Trop long pour la plupart des logiciels.</summary>
    TropLong,
    /// <summary>Un nom que l'Explorateur ne sait ni ouvrir ni supprimer.</summary>
    NomInterdit,
    EnLigne,
    LectureSeule,
    /// <summary>Windows refuse de l'ouvrir à ce compte.</summary>
    Refuse,
}

/// <param name="Chemin">Le fichier ou le dossier en cause.</param>
/// <param name="Texte">Ce qui se passe et quoi faire.</param>
/// <param name="NomPropose">Le nom à lui donner ; nul si le renommer n'y changerait rien.</param>
public sealed record Obstacle(ObstacleFichier Genre, string Chemin, string Texte, string? NomPropose = null);

/// <param name="Teneurs">Les programmes à fermer ; vide si aucun.</param>
/// <param name="Limite">Le dossier avait plus de fichiers que ce qu'Hygie demande à Windows d'un coup.</param>
public sealed record EtatResistance(string Chemin, IReadOnlyList<Obstacle> Obstacles, IReadOnlyList<Teneur> Teneurs, bool Limite = false);

/// <summary>
/// Un fichier qui ne s'ouvre pas, ne se renomme pas ou ne se supprime pas : qui le tient, si son nom ment, s'il est trop
/// long. Hygie demande à un programme de se fermer comme le ferait sa croix ; elle ne l'arrête jamais de force.
/// </summary>
public static class FichierQuiResiste
{
    public const string Page = "Ça ne marche pas › Un fichier qui résiste";

    /// <summary>Au-delà, la plupart des logiciels, l'Explorateur compris, ne savent plus ouvrir un fichier.</summary>
    internal const int LongueurMaximale = 259;
    private const int FichiersDemandes = 2000, NomsMontres = 50;

    public static EtatResistance Examiner(string chemin, CancellationToken jeton)
    {
        chemin = Path.IsPathFullyQualified(chemin) ? chemin : throw new IOException("Donne le chemin entier, qui commence par la lettre d'un disque.");
        var entier = Entier(chemin);
        if (Directory.Exists(entier))
            return ExaminerDossier(chemin, jeton);
        if (!File.Exists(entier))
            throw new IOException("Ce fichier est introuvable. S'il est sur une clé ou un disque externe, branche-le d'abord.");
        var teneurs = Teneurs([chemin]);
        return new(chemin, Juger(Constater(chemin), teneurs.Count > 0), teneurs);
    }

    private static EtatResistance ExaminerDossier(string dossier, CancellationToken jeton)
    {
        var obstacles = new List<Obstacle>();
        if (ParLeNom(dossier) is { } deLui)
            obstacles.Add(deLui);
        var fichiers = new List<string>();
        bool limite = false;
        var aVoir = new Stack<DirectoryInfo>([new DirectoryInfo(Entier(dossier))]);
        while (aVoir.TryPop(out var d))
        {
            jeton.ThrowIfCancellationRequested();
            FileSystemInfo[] contenu;
            try { contenu = d.GetFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true }); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var e in contenu)
            {
                var ordinaire = Ordinaire(e.FullName);
                if (obstacles.Count < NomsMontres && ParLeNom(ordinaire) is { } o)
                    obstacles.Add(o);
                if (e is DirectoryInfo s && !ExplorateurFichiers.EstPointAnalyse(s.Attributes))
                    aVoir.Push(s);
                else if (e is FileInfo && !(limite = fichiers.Count >= FichiersDemandes))
                    fichiers.Add(ordinaire);
            }
        }
        return new(dossier, obstacles, Teneurs(fichiers), limite);
    }

    /// <summary>Sans ce préfixe, Windows corrige les noms de lui-même et refuse ceux qui sont trop longs.</summary>
    internal static string Entier(string chemin) => chemin.StartsWith(@"\\", StringComparison.Ordinal) ? chemin : @"\\?\" + chemin;

    private static string Ordinaire(string chemin) => chemin.StartsWith(@"\\?\", StringComparison.Ordinal) ? chemin[4..] : chemin;

    // --- Ce qu'on sait du fichier ---

    /// <param name="Contenu">Ce que disent ses premiers octets ; nul s'ils ne disent rien.</param>
    /// <param name="Ouvre">Un logiciel de ce PC se déclare pour cette extension.</param>
    internal sealed record EtatFichier(string Chemin, long Taille, GenreContenu? Contenu, bool Ouvre, Degat? Degat, bool EnLigne, bool LectureSeule, bool Refuse);

    private static EtatFichier Constater(string chemin)
    {
        var f = new FileInfo(Entier(chemin));
        bool enLigne = CopieSauvegarde.EstEnLigne(f), refuse = false;
        GenreContenu? contenu = null;
        if (!enLigne)
            try { contenu = Contenus.Lire(f.FullName); }
            catch (UnauthorizedAccessException) { refuse = true; }
            catch (IOException) { }
        return new(chemin, f.Length, contenu, OuvertPar(f.Extension), enLigne || refuse ? null : FichiersAbimes.Examiner(f), enLigne, f.IsReadOnly, refuse);
    }

    /// <summary>Du plus gênant au moins gênant. Ne demande rien à Windows, donc s'essaie sans fichier.</summary>
    internal static IReadOnlyList<Obstacle> Juger(EtatFichier e, bool tenu)
    {
        var obstacles = new List<Obstacle>();
        void Ajouter(ObstacleFichier genre, string texte, string? nom = null) => obstacles.Add(new(genre, e.Chemin, texte, nom));
        var extension = Path.GetExtension(e.Chemin).ToLowerInvariant();
        if (tenu)
            Ajouter(ObstacleFichier.Tenu, "Un programme le garde ouvert : tant qu'il le tient, Windows refuse de le supprimer, de le renommer ou de le déplacer.");
        if (ParLeNom(e.Chemin) is { } nom)
            obstacles.Add(nom);
        if (e.EnLigne)
            Ajouter(ObstacleFichier.EnLigne, "Son contenu n'est gardé qu'en ligne : sans Internet, il ne s'ouvre pas. « Toujours conserver sur cet appareil », au clic droit, le fait revenir pour de bon.");
        if (e.Refuse)
            Ajouter(ObstacleFichier.Refuse, "Windows refuse de l'ouvrir à ton compte. Il vient sans doute d'un autre compte ou d'un ancien PC : un administrateur peut t'en rendre l'accès, dans Propriétés, Sécurité, Avancé.");
        bool deguise = e.Contenu?.Genre == GenreContenu.Programme.Genre && Contenus.EstUnDocument(extension);
        if (deguise)
            Ajouter(ObstacleFichier.Deguise, "Ce n'est pas un document : c'est un programme qui en a pris le nom. Ne l'ouvre pas, et ne lui rends pas son vrai nom. Jette-le, sauf si tu sais d'où il vient.");
        else if (e.Contenu is { } c && !c.Extensions.Contains(extension) && (extension.Length == 0 || Contenus.EstConnue(extension)) && c != GenreContenu.Programme)
            Ajouter(ObstacleFichier.MauvaisNom, $"{(extension.Length == 0 ? "Son nom ne dit pas ce qu'il est" : $"Son nom finit par « {extension} »")}, mais c'est {c.Genre}. Avec la bonne fin de nom, il s'ouvrira.",
                (extension.Length == 0 ? Path.GetFileName(e.Chemin) : Path.GetFileNameWithoutExtension(e.Chemin)) + c.Extensions[0]);
        else if (e.Degat is { } degat)
            Ajouter(ObstacleFichier.Abime, degat == Degat.Vide ? "Il est vide : il n'y a rien à ouvrir. Une copie interrompue ou un disque plein en laisse souvent." : "Son contenu est abîmé. L'onglet « Fichiers abîmés » cherche une bonne copie dans ta sauvegarde.");
        else if (!e.Ouvre && extension.Length > 0 && !e.Refuse)
            Ajouter(ObstacleFichier.SansLogiciel, $"Aucun logiciel de ce PC n'ouvre les fichiers « {extension} »." + (Contenus.Conseil(extension) is { Length: > 0 } conseil ? $" {conseil}" : " Demande à qui te l'a envoyé avec quoi il l'a fait, ou s'il peut l'enregistrer en PDF."));
        if (e.LectureSeule)
            Ajouter(ObstacleFichier.LectureSeule, "Il est en lecture seule : il s'ouvre, mais tes changements ne s'enregistrent pas dedans. La case se décoche dans ses Propriétés.");
        return obstacles;
    }

    // --- Les noms ---

    private static readonly HashSet<string> Reserves = new(["CON", "PRN", "AUX", "NUL", .. Enumerable.Range(1, 9).SelectMany(i => new[] { $"COM{i}", $"LPT{i}" })], StringComparer.OrdinalIgnoreCase);

    internal static Obstacle? ParLeNom(string chemin)
    {
        var nom = Path.GetFileName(Path.TrimEndingDirectorySeparator(chemin));
        if (nom.Length == 0)
            return null;
        if (nom[^1] is '.' or ' ' || Reserves.Contains(nom.Split('.')[0].TrimEnd()))
        {
            var corrige = nom.TrimEnd('.', ' ');
            corrige = corrige.Length == 0 ? "Sans nom" : Reserves.Contains(corrige.Split('.')[0].TrimEnd()) ? "_" + corrige : corrige;
            return new(ObstacleFichier.NomInterdit, chemin, nom[^1] is '.' or ' ' ? "Son nom finit par un point ou un espace : l'Explorateur dit qu'il n'existe pas, et ne sait pas le supprimer."
                : $"Windows garde le nom « {nom.Split('.')[0]} » pour lui : l'Explorateur ne sait ni l'ouvrir ni le supprimer.", corrige);
        }
        if (chemin.Length <= LongueurMaximale)
            return null;
        int trop = chemin.Length - LongueurMaximale;
        var (debut, extension) = (Path.GetFileNameWithoutExtension(nom), Path.GetExtension(nom));
        // Assez de lettres doivent rester pour qu'on le reconnaisse.
        var court = debut.Length - trop >= 12 ? debut[..(debut.Length - trop)].TrimEnd('.', ' ') + extension : null;
        return new(ObstacleFichier.TropLong, chemin, $"Son adresse compte {chemin.Length} lettres, dossiers compris, et beaucoup de logiciels s'arrêtent à {LongueurMaximale}."
            + (court is null ? " Ce sont les dossiers qui sont trop longs : raccourcis leur nom, ou déplace-le plus près du début du disque." : " Un nom plus court suffit."), court);
    }

    /// <summary>Lui donne ce nom, dans son dossier. N'écrase rien.</summary>
    /// <returns>Le nouveau chemin.</returns>
    /// <exception cref="IOException">Le nom est pris, le fichier est tenu, ou Windows refuse.</exception>
    public static string Renommer(string chemin, string nom)
    {
        if (nom.Length == 0 || nom != Path.GetFileName(nom) || nom.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new IOException("Ce nom n'est pas permis.");
        var dossier = chemin[..(Path.TrimEndingDirectorySeparator(chemin).LastIndexOf('\\') + 1)];
        var (debut, extension) = (Path.GetFileNameWithoutExtension(nom), Path.GetExtension(nom));
        var cible = Enumerable.Range(1, 99).Select(i => dossier + (i == 1 ? nom : $"{debut} ({i}){extension}")).FirstOrDefault(c => !Path.Exists(Entier(c))) ?? throw new IOException($"Aucun nom libre pour « {nom} ».");
        // En administrateur, un dossier échangé contre une jonction ferait renommer un fichier de Windows. La poignée tient le bon.
        using var poignee = CheminReel.Ouvrir(chemin, 0x10000 | 0x80);
        if (poignee.IsInvalid)
            throw new IOException("Windows refuse de le renommer : un programme le tient encore, ou il ne t'appartient pas.");
        if (CheminReel.Exige && !CheminReel.EstDirect(poignee, chemin))
            throw new IOException("Son chemin mène ailleurs : Hygie n'y touche pas en administrateur.");
        CheminReel.Renommer(poignee, Path.GetFileName(cible));
        Suivi.Noter("fichier qui résiste", "renommé");
        return cible;
    }

    // --- Avec quoi il s'ouvre ---

    internal static bool OuvertPar(string extension)
    {
        if (extension.Length < 2)
            return false;
        uint longueur = 1024;
        var programme = new StringBuilder((int)longueur);
        // « OpenWith.exe » est la question « Comment veux-tu ouvrir ce fichier ? » : personne ne s'est déclaré.
        return AssocQueryString(0x40, 2, extension, null, programme, ref longueur) == 0 && !programme.ToString().EndsWith("OpenWith.exe", StringComparison.OrdinalIgnoreCase);
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, EntryPoint = "AssocQueryStringW")]
    private static extern int AssocQueryString(uint options, int quoi, string extension, string? verbe, StringBuilder reponse, ref uint longueur);

    // --- Qui le tient ---

    /// <summary>Le gestionnaire de redémarrage de Windows, celui des installateurs, sait qui tient un fichier. Il ne sait rien des dossiers.</summary>
    public static IReadOnlyList<Teneur> Teneurs(IReadOnlyList<string> fichiers)
    {
        if (fichiers.Count == 0)
            return [];
        var cle = new StringBuilder(33);
        if (RmStartSession(out uint session, 0, cle) != 0)
            throw new IOException("Windows ne dit pas en ce moment quels programmes tiennent un fichier. Recommence dans un instant.");
        try
        {
            // Tels quels d'abord. Un seul chemin trop long fait refuser toute la liste : chacun est alors proposé à son tour.
            if (RmRegisterResources(session, (uint)fichiers.Count, [.. fichiers], 0, null, 0, null) != 0
                && fichiers.Count(f => RmRegisterResources(session, 1, [f], 0, null, 0, null) == 0) == 0)
                return [];
            var trouves = new RM_PROCESS_INFO[16];
            for (int essai = 0; essai < 5; essai++)
            {
                uint place = (uint)trouves.Length, raisons = 0;
                int code = RmGetList(session, out uint besoin, ref place, trouves, ref raisons);
                if (code == 0)
                    return trouves.Take((int)place).Where(t => t.Numero != Environment.ProcessId).Select(Lire).DistinctBy(t => t.Numero).OrderBy(t => t.Nom, StringComparer.CurrentCultureIgnoreCase).ToList();
                if (code != 234)  // ERROR_MORE_DATA : un programme de plus s'y est mis entre-temps.
                    break;
                trouves = new RM_PROCESS_INFO[besoin + 8];
            }
            return [];
        }
        finally { _ = RmEndSession(session); }
    }

    private static Teneur Lire(RM_PROCESS_INFO p)
    {
        var depuis = DateTime.FromFileTime(((long)p.Depuis.dwHighDateTime << 32) | (uint)p.Depuis.dwLowDateTime);
        var genre = p.Genre switch { 3 => GenreTeneur.Service, 4 => GenreTeneur.Explorateur, 1000 => GenreTeneur.Windows, 1 => GenreTeneur.Fenetre, _ => GenreTeneur.SansFenetre };
        return new(p.Numero, depuis, p.Nom.Length > 0 ? p.Nom : $"Programme n° {p.Numero}", genre);
    }

    /// <summary>
    /// Lui demande de se fermer, comme un clic sur sa croix : il propose d'enregistrer, et peut refuser. Rend faux s'il n'a pas
    /// de fenêtre, ou si ce numéro appartient désormais à un autre.
    /// </summary>
    public static bool DemanderDeFermer(Teneur teneur)
    {
        if (teneur.Genre is GenreTeneur.Service or GenreTeneur.Windows or GenreTeneur.Explorateur)
            return false;
        try
        {
            using var programme = Process.GetProcessById(teneur.Numero);
            return EstLeMeme(teneur, programme.StartTime) && programme.CloseMainWindow();
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }

    internal static bool EstLeMeme(Teneur teneur, DateTime lance) => (lance - teneur.Depuis).Duration() < TimeSpan.FromSeconds(1);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RM_PROCESS_INFO
    {
        public int Numero;
        public System.Runtime.InteropServices.ComTypes.FILETIME Depuis;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Nom;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Service;
        public int Genre;
        public uint Etat, Seance;
        [MarshalAs(UnmanagedType.Bool)] public bool SeRouvre;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmStartSession(out uint session, int options, StringBuilder cle);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(uint session, uint nombre, string[] fichiers, uint programmes, IntPtr[]? lesProgrammes, uint services, string[]? lesServices);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmGetList(uint session, out uint besoin, ref uint place, [In, Out] RM_PROCESS_INFO[] trouves, ref uint raisons);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmEndSession(uint session);
}

/// <param name="Genre">Avec son article : « une photo JPEG ».</param>
/// <param name="Extensions">La plus courante d'abord.</param>
public sealed record GenreContenu(string Genre, params string[] Extensions)
{
    public static GenreContenu Programme { get; } = new("un programme", ".exe", ".dll", ".scr", ".com", ".sys", ".ocx", ".cpl", ".mui");
}

/// <summary>Ce qu'un fichier contient d'après ses premiers octets, quel que soit son nom.</summary>
public static class Contenus
{
    private static readonly GenreContenu
        Jpeg = new("une photo JPEG", ".jpg", ".jpeg", ".jpe", ".jfif"), Png = new("une image PNG", ".png"), Gif = new("une image GIF", ".gif"), WebP = new("une image WebP", ".webp"),
        Heic = new("une photo HEIC, celles des iPhone", ".heic", ".heif", ".hif"), Avif = new("une image AVIF", ".avif"), Tiff = new("une image TIFF", ".tif", ".tiff", ".dng", ".nef", ".cr2", ".arw", ".orf", ".rw2", ".pef", ".srw"),
        Bmp = new("une image BMP", ".bmp", ".dib"), Pdf = new("un document PDF", ".pdf", ".ai"), Word = new("un document Word", ".docx", ".docm", ".dotx", ".dotm"), Excel = new("un classeur Excel", ".xlsx", ".xlsm", ".xltx", ".xltm", ".xlsb"),
        PowerPoint = new("une présentation PowerPoint", ".pptx", ".pptm", ".ppsx", ".ppsm", ".potx"), Odt = new("un texte LibreOffice", ".odt", ".ott"), Ods = new("un tableau LibreOffice", ".ods", ".ots"), Odp = new("une présentation LibreOffice", ".odp", ".otp"),
        Epub = new("un livre numérique EPUB", ".epub"), Rar = new("une archive RAR", ".rar", ".cbr", ".r00"), Sept = new("une archive 7-Zip", ".7z", ".cb7"), Mp4 = new("une vidéo MP4", ".mp4", ".m4v", ".m4a", ".m4b", ".mov", ".3gp", ".3g2", ".f4v", ".qt"),
        Mkv = new("une vidéo Matroska", ".mkv", ".webm", ".mka"), Avi = new("une vidéo AVI", ".avi"), Wav = new("un son WAV", ".wav"), Mp3 = new("un son MP3", ".mp3"), Flac = new("un son FLAC", ".flac"), Ogg = new("un son Ogg", ".ogg", ".oga", ".opus", ".ogv"),
        Rtf = new("un texte RTF", ".rtf", ".doc");

    /// <summary>Un ZIP sert d'enveloppe à trop de formats pour qu'on corrige son nom : il ne se dit que pour un fichier sans extension.</summary>
    private static readonly GenreContenu[] Tous = [Jpeg, Png, Gif, WebP, Heic, Avif, Tiff, Bmp, Pdf, Word, Excel, PowerPoint, Odt, Ods, Odp, Epub, Rar, Sept, Mp4, Mkv, Avi, Wav, Mp3, Flac, Ogg, Rtf];

    private static readonly HashSet<string> Connues = new(Tous.SelectMany(g => g.Extensions).Except([".ai", ".r00"]), StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Documents = new(Connues.Concat([".xls", ".ppt", ".txt", ".csv", ".htm", ".html", ".eml", ".msg", ".zip", ".pps", ".pub", ".ics", ".vcf"]), StringComparer.OrdinalIgnoreCase);

    /// <summary>Vrai si l'on sait à quoi ressemble le contenu de cette extension : on peut alors dire que le nom ment.</summary>
    public static bool EstConnue(string extension) => Connues.Contains(extension);

    public static bool EstUnDocument(string extension) => Documents.Contains(extension);

    public static GenreContenu? Lire(string fichier)
    {
        using var flux = new FileStream(fichier, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
        var debut = new byte[512];
        var lus = debut.AsSpan(0, flux.ReadAtLeast(debut, debut.Length, throwOnEndOfStream: false));
        if (!lus.StartsWith("PK\x03\x04"u8))
            return Reconnaitre(lus);
        flux.Position = 0;
        return DansLArchive(flux);
    }

    internal static GenreContenu? Reconnaitre(ReadOnlySpan<byte> d)
    {
        if (d.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])) return Jpeg;
        if (d.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A])) return Png;
        if (d.StartsWith("GIF87a"u8) || d.StartsWith("GIF89a"u8)) return Gif;
        if (d.StartsWith("%PDF-"u8)) return Pdf;
        if (d.StartsWith("Rar!\x1A\x07"u8)) return Rar;
        if (d.StartsWith((ReadOnlySpan<byte>)[0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C])) return Sept;
        if (d.StartsWith("{\\rtf"u8)) return Rtf;
        if (d.StartsWith("fLaC"u8)) return Flac;
        if (d.StartsWith("OggS"u8)) return Ogg;
        if (d.StartsWith("ID3"u8)) return Mp3;
        if (d.StartsWith((ReadOnlySpan<byte>)[0x1A, 0x45, 0xDF, 0xA3])) return Mkv;
        if (d.StartsWith("II*\0"u8) || d.StartsWith("MM\0*"u8)) return Tiff;
        // « BM » seul commence bien des textes : la taille écrite juste après, et le reste à zéro, le confirment.
        if (d.Length > 14 && d.StartsWith("BM"u8) && d[6..10].IndexOfAnyExcept((byte)0) < 0) return Bmp;
        if (d.Length >= 12 && d.StartsWith("RIFF"u8))
            return d[8..12].SequenceEqual("WEBP"u8) ? WebP : d[8..12].SequenceEqual("WAVE"u8) ? Wav : d[8..12].SequenceEqual("AVI "u8) ? Avi : null;
        if (d.Length >= 12 && d[4..8].SequenceEqual("ftyp"u8))
            return d[8..12].SequenceEqual("avif"u8) || d[8..12].SequenceEqual("avis"u8) ? Avif
                : d[8..12].SequenceEqual("heic"u8) || d[8..12].SequenceEqual("heix"u8) || d[8..12].SequenceEqual("mif1"u8) || d[8..12].SequenceEqual("heim"u8) || d[8..12].SequenceEqual("hevc"u8) || d[8..12].SequenceEqual("msf1"u8) ? Heic : Mp4;
        return EstUnProgramme(d) ? GenreContenu.Programme : null;
    }

    /// <summary>« MZ », puis l'adresse de l'en-tête des programmes d'aujourd'hui. Un texte qui commence par ces deux lettres n'en a pas.</summary>
    private static bool EstUnProgramme(ReadOnlySpan<byte> d) => d.Length >= 64 && d.StartsWith("MZ"u8) && BitConverter.ToInt32(d[60..64]) is var pe and >= 64 && (pe + 4 > d.Length || d[pe..(pe + 2)].SequenceEqual("PE"u8));

    private static GenreContenu? DansLArchive(Stream flux)
    {
        try
        {
            using var archive = new System.IO.Compression.ZipArchive(flux, System.IO.Compression.ZipArchiveMode.Read, leaveOpen: true);
            bool A(string debut) => archive.Entries.Any(e => e.FullName.StartsWith(debut, StringComparison.OrdinalIgnoreCase));
            if (archive.GetEntry("[Content_Types].xml") is not null)
                return A("word/") ? Word : A("xl/") ? Excel : A("ppt/") ? PowerPoint : null;
            if (archive.GetEntry("mimetype") is not { Length: < 200 } genre)
                return null;
            using var lecteur = new StreamReader(genre.Open());
            var dit = lecteur.ReadToEnd();
            return dit.StartsWith("application/epub", StringComparison.Ordinal) ? Epub : dit.Contains("opendocument.text", StringComparison.Ordinal) ? Odt : dit.Contains("opendocument.spreadsheet", StringComparison.Ordinal) ? Ods
                : dit.Contains("opendocument.presentation", StringComparison.Ordinal) ? Odp : null;
        }
        catch (Exception e) when (e is InvalidDataException or NotSupportedException) { return null; }
    }

    /// <summary>Avec quoi s'ouvrent les fichiers que l'on reçoit le plus sans savoir quoi en faire ; vide si on ne sait pas.</summary>
    public static string Conseil(string extension) => extension.ToLowerInvariant() switch
    {
        ".heic" or ".heif" => "Ce sont les photos des iPhone : l'extension « HEIF Image Extensions » du Microsoft Store, gratuite, les ouvre.",
        ".pages" or ".numbers" or ".key" => "Il vient d'un Mac ou d'un iPad. Il s'ouvre sur icloud.com, ou demande une version PDF.",
        ".odt" or ".ods" or ".odp" => "LibreOffice, gratuit, les ouvre ; Word et Excel aussi.",
        ".docx" or ".doc" or ".xlsx" or ".xls" or ".pptx" or ".ppt" => "LibreOffice, gratuit, les ouvre si tu n'as pas Office.",
        ".7z" or ".rar" => "Windows 11 à jour les ouvre dans l'Explorateur ; 7-Zip, gratuit, aussi.",
        ".epub" => "C'est un livre numérique : Calibre ou Thorium Reader, gratuits, l'ouvrent.",
        ".psd" => "C'est une image Photoshop : GIMP ou Photopea, gratuits, l'ouvrent.",
        ".dwg" or ".dxf" => "C'est un plan : DWG TrueView, gratuit, chez Autodesk.",
        ".msg" => "C'est un courriel enregistré depuis Outlook.",
        ".p7m" or ".p7s" => "C'est un document signé ou chiffré : le logiciel de courriel de qui te l'a envoyé sait le relire.",
        ".torrent" => "Il ne contient pas ce qu'il annonce : il dit seulement où le télécharger.",
        ".crdownload" or ".part" or ".partial" => "C'est un téléchargement pas fini : relance-le depuis le navigateur.",
        _ => "",
    };
}
