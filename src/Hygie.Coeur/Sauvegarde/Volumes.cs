using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Sauvegarde;

/// <summary>Un lecteur où sauvegarder.</summary>
/// <param name="Volume">Identifiant du volume, qui ne change pas quand Windows lui donne une autre lettre.</param>
/// <param name="Disque">Numéro du disque physique ; nul si Windows ne le dit pas.</param>
public sealed record Lecteur(string Racine, string Nom, string Volume, long Libre, long Total, bool Externe, int? Disque)
{
    public string Lettre => Racine[..2];

    public override string ToString() => $"{Lettre} {Nom}".TrimEnd() + $", {FormatTaille.Texte(Libre)} libres sur {FormatTaille.Texte(Total)}" + (Externe ? " (disque externe)" : "");
}

/// <summary>
/// Les volumes de ce PC. Un disque externe ne garde pas sa lettre d'un branchement à l'autre : il se reconnaît à
/// l'identifiant que Windows écrit sur le volume.
/// </summary>
public static class Volumes
{
    public static IReadOnlyList<Lecteur> Lister()
    {
        var lecteurs = new List<Lecteur>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (!d.IsReady || d.DriveType is not (DriveType.Fixed or DriveType.Removable) || Identifiant(d.RootDirectory.FullName) is not { } volume)
                    continue;
                var (disque, externe) = Disque(d.RootDirectory.FullName);
                lecteurs.Add(new(d.RootDirectory.FullName, d.VolumeLabel, volume, d.AvailableFreeSpace, d.TotalSize, externe || d.DriveType == DriveType.Removable, disque));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return lecteurs;
    }

    /// <summary>La racine où ce volume est branché en ce moment ; nulle s'il est absent.</summary>
    public static string? Retrouver(string volume) => Lister().FirstOrDefault(l => string.Equals(l.Volume, volume, StringComparison.OrdinalIgnoreCase))?.Racine;

    /// <summary>« \\?\Volume{…}\ » pour « D:\ ».</summary>
    public static string? Identifiant(string racine)
    {
        var nom = new StringBuilder(64);
        return GetVolumeNameForVolumeMountPoint(Path.GetPathRoot(racine)!, nom, nom.Capacity) ? nom.ToString() : null;
    }

    /// <summary>Le disque physique de ce chemin. Deux partitions d'un même disque tombent en panne ensemble.</summary>
    public static (int? Numero, bool Externe) Disque(string chemin)
    {
        var lettre = Path.GetPathRoot(Path.GetFullPath(chemin))?.TrimEnd('\\');
        if (lettre is not { Length: 2 })
            return (null, false);
        // Aucun droit demandé sur le contenu : ces deux questions n'en exigent pas.
        using var volume = CreateFile($@"\\.\{lettre}", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (volume.IsInvalid)
            return (null, false);
        int? numero = DeviceIoControl(volume, NumeroDuDisque, IntPtr.Zero, 0, out NumeroStockage n, Marshal.SizeOf<NumeroStockage>(), out _, IntPtr.Zero) ? n.Numero : null;
        return (numero, Bus(volume) is BusUsb or BusSd or Bus1394);
    }

    private const uint NumeroDuDisque = 0x2D1080;     // IOCTL_STORAGE_GET_DEVICE_NUMBER
    private const uint ProprieteDuDisque = 0x2D1400;  // IOCTL_STORAGE_QUERY_PROPERTY
    private const int Bus1394 = 4, BusUsb = 7, BusSd = 12;

    private static int Bus(SafeFileHandle volume)
    {
        var question = new byte[12];  // StorageDeviceProperty, PropertyStandardQuery
        var reponse = new byte[1024];
        return DeviceIoControl(volume, ProprieteDuDisque, question, question.Length, reponse, reponse.Length, out int lus, IntPtr.Zero) && lus >= 32
            ? BitConverter.ToInt32(reponse, 28) : 0;  // STORAGE_DEVICE_DESCRIPTOR.BusType
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NumeroStockage
    {
        public int Type, Numero, Partition;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetVolumeNameForVolumeMountPointW")]
    private static extern bool GetVolumeNameForVolumeMountPoint(string point, StringBuilder nom, int taille);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
    private static extern SafeFileHandle CreateFile(string nom, uint acces, uint partage, IntPtr securite, uint creation, uint options, IntPtr modele);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle h, uint code, IntPtr entree, int tailleEntree, out NumeroStockage sortie, int tailleSortie, out int lus, IntPtr recouvrement);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle h, uint code, byte[] entree, int tailleEntree, byte[] sortie, int tailleSortie, out int lus, IntPtr recouvrement);
}
