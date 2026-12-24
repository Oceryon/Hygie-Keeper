using System.IO.Compression;
using System.Runtime.InteropServices;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Systeme;
using Microsoft.Win32.SafeHandles;

namespace Hygie.Coeur.Espace;

/// <param name="Taille">Ce que les fichiers contiennent.</param>
/// <param name="SurDisque">Ce qu'ils occupent : moins, une fois compressés.</param>
/// <param name="Gain">Ce que compresser le reste rendrait, d'après un échantillon ; nul s'il n'a pas été estimé.</param>
public sealed record ACompresser(string Nom, string Dossier, long Taille, long SurDisque, int Fichiers, long? Gain = null)
{
    public long DejaGagne => Math.Max(0, Taille - SurDisque);
    public bool EstCompresse => DejaGagne > Math.Max(Taille / 50, 10L << 20);
}

/// <param name="Laisses">Ouverts par un programme, ou refusés par Windows.</param>
public sealed record BilanCompression(int Faits, int Laisses, long Gagne, bool Refuse);

/// <summary>
/// La compression des programmes de Windows (celle de « compact /exe ») : les fichiers restent à leur place, se lisent
/// comme avant, et occupent moins. Windows les décompresse en mémoire à la lecture ; un fichier réécrit, par une mise à
/// jour du jeu, redevient ordinaire. Rien n'est supprimé, et tout se défait.
/// </summary>
public static class Compression
{
    public const string Page = "Espace disque › Sans rien jeter";
    public const long Minimum = 500L << 20;

    /// <summary>En dessous, le temps passé n'en vaut pas la peine.</summary>
    public const long GainUtile = 200L << 20;

    /// <summary>Sous deux blocs du disque, il n'y a rien à gagner.</summary>
    private const int Petit = 8192;
    private const long Marge = 2L << 30;

    /// <summary>Déjà compressés à leur façon : les relire ne ferait que chauffer le processeur.</summary>
    private static readonly HashSet<string> DejaSerres = new(StringComparer.OrdinalIgnoreCase)
    {
        ".7z", ".zip", ".rar", ".gz", ".xz", ".zst", ".cab", ".msi", ".msix", ".appx", ".jpg", ".jpeg", ".png", ".webp", ".heic", ".avif", ".gif",
        ".mp3", ".ogg", ".opus", ".m4a", ".aac", ".flac", ".wem", ".mp4", ".mkv", ".webm", ".avi", ".mov", ".bik", ".bk2", ".docx", ".xlsx", ".pptx", ".jar", ".woff2",
    };

    /// <summary>Les logiciels et les jeux installés qui pèsent assez lourd, du plus gros au plus petit.</summary>
    public static IReadOnlyList<ACompresser> Lister(IProgress<string>? avance, CancellationToken jeton)
    {
        var dossiers = new List<(string Nom, string Dossier)>();
        foreach (var p in new InventaireProgrammes(SourcesProgrammes.Systeme()).ListerTout().OrderBy(p => p.DossierInstallation?.Length ?? 0))
            if (p.DossierInstallation is { Length: > 0 } brut && Complet(brut) is { } d && Refus(d) is null && !dossiers.Any(x => Chemins.EstDans(d, x.Dossier)))
                dossiers.Add((p.Nom, d));
        var trouves = new List<ACompresser>();
        foreach (var (nom, dossier) in dossiers)
        {
            jeton.ThrowIfCancellationRequested();
            avance?.Report(nom);
            if (Peser(nom, dossier, jeton) is { } p && p.Taille >= Minimum)
                trouves.Add(p);
        }
        return trouves.OrderByDescending(t => t.Gain + t.DejaGagne).ToList();
    }

