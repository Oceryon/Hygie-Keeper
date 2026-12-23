using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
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
            // Un antivirus ferme parfois la clé de son service : ce service-là manque, pas la liste.
            using var cle = Hygie.Coeur.Securite.PointsFaibles.Ouvrir(cles, nom);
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
        Avec(nom, SERVICE_CHANGE_CONFIG, service => ChangeServiceConfig(service, SERVICE_NO_CHANGE, (uint)demarrage, SERVICE_NO_CHANGE,
            null, null, IntPtr.Zero, null, null, null, null) ? 0 : throw new Win32Exception());
    }

    /// <summary>Retire un service ou un pilote du registre de Windows ; s'il tourne encore, il ne part qu'au redémarrage.</summary>
    internal static void Supprimer(string nom)
    {
        Systeme.Suivi.Noter("service", $"{nom} : retiré");
        Avec(nom, DELETE, service => DeleteService(service) ? 0 : throw new Win32Exception());
    }

    /// <summary>
    /// Vrai si tous les comptes peuvent changer ce que lance ce service : il suffit alors de lui donner un autre programme.
    /// Faux si Windows ne laisse pas lire les droits.
    /// </summary>
    internal static bool ReglableParTous(string nom)
    {
        try
        {
            return Avec(nom, READ_CONTROL, service =>
            {
                QueryServiceObjectSecurity(service, 4, null, 0, out uint taille);
                var octets = new byte[taille];
                return taille > 0 && QueryServiceObjectSecurity(service, 4, octets, taille, out _) && OuvreATous(new RawSecurityDescriptor(octets, 0));
            });
        }
        catch (Win32Exception) { return false; }
    }

    /// <summary>Droits de changer la configuration, ou de se donner ce droit.</summary>
    internal static bool OuvreATous(RawSecurityDescriptor droits)
    {
        const int Changer = 0x2 | 0x40000 | 0x80000 | 0x10000000 | 0x40000000;
        // Une liste absente donne tout à tout le monde.
        return droits.DiscretionaryAcl is not { } liste || liste.OfType<CommonAce>().Any(a =>
            a.AceQualifier == AceQualifier.AccessAllowed && !a.AceFlags.HasFlag(AceFlags.InheritOnly) && (a.AccessMask & Changer) != 0 && Systeme.Emplacement.EstToutLeMonde(a.SecurityIdentifier));
    }

    private static T Avec<T>(string nom, uint acces, Func<IntPtr, T> agir)
    {
        var gestionnaire = OpenSCManager(null, null, SC_MANAGER_CONNECT);
        if (gestionnaire == IntPtr.Zero)
            throw new Win32Exception();
        try
        {
            var service = OpenService(gestionnaire, nom, acces);
            if (service == IntPtr.Zero)
                throw new Win32Exception();
            try { return agir(service); }
            finally { CloseServiceHandle(service); }
        }
        finally { CloseServiceHandle(gestionnaire); }
    }

    private static bool EstEnCours(string nom)
    {
        try { return Avec(nom, SERVICE_QUERY_STATUS, service => QueryServiceStatus(service, out var etat) && etat.dwCurrentState == SERVICE_RUNNING); }
        catch (Win32Exception) { return false; }
    }

    private const uint SC_MANAGER_CONNECT = 0x1;
    private const uint SERVICE_QUERY_STATUS = 0x4;
    private const uint DELETE = 0x10000;
    private const uint READ_CONTROL = 0x20000;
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

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool DeleteService(IntPtr service);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool QueryServiceObjectSecurity(IntPtr service, uint parties, byte[]? droits, uint taille, out uint necessaire);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ChangeServiceConfig(IntPtr service, uint type, uint start, uint error,
        string? binaryPath, string? loadOrderGroup, IntPtr tagId, string? dependencies,
        string? account, string? password, string? displayName);

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int SHLoadIndirectString(string source, StringBuilder buffer, int size, IntPtr reserved);
}
