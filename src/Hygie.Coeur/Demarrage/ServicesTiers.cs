using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Hygie.Coeur.Demarrage;

public enum TypeDemarrageService
{
    Automatique = 2,
    Manuel = 3,
    Desactive = 4,
}

public sealed record ServiceTiers(
    string Nom,
    string NomAffiche,
    string? Description,
    string? Executable,
    string? Editeur,
    TypeDemarrageService Demarrage,
    bool Differe,
    bool EnCours);

/// <summary>
/// Services Windows installés par d'autres que Microsoft. On ne propose que trois réglages :
/// automatique, manuel (le service démarre quand un programme le demande, le choix sûr pour
/// alléger le démarrage) et désactivé.
/// </summary>
public static class ServicesTiers
{
    private const string CleServices = @"SYSTEM\CurrentControlSet\Services";

    public static IReadOnlyList<ServiceTiers> Lister(RegistryKey? racine = null)
    {
        racine ??= RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        var services = new List<ServiceTiers>();
        using var cles = racine.OpenSubKey(CleServices);
        if (cles is null)
            return services;

        foreach (var nom in cles.GetSubKeyNames())
        {
            using var cle = cles.OpenSubKey(nom);
            if (cle is null)
                continue;
            // 0x10 : processus propre ; 0x20 : processus partagé. Les pilotes (0x1, 0x2) sont exclus.
            if (cle.GetValue("Type") is not int type || (type & 0x30) == 0)
                continue;
            if (cle.GetValue("Start") is not int debut || debut is < 2 or > 4)
                continue;
            if (cle.GetValue("ImagePath") is not string image)
                continue;

            var executable = LigneCommande.Resoudre(LigneCommande.Executable(NormaliserChemin(image)));
            var editeur = GestionnaireDemarrage.Editeur(executable);
            if (EstMicrosoft(editeur, executable))
                continue;

            services.Add(new ServiceTiers(
                nom,
                Texte(cle.GetValue("DisplayName") as string) ?? nom,
                Texte(cle.GetValue("Description") as string),
                executable,
                editeur,
                (TypeDemarrageService)debut,
                cle.GetValue("DelayedAutostart") is 1,
                EstEnCours(nom)));
        }
        return services.OrderBy(s => s.NomAffiche, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    internal static bool EstMicrosoft(string? editeur, string? executable)
    {
        if (editeur?.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase) == true)
            return true;
        // Sans éditeur lisible, un exécutable du dossier Windows est un service du système.
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        return editeur is null && executable?.StartsWith(windows, StringComparison.OrdinalIgnoreCase) == true;
    }

    /// <summary>Les chemins de services commencent parfois par \SystemRoot\ ou \??\.</summary>
    internal static string NormaliserChemin(string image)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (image.StartsWith(@"\??\", StringComparison.Ordinal))
            image = image[4..];
        if (image.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase))
            image = windows + image[11..];
        return image;
    }

    /// <summary>Les noms et descriptions sont souvent des renvois à une ressource (@fichier.dll,-123).</summary>
    internal static string? Texte(string? brut)
    {
        if (string.IsNullOrWhiteSpace(brut))
            return null;
        if (!brut.StartsWith('@'))
            return brut;
        var tampon = new StringBuilder(1024);
        return SHLoadIndirectString(brut, tampon, tampon.Capacity, IntPtr.Zero) == 0 ? tampon.ToString() : null;
    }

    public static void ChangerDemarrage(string nom, TypeDemarrageService demarrage)
    {
        Systeme.Suivi.Noter("service", $"{nom} : démarrage {demarrage}");
        var gestionnaire = OpenSCManager(null, null, SC_MANAGER_CONNECT);
        if (gestionnaire == IntPtr.Zero)
            throw new Win32Exception();
        try
        {
            var service = OpenService(gestionnaire, nom, SERVICE_CHANGE_CONFIG);
            if (service == IntPtr.Zero)
                throw new Win32Exception();
            try
            {
                if (!ChangeServiceConfig(service, SERVICE_NO_CHANGE, (uint)demarrage, SERVICE_NO_CHANGE,
                        null, null, IntPtr.Zero, null, null, null, null))
                    throw new Win32Exception();
            }
            finally { CloseServiceHandle(service); }
        }
        finally { CloseServiceHandle(gestionnaire); }
    }

    private static bool EstEnCours(string nom)
    {
        var gestionnaire = OpenSCManager(null, null, SC_MANAGER_CONNECT);
        if (gestionnaire == IntPtr.Zero)
            return false;
        try
        {
            var service = OpenService(gestionnaire, nom, SERVICE_QUERY_STATUS);
            if (service == IntPtr.Zero)
                return false;
            try { return QueryServiceStatus(service, out var etat) && etat.dwCurrentState == SERVICE_RUNNING; }
            finally { CloseServiceHandle(service); }
        }
        finally { CloseServiceHandle(gestionnaire); }
    }

    private const uint SC_MANAGER_CONNECT = 0x1;
    private const uint SERVICE_QUERY_STATUS = 0x4;
    private const uint SERVICE_CHANGE_CONFIG = 0x2;
    private const uint SERVICE_NO_CHANGE = 0xFFFFFFFF;
    private const uint SERVICE_RUNNING = 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct SERVICE_STATUS
    {
        public uint dwServiceType, dwCurrentState, dwControlsAccepted, dwWin32ExitCode,
            dwServiceSpecificExitCode, dwCheckPoint, dwWaitHint;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManager(string? machine, string? database, uint access);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenService(IntPtr manager, string name, uint access);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CloseServiceHandle(IntPtr handle);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool QueryServiceStatus(IntPtr service, out SERVICE_STATUS status);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ChangeServiceConfig(IntPtr service, uint type, uint start, uint error,
        string? binaryPath, string? loadOrderGroup, IntPtr tagId, string? dependencies,
        string? account, string? password, string? displayName);

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int SHLoadIndirectString(string source, StringBuilder buffer, int size, IntPtr reserved);
}