    private static string? Complet(string dossier)
    {
        try { return Path.IsPathFullyQualified(dossier) && Directory.Exists(dossier) ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(dossier)) : null; }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException) { return null; }
    }

    /// <summary>Pourquoi ce dossier ne se compresse pas ; nul s'il peut l'être.</summary>
    public static string? Refus(string dossier)
    {
        if (!Path.IsPathFullyQualified(dossier) || !Directory.Exists(dossier))
            return "Ce dossier est introuvable.";
        if (dossier.StartsWith(@"\\", StringComparison.Ordinal))
            return "Un dossier du réseau ne se compresse pas d'ici.";
        if (Chemins.EstDans(dossier, Environment.GetFolderPath(Environment.SpecialFolder.Windows)))
            return "Windows se compresse lui-même quand il en a besoin : Hygie n'y touche pas.";
        if (Chemins.EmporteUnProtege(dossier))
            return "Ce dossier en contient trop d'autres : choisis celui d'un jeu ou d'un logiciel.";
        if (Chemins.EstDans(AppContext.BaseDirectory, dossier))
            return "C'est le dossier d'Hygie, qui tourne en ce moment.";
        if ((new DirectoryInfo(dossier).Attributes & FileAttributes.ReparsePoint) != 0)
            return "Ce dossier est un lien : choisis celui où il mène.";
        try { return new DriveInfo(Path.GetPathRoot(dossier)!).DriveFormat == "NTFS" ? null : "Ce disque n'est pas au format NTFS, le seul que Windows sait compresser ainsi."; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return "Ce disque ne répond pas."; }
    }

    private static IEnumerable<FileInfo> Fichiers(string dossier, CancellationToken jeton) =>
        ExplorateurFichiers.Fichiers(new DirectoryInfo(dossier), "*", recursif: true, jeton);

    private static bool SePresse(FileInfo f) => f.Length > Petit && !DejaSerres.Contains(f.Extension)
        && (f.Attributes & (FileAttributes.Compressed | FileAttributes.Encrypted | FileAttributes.SparseFile | FileAttributes.System | FileAttributes.Offline)) == 0 && !Sauvegarde.CopieSauvegarde.EstEnLigne(f);

    /// <summary>Sa taille, ce qu'il occupe, et ce que le compresser rendrait.</summary>
    public static ACompresser Peser(string nom, string dossier, CancellationToken jeton)
    {
        var restants = new List<FileInfo>();
        return Mesurer(nom, dossier, jeton, restants) with { Gain = Estimer(restants, jeton) };
    }

    /// <param name="restants">Reçoit les fichiers qui peuvent encore se compresser.</param>
    internal static ACompresser Mesurer(string nom, string dossier, CancellationToken jeton, List<FileInfo>? restants = null)
    {
        long taille = 0, disque = 0;
        int nombre = 0;
        foreach (var f in Fichiers(dossier, jeton))
        {
            taille += f.Length;
            long occupe = Occupe(f.FullName) ?? f.Length;
            disque += Math.Min(f.Length, occupe);
            if (occupe >= f.Length && SePresse(f))
                restants?.Add(f);
            nombre++;
        }
        return new(nom, dossier, taille, disque, nombre);
    }

    private static long? Occupe(string fichier)
    {
        uint bas = GetCompressedFileSize(fichier, out uint haut);
        return bas == uint.MaxValue && Marshal.GetLastWin32Error() != 0 ? null : (long)haut << 32 | bas;
    }

    /// <summary>
    /// Deux cents morceaux pris à intervalles réguliers dans tout ce qui reste à compresser, serrés pour de faux : assez
    /// pour dire « environ », en une seconde plutôt qu'en dix minutes.
    /// </summary>
    private static long Estimer(List<FileInfo> fichiers, CancellationToken jeton, int morceaux = 200)
    {
        const int Bloc = 16384;
        long total = fichiers.Sum(f => f.Length);
        if (total == 0)
            return 0;
        var tampon = new byte[Bloc];
        long lu = 0, serre = 0, debut = 0;
        double pas = (double)total / morceaux, vise = pas / 2;
        foreach (var f in fichiers)
        {
            jeton.ThrowIfCancellationRequested();
            try
            {
                if (vise < debut + f.Length)
                {
                    using var flux = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
                    for (; vise < debut + f.Length; vise += pas)
                    {
                        flux.Position = (long)(vise - debut) / Bloc * Bloc;
                        int n = flux.ReadAtLeast(tampon, Bloc, throwOnEndOfStream: false);
                        using var sortie = new MemoryStream();
                        using (var presse = new DeflateStream(sortie, CompressionLevel.Fastest, leaveOpen: true))
                            presse.Write(tampon, 0, n);
                        (lu, serre) = (lu + n, serre + Math.Min(n, sortie.Length));
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            debut += f.Length;
            while (vise < debut)
                vise += pas;
        }
        return lu == 0 ? 0 : (long)(total * (1 - (double)serre / lu));
    }

    public static BilanCompression Compresser(string dossier, IProgress<double>? avance, CancellationToken jeton)
    {
        Exiger(dossier);
        return Traiter(dossier, f => SePresse(f) && (Occupe(f.FullName) is not { } o || o >= f.Length), Serrer, avance, jeton);
    }

    /// <summary>Rend les fichiers à leur état ordinaire.</summary>
    /// <exception cref="IOException">Le disque n'a pas la place de les reprendre.</exception>
    public static BilanCompression Defaire(string dossier, IProgress<double>? avance, CancellationToken jeton)
    {
        Exiger(dossier);
        var mesure = Mesurer("", dossier, jeton);
        if (new DriveInfo(Path.GetPathRoot(dossier)!).AvailableFreeSpace is var libre && mesure.DejaGagne + Marge > libre)
            throw new IOException($"Il faudrait {FormatTaille.Texte(mesure.DejaGagne)} de plus, et le disque n'a que {FormatTaille.Texte(libre)} de libres.");
        return Traiter(dossier, f => Occupe(f.FullName) is { } o && o < f.Length, Desserrer, avance, jeton);
    }

    private static void Exiger(string dossier)
    {
        if (Refus(dossier) is { } refus)
            throw new IOException(refus);
    }

    private static BilanCompression Traiter(string dossier, Func<FileInfo, bool> choisir, Func<SafeFileHandle, Issue> agir, IProgress<double>? avance, CancellationToken jeton)
    {
        var fichiers = Fichiers(dossier, jeton).Where(choisir).ToList();
        long total = Math.Max(1, fichiers.Sum(f => f.Length)), vus = 0, gagne = 0;
        int faits = 0, laisses = 0, refuses = 0;
        // La moitié du processeur : le PC doit rester utilisable pendant les longues minutes d'un gros jeu.
        Parallel.ForEach(fichiers, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2), CancellationToken = jeton }, f =>
        {
            try
            {
                long avant = Occupe(f.FullName) ?? f.Length;
                Issue issue;
                using (var poignee = File.OpenHandle(f.FullName, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                {
                    if (CheminReel.Exige && !CheminReel.EstDirect(poignee, f.FullName))
                        throw new IOException($"{f.FullName} mène ailleurs.");
                    issue = agir(poignee);
                }
                if (issue == Issue.Fait)
                {
                    Interlocked.Increment(ref faits);
                    Interlocked.Add(ref gagne, avant - (Occupe(f.FullName) ?? avant));
                }
                else if (issue != Issue.Rien)
                {
                    Interlocked.Increment(ref laisses);
                    if (issue == Issue.Refuse)
                        Interlocked.Increment(ref refuses);
                }
            }
            catch (UnauthorizedAccessException) { Interlocked.Increment(ref laisses); Interlocked.Increment(ref refuses); }
            catch (IOException) { Interlocked.Increment(ref laisses); }
            avance?.Report((double)Interlocked.Add(ref vus, f.Length) / total);
        });
        Suivi.Noter("compression", $"{faits} fichiers, {laisses} laissés, {gagne} octets");
        return new(faits, laisses, gagne, refuses > 0 && refuses == laisses);
    }

    // --- Windows ---

    /// <summary>« Rien » : ce fichier n'y gagnait pas, ou n'était pas compressé.</summary>
    private enum Issue { Fait, Rien, Refuse, Laisse }

    private const int AccesRefuse = 5;

    private static Issue Serrer(SafeFileHandle fichier)
    {
        const uint ParFichier = 2, Xpress16K = 3, PasDeGain = 0x80070158, Refuse = 0x80070000 | AccesRefuse;
        var info = new InfoCompression { Algorithme = Xpress16K };
        uint code = unchecked((uint)WofSetFileDataLocation(fichier, ParFichier, ref info, (uint)Marshal.SizeOf<InfoCompression>()));
        return code switch { 0 => Issue.Fait, PasDeGain => Issue.Rien, Refuse => Issue.Refuse, _ => Issue.Laisse };
    }

    private static Issue Desserrer(SafeFileHandle fichier)
    {
        const uint RetirerLeSupport = 0x90314;
        const int PasCompresse = 342;
        return DeviceIoControl(fichier, RetirerLeSupport, IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero) ? Issue.Fait
            : Marshal.GetLastPInvokeError() switch { PasCompresse => Issue.Rien, AccesRefuse => Issue.Refuse, _ => Issue.Laisse };
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct InfoCompression
    {
        public uint Algorithme, Drapeaux;
    }

    [DllImport("WofUtil.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int WofSetFileDataLocation(SafeFileHandle fichier, uint fournisseur, ref InfoCompression info, uint taille);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool DeviceIoControl(SafeFileHandle fichier, uint code, IntPtr entree, int tailleEntree, IntPtr sortie, int tailleSortie, out int rendu, IntPtr attente);

    [DllImport("kernel32.dll", EntryPoint = "GetCompressedFileSizeW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetCompressedFileSize(string chemin, out uint haut);
}
