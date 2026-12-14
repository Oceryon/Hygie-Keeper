using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using NettoyeurPC.Coeur.Nettoyage;

namespace NettoyeurPC.Coeur.Confidentialite;

public sealed record BilanBroyage(int Broyes, int Echecs, long Octets);

/// <summary>
/// Destruction de fichiers : contenu écrasé par des données aléatoires, nom remplacé, puis suppression.
/// Efficace sur un disque dur. Sur un SSD, le contrôleur écrit ailleurs (répartition de l'usure) et
/// l'ancien contenu peut survivre dans des cellules inaccessibles : là, seul le chiffrement intégral
/// du disque (BitLocker) protège vraiment. L'interface le dit.
/// </summary>
public static class Broyeur
{
    private const int TailleBloc = 1 << 20;

    public static BilanBroyage Broyer(IEnumerable<string> chemins, IProgress<string>? progression, CancellationToken jeton)
    {
        int broyes = 0, echecs = 0;
        long octets = 0;
        foreach (var chemin in chemins)
        {
            if (!EstAutorise(chemin))
                throw new InvalidOperationException($"Broyage refusé pour {chemin} : dossier système ou dossier personnel racine.");

            var fichiers = File.Exists(chemin)
                ? [new FileInfo(chemin)]
                : ExplorateurFichiers.Fichiers(new DirectoryInfo(chemin), "*", true, jeton).ToList();
            foreach (var fichier in fichiers)
            {
                jeton.ThrowIfCancellationRequested();
                progression?.Report(fichier.FullName);
                long taille = fichier.Length;
                if (BroyerFichier(fichier.FullName))
                {
                    broyes++;
                    octets += taille;
                }
                else
                    echecs++;
            }
            if (Directory.Exists(chemin))
                SupprimerArborescenceVide(new DirectoryInfo(chemin));
        }
        return new BilanBroyage(broyes, echecs, octets);
    }

    internal static bool BroyerFichier(string chemin)
    {
        try
        {
            Ecraser(chemin);
            var dossier = Path.GetDirectoryName(chemin)!;
            var anonyme = Path.Combine(dossier, Convert.ToHexString(RandomNumberGenerator.GetBytes(8)));
            File.Move(chemin, anonyme);
            File.Delete(anonyme);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Remplace tout le contenu par des octets aléatoires et force l'écriture sur le disque.</summary>
    internal static void Ecraser(string chemin)
    {
        var info = new FileInfo(chemin);
        if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Lien ou fichier en nuage : refusé.");
        if (info.IsReadOnly)
            info.IsReadOnly = false;
        using var flux = new FileStream(chemin, FileMode.Open, FileAccess.Write, FileShare.None, TailleBloc, FileOptions.WriteThrough);
        var bloc = new byte[TailleBloc];
        for (long reste = flux.Length; reste > 0; reste -= TailleBloc)
        {
            int n = (int)Math.Min(reste, TailleBloc);
            RandomNumberGenerator.Fill(bloc.AsSpan(0, n));
            flux.Write(bloc, 0, n);
        }
        flux.Flush(flushToDisk: true);
    }

    private static void SupprimerArborescenceVide(DirectoryInfo racine)
    {
        if ((racine.Attributes & FileAttributes.ReparsePoint) != 0)
            return;
        foreach (var sous in racine.GetDirectories())
            SupprimerArborescenceVide(sous);
        try { racine.Delete(recursive: false); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>Jamais une racine de lecteur, Windows, Program Files, ProgramData ou un dossier personnel racine.</summary>
    public static bool EstAutorise(string chemin)
    {
        var complet = Path.TrimEndingDirectorySeparator(Path.GetFullPath(chemin));
        if (string.Equals(Path.TrimEndingDirectorySeparator(Path.GetPathRoot(complet) ?? ""), complet, StringComparison.OrdinalIgnoreCase))
            return false;
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (complet.Equals(windows, StringComparison.OrdinalIgnoreCase)
            || complet.StartsWith(windows + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            return false;
        Environment.SpecialFolder[] proteges =
        [
            Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonApplicationData,
            Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.Desktop, Environment.SpecialFolder.MyDocuments,
            Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.MyVideos,
            Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData,
        ];
        var telechargements = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        return !proteges.Select(Environment.GetFolderPath).Append(telechargements)
            .Where(p => p.Length > 0)
            .Any(p => string.Equals(Path.TrimEndingDirectorySeparator(p), complet, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>Nature du disque qui porte un chemin.</summary>
public static class Disques
{
    /// <summary>
    /// Vrai pour un SSD (pas de pénalité de recherche), faux pour un disque dur, nul si Windows ne le dit
    /// pas. Interroge le volume sans droits particuliers.
    /// </summary>
    public static bool? EstSsd(string chemin)
    {
        var racine = Path.GetPathRoot(Path.GetFullPath(chemin));
        if (racine is not { Length: >= 2 } || racine[1] != ':')
            return null;
        using var volume = CreateFile($@"\\.\{racine[..2]}", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (volume.IsInvalid)
            return null;
        var requete = new STORAGE_PROPERTY_QUERY { PropertyId = 7, QueryType = 0 };
        if (!DeviceIoControl(volume, 0x2D1400, ref requete, Marshal.SizeOf<STORAGE_PROPERTY_QUERY>(),
                out DEVICE_SEEK_PENALTY_DESCRIPTOR resultat, Marshal.SizeOf<DEVICE_SEEK_PENALTY_DESCRIPTOR>(), out _, IntPtr.Zero))
            return null;
        return !resultat.IncursSeekPenalty;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct STORAGE_PROPERTY_QUERY
    {
        public int PropertyId;
        public int QueryType;
        public byte AdditionalParameters;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DEVICE_SEEK_PENALTY_DESCRIPTOR
    {
        public int Version;
        public int Size;
        [MarshalAs(UnmanagedType.U1)] public bool IncursSeekPenalty;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, ref STORAGE_PROPERTY_QUERY input, int inputSize,
        out DEVICE_SEEK_PENALTY_DESCRIPTOR output, int outputSize, out int returned, IntPtr overlapped);
}
