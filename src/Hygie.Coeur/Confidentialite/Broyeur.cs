using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Confidentialite;

/// <param name="Partages">Laissés intacts : leur contenu porte d'autres noms (liens physiques), que l'écrasement détruirait.</param>
public sealed record BilanBroyage(int Broyes, int Echecs, long Octets, int Partages = 0);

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
        // Un fichier broyé ne doit laisser son nom nulle part, même si l'on change de page pendant le broyage.
        using var silence = Suivi.Taire();
        int broyes = 0, echecs = 0, partages = 0;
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
                if (IdentiteFichier.Lire(fichier.FullName) is { Noms: > 1 })
                {
                    partages++;
                    continue;
                }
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
        Suivi.Noter("broyeur", $"{broyes} broyés, {echecs} échecs, {partages} laissés intacts");
        return new BilanBroyage(broyes, echecs, octets, partages);
    }

    internal static bool BroyerFichier(string chemin)
    {
        try
        {
            // Une seule poignée du début à la fin : impossible d'échanger le fichier entre l'écrasement et la suppression.
            using var flux = Ecraser(chemin);
            CheminReel.Renommer(flux.SafeFileHandle, Convert.ToHexString(RandomNumberGenerator.GetBytes(8)));
            return CheminReel.EffacerOuvert(flux.SafeFileHandle);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Remplace tout le contenu par des octets aléatoires, force l'écriture sur le disque, et rend le fichier encore ouvert.</summary>
    internal static FileStream Ecraser(string chemin)
    {
        const uint Ecrire = 0x40000000, Effacer = 0x10000, LireAttributs = 0x80;
        var info = new FileInfo(chemin);
        if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Lien ou fichier en nuage : refusé.");
        if (info.IsReadOnly && (!CheminReel.Exige || CheminReel.EstDirect(chemin)))
            info.IsReadOnly = false;
        var poignee = CheminReel.Ouvrir(chemin, Ecrire | Effacer | LireAttributs, partage: 0);
        if (poignee.IsInvalid)
            throw new IOException("Fichier occupé ou refusé.");
        // Écraser ne se rattrape pas : vérifié avec ou sans droits d'administrateur.
        if (!CheminReel.EstDirect(poignee, chemin) || IdentiteFichier.Lire(poignee) is not { Noms: 1 })
        {
            poignee.Dispose();
            throw new IOException("Ce chemin mène ailleurs : refusé.");
        }
        var flux = new FileStream(poignee, FileAccess.Write, TailleBloc);
        try
        {
            var bloc = new byte[TailleBloc];
            for (long reste = flux.Length; reste > 0; reste -= TailleBloc)
            {
                int n = (int)Math.Min(reste, TailleBloc);
                RandomNumberGenerator.Fill(bloc.AsSpan(0, n));
                flux.Write(bloc, 0, n);
            }
            flux.Flush(flushToDisk: true);
            return flux;
        }
        catch
        {
            flux.Dispose();
            throw;
        }
    }

    private static void SupprimerArborescenceVide(DirectoryInfo racine)
    {
        if ((racine.Attributes & FileAttributes.ReparsePoint) != 0)
            return;
        try
        {
            foreach (var sous in racine.GetDirectories())
                SupprimerArborescenceVide(sous);
            CheminReel.Supprimer(racine.FullName, dossier: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Dossier refusé ou encore occupé : il reste, et les suivants sont traités quand même.
        }
    }

    /// <summary>
    /// Jamais une racine de lecteur, Windows, Program Files, ProgramData ou un dossier personnel racine, ni
    /// un dossier qui en contient un (C:\Users, AppData).
    /// </summary>
    public static bool EstAutorise(string chemin)
    {
        var complet = Path.GetFullPath(chemin);
        return !Chemins.EstDans(complet, Environment.GetFolderPath(Environment.SpecialFolder.Windows)) && !Chemins.EmporteUnProtege(complet);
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
