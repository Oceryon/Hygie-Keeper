using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Developpement;

/// <summary>Le disque d'un Linux (WSL) ou de Docker, un seul fichier pour Windows.</summary>
/// <param name="RendSeul">Il rend déjà la place libérée, sans qu'on s'en occupe (disque « clairsemé »).</param>
public sealed record DisqueVirtuel(string Nom, string Fichier, long Taille, bool RendSeul, bool Sert);

/// <summary>
/// Ces disques grossissent quand on y écrit et ne rapetissent pas quand on y efface. Windows sait les resserrer, à
/// condition que rien ne s'en serve ; les fichiers qu'ils contiennent ne changent pas.
/// </summary>
public static class DisquesVirtuels
{
    public static IReadOnlyList<DisqueVirtuel> Lister()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Distributions(Registry.CurrentUser).Concat(new[] { @"Docker\wsl\disk\docker_data.vhdx", @"Docker\wsl\data\ext4.vhdx", @"Docker\wsl\main\ext4.vhdx" }
                .Select(f => ("Docker", Path.Combine(local, f))))
            .DistinctBy(d => d.Item2, StringComparer.OrdinalIgnoreCase).Select(d => Lire(d.Item1, d.Item2)).OfType<DisqueVirtuel>().OrderByDescending(d => d.Taille).ToList();
    }

    internal static IReadOnlyList<(string Nom, string Fichier)> Distributions(RegistryKey utilisateur, string chemin = @"Software\Microsoft\Windows\CurrentVersion\Lxss")
    {
        using var racine = utilisateur.OpenSubKey(chemin);
        var trouvees = new List<(string, string)>();
        foreach (var nom in racine?.GetSubKeyNames() ?? [])
        {
            using var cle = racine!.OpenSubKey(nom);
            if (cle?.GetValue("DistributionName") is not string distribution || cle.GetValue("BasePath") is not string dossier)
                continue;
            if (dossier.StartsWith(@"\\?\", StringComparison.Ordinal))
                dossier = dossier[4..];
            if (Path.IsPathFullyQualified(dossier) && !dossier.StartsWith(@"\\", StringComparison.Ordinal))
                trouvees.Add((distribution.StartsWith("docker-desktop", StringComparison.OrdinalIgnoreCase) ? "Docker" : distribution,
                    Path.Combine(dossier, cle.GetValue("VhdFileName") as string is { Length: > 0 } f ? f : "ext4.vhdx")));
        }
        return trouvees;
    }

    internal static DisqueVirtuel? Lire(string nom, string fichier)
    {
        var infos = new FileInfo(fichier);
        if (!infos.Exists)
            return null;
        bool clairseme = infos.Attributes.HasFlag(FileAttributes.SparseFile);
        return new(nom, fichier, TailleSurDisque(infos), clairseme, Sert(fichier));
    }

    private static long TailleSurDisque(FileInfo fichier)
    {
        uint bas = GetCompressedFileSize(fichier.FullName, out uint haut);
        return bas == uint.MaxValue && Marshal.GetLastWin32Error() != 0 ? fichier.Length : (long)haut << 32 | bas;
    }

    private static bool Sert(string fichier)
    {
        try
        {
            using var _ = new FileStream(fichier, FileMode.Open, FileAccess.Read, FileShare.None);
            return false;
        }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return false; }
    }

    /// <summary>Resserre le disque et rend les octets gagnés. S'interrompt sans dommage : Windows tient un journal de ce qu'il déplace.</summary>
    /// <param name="avance">De 0 à 1.</param>
    /// <exception cref="IOException">Le disque sert, ou Windows refuse.</exception>
    public static async Task<long> ResserrerAsync(string fichier, IProgress<double>? avance, CancellationToken jeton)
    {
        // En administrateur, le chemin vient de l'utilisateur : il ne doit mener que là où il le dit.
        if (CheminReel.Exige && !CheminReel.EstDirect(fichier))
            throw new IOException($"{fichier} mène ailleurs (jonction ou lien) : Hygie n'y touche pas en administrateur.");
        long avant = TailleSurDisque(new FileInfo(fichier));
        var genre = new VIRTUAL_STORAGE_TYPE { Appareil = 3, Auteur = new Guid("EC984AEC-A0F9-47e9-901F-71415A66345B") };
        Verifier(OpenVirtualDisk(ref genre, fichier, AccesEntretien, 0, IntPtr.Zero, out var disque));
        using (disque)
        using (var fini = new ManualResetEvent(false))
        {
            var suivi = Marshal.AllocHGlobal(Marshal.SizeOf<NativeOverlapped>());
            try
            {
                Marshal.StructureToPtr(new NativeOverlapped { EventHandle = fini.SafeWaitHandle.DangerousGetHandle() }, suivi, false);
                int code = CompactVirtualDisk(disque, 0, IntPtr.Zero, suivi);
                if (code != EnCours)
                    Verifier(code);
                else
                {
                    VIRTUAL_DISK_PROGRESS etat;
                    bool arrete = false;
                    // Windows écrit dans « suivi » jusqu'au bout : on attend sa réponse même après un arrêt.
                    while (Verifier(GetVirtualDiskOperationProgress(disque, suivi, out etat)) && etat.Etat == EnCours)
                    {
                        if (jeton.IsCancellationRequested && !arrete)
                            arrete = CancelIoEx(disque, suivi);
                        else if (!arrete && etat.Total > 0)
                            avance?.Report((double)etat.Fait / etat.Total);
                        await Task.Delay(150, CancellationToken.None);
                    }
                    jeton.ThrowIfCancellationRequested();
                    Verifier((int)etat.Etat);
                }
            }
            finally { Marshal.FreeHGlobal(suivi); }
        }
        return Math.Max(0, avant - TailleSurDisque(new FileInfo(fichier)));
    }

    private const uint AccesEntretien = 0x00200000;  // VIRTUAL_DISK_ACCESS_METAOPS
    private const int EnCours = 997, Partage = 32, Verrou = 33;

    private static bool Verifier(int code) => code switch
    {
        0 => true,
        Partage or Verrou => throw new IOException("Ce disque sert encore. Ferme Docker et les fenêtres de Linux, puis arrête Linux avec « wsl --shutdown »."),
        _ => throw new IOException(new Win32Exception(code).Message),
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct VIRTUAL_STORAGE_TYPE
    {
        public uint Appareil;
        public Guid Auteur;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct VIRTUAL_DISK_PROGRESS
    {
        public uint Etat;
        public ulong Fait;
        public ulong Total;
    }

    [DllImport("virtdisk.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int OpenVirtualDisk(ref VIRTUAL_STORAGE_TYPE genre, string chemin, uint acces, uint options, IntPtr parametres, out SafeFileHandle disque);

    [DllImport("virtdisk.dll", ExactSpelling = true)]
    private static extern int CompactVirtualDisk(SafeFileHandle disque, uint options, IntPtr parametres, IntPtr suivi);

    [DllImport("virtdisk.dll", ExactSpelling = true)]
    private static extern int GetVirtualDiskOperationProgress(SafeFileHandle disque, IntPtr suivi, out VIRTUAL_DISK_PROGRESS etat);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CancelIoEx(SafeFileHandle fichier, IntPtr suivi);

    [DllImport("kernel32.dll", EntryPoint = "GetCompressedFileSizeW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetCompressedFileSize(string chemin, out uint haut);
}
