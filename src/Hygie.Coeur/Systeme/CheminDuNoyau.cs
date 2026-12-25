using System.Runtime.InteropServices;
using System.Text;

namespace Hygie.Coeur.Systeme;

/// <summary>Windows écrit parfois un programme à sa façon à lui, « \Device\HarddiskVolume3\… » : le voici rendu avec la lettre du lecteur.</summary>
public static class CheminDuNoyau
{
    public static string Traduire(string chemin) =>
        chemin.StartsWith(@"\Device\", StringComparison.OrdinalIgnoreCase) ? Traduire(chemin, Volumes()) : chemin;

    /// <summary>Un volume sans lettre garde son nom d'origine.</summary>
    internal static string Traduire(string chemin, IReadOnlyDictionary<string, string> volumes)
    {
        foreach (var (peripherique, lettre) in volumes)
            if (chemin.StartsWith(peripherique + "\\", StringComparison.OrdinalIgnoreCase))
                return lettre + chemin[peripherique.Length..];
        return chemin;
    }

    /// <summary>« \Device\HarddiskVolume3 » → « C: », pour chaque lettre.</summary>
    internal static Dictionary<string, string> Volumes()
    {
        var volumes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var tampon = new StringBuilder(512);
        foreach (var d in DriveInfo.GetDrives())
        {
            var lettre = d.Name[..2];
            if (QueryDosDevice(lettre, tampon, tampon.Capacity) > 0)
                volumes[tampon.ToString()] = lettre;
        }
        return volumes;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "QueryDosDeviceW")]
    private static extern int QueryDosDevice(string nom, StringBuilder cible, int taille);
}
