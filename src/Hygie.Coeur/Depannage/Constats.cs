using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Hygie.Coeur.Entretien;
using Hygie.Coeur.Pilotes;
using Hygie.Coeur.Securite;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;
using Windows.Devices.Radios;
using Windows.Networking.Connectivity;

namespace Hygie.Coeur.Depannage;

/// <summary>
/// « Ça ne marche pas » : regarde, dans l'ordre, ce qui peut empêcher une chose de marcher, et propose le geste qui
/// convient. Regarder ne change rien ; chaque geste attend un clic.
/// </summary>
public static class Constats
{
    internal const string ServiceSon = "Audiosrv", ServiceBluetooth = "bthserv", ServiceImpression = "Spooler", Micro = "micro";
    internal const string PageSon = "ms-settings:sound", PageBluetooth = "ms-settings:bluetooth", PageImprimantes = "ms-settings:printers";
    internal static readonly string Gestionnaire = OutilsWindows.Chemin("devmgmt.msc"), GestionDisques = OutilsWindows.Chemin("diskmgmt.msc");

    /// <summary>Les seuls services qu'un geste a le droit de toucher.</summary>
    private static readonly string[] Relancables = [ServiceSon, ServiceBluetooth, ServiceImpression];

    /// <summary>Le nom que Windows lui-même demande pour savoir s'il a Internet.</summary>
    private const string NomTemoin = "www.msftconnecttest.com";

    public static async Task<Verdict> RegarderAsync(Symptome symptome) => symptome == Symptome.Bluetooth
        ? Jugement.Bluetooth(new(await Task.Run(() => Presents("Bluetooth").Count > 0), (await RadioAsync()) is { } r ? r.State == RadioState.On : null,
            await Task.Run(() => LireService(ServiceBluetooth)), await Task.Run(() => Defauts("Bluetooth"))))
        : await Task.Run(() => Regarder(symptome));

    private static Verdict Regarder(Symptome symptome) => symptome switch
    {
        Symptome.Son => Jugement.Son(SonOuRien(false), LireService(ServiceSon), Defauts("MEDIA", "AudioEndpoint")),
        Symptome.Micro => Jugement.Micro(SonOuRien(true), Capteur("microphone"), LireService(ServiceSon), Defauts("MEDIA", "AudioEndpoint")),
        Symptome.Camera => Jugement.Camera(Presents("Camera").Concat(Presents("Image")).Distinct().ToList(), Capteur("webcam"), Defauts("Camera", "Image")),
        Symptome.Internet => Jugement.Internet(Reseau(), Defauts("Net")),
        Symptome.Imprimante => LireService(ServiceImpression) is var s
            ? Jugement.Imprimante(s == EtatService.EnMarche ? Imprimantes.Lire() : [], s, Defauts("Printer", "PrintQueue"), DateTime.Now) : null!,
        Symptome.Usb => Jugement.Usb(DisquesUsb(), Defauts("USB", "WPD", "DiskDrive", "Volume", "USBDevice")),
        _ => throw new ArgumentOutOfRangeException(nameof(symptome)),
    };

    /// <summary>Sans service de son, l'interface ne répond même pas : c'est alors le service qu'il faut montrer.</summary>
    private static EtatSon SonOuRien(bool micro)
    {
        try { return SonWindows.Lire(micro); }
        catch (Exception e) when (ErreurWindows.Est(e) || e is InvalidCastException)
        {
            Suivi.NoterErreur("dépannage", e);
            return new(null, [], []);
        }
    }

    internal static EtatService LireService(string nom)
    {
        using var recherche = new ManagementObjectSearcher($"SELECT State, StartMode FROM Win32_Service WHERE Name = '{nom}'");
        foreach (var s in recherche.Get().Cast<ManagementObject>())
            using (s)
                return s["State"] as string == "Running" ? EtatService.EnMarche : s["StartMode"] as string == "Disabled" ? EtatService.Desactive : EtatService.Arrete;
        return EtatService.Absent;
    }

    private static IReadOnlyList<EnDefaut> Defauts(params string[] classes) =>
        PilotesMateriel.EnPanne().Where(p => classes.Contains(p.Classe, StringComparer.OrdinalIgnoreCase)
                // Une clé que Windows n'a pas su reconnaître n'a pas de classe, ou une autre que la sienne.
                || classes.Contains("USB") && p.IdentifiantMateriel?.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase) == true)
            .Select(p => new EnDefaut(p.Nom, PilotesMateriel.Probleme(p.Code))).ToList();

    private static IReadOnlyList<string> Presents(string classe)
    {
        using var recherche = new ManagementObjectSearcher($"SELECT Name, Present FROM Win32_PnPEntity WHERE PNPClass = '{classe}'");
        var noms = new List<string>();
        foreach (var p in recherche.Get().Cast<ManagementObject>())
            using (p)
                if (p["Present"] is not false && p["Name"] is string { Length: > 0 } nom)
                    noms.Add(nom);
        return noms.Distinct().ToList();
    }

    private static EtatCapteur Capteur(string cle) => QuiRegarde.Lire().FirstOrDefault(c => c.Cle == cle) is { } c
        ? new(c.Ouvert, c.BureauOuvert, c.Acces.Where(a => a.EnCours).Select(a => a.Nom).ToList()) : new(true, true, []);

    private static async Task<Radio?> RadioAsync()
    {
        try { return (await Radio.GetRadiosAsync()).FirstOrDefault(r => r.Kind == RadioKind.Bluetooth); }
        catch (Exception e) when (ErreurWindows.Est(e)) { return null; }
    }

    private static EtatInternet Reseau()
    {
        var cartes = NetworkInterface.GetAllNetworkInterfaces().Where(c => c.NetworkInterfaceType is not NetworkInterfaceType.Loopback).ToList();
        var physiques = cartes.Where(c => c.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.Wireless80211
            && !EstVirtuelle(c.Description)).ToList();
        var reliees = physiques.Where(c => c.OperationalStatus == OperationalStatus.Up).ToList();
        // Une carte a une box dès qu'elle a une passerelle ; une adresse en 169.254 dit que personne n'a répondu.
        var carte = reliees.FirstOrDefault(c => Passerelle(c) is not null) ?? reliees.FirstOrDefault();
        var niveau = NetworkInformation.GetInternetConnectionProfile()?.GetNetworkConnectivityLevel();
        var vpn = cartes.FirstOrDefault(c => c.OperationalStatus == OperationalStatus.Up && (c.NetworkInterfaceType is NetworkInterfaceType.Ppp || EstUnVpn(c.Description)));
        bool internet = niveau == NetworkConnectivityLevel.InternetAccess;
        return new(physiques.Count > 0, carte is not null, carte?.NetworkInterfaceType == NetworkInterfaceType.Wireless80211,
            carte is not null && carte.GetIPProperties().UnicastAddresses.Any(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !a.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal)),
            carte is not null && Passerelle(carte) is { } box ? VigieBox.Interroger(box) : null, internet, niveau == NetworkConnectivityLevel.ConstrainedInternetAccess,
            internet && NomsTrouves(), Mandataire(), vpn?.Name ?? "");
    }

    /// <summary>Les machines virtuelles et le Bluetooth posent des cartes qui ne mènent à aucune box.</summary>
    internal static bool EstVirtuelle(string description) => new[] { "Virtual", "Hyper-V", "VMware", "Bluetooth", "Loopback", "TAP-", "WireGuard", "Wintun" }
        .Any(m => description.Contains(m, StringComparison.OrdinalIgnoreCase)) || EstUnVpn(description);

    internal static bool EstUnVpn(string description) => new[] { "VPN", "WireGuard", "Wintun", "TAP-Windows", "Tailscale", "ZeroTier", "OpenVPN" }.Any(m => description.Contains(m, StringComparison.OrdinalIgnoreCase));

    private static IPAddress? Passerelle(NetworkInterface carte) => carte.GetIPProperties().GatewayAddresses.Select(g => g.Address)
        .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));

    private static bool NomsTrouves()
    {
        try { return Dns.GetHostAddressesAsync(NomTemoin).WaitAsync(TimeSpan.FromSeconds(6)).GetAwaiter().GetResult().Length > 0; }
        catch (Exception e) when (e is SocketException or TimeoutException) { return false; }
    }

    private static string Mandataire()
    {
        using var cle = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings");
        return cle?.GetValue("ProxyEnable") is 1 ? cle.GetValue("ProxyServer") as string ?? "" : "";
    }

    private static IReadOnlyList<DisqueUsb> DisquesUsb()
    {
        var disques = new List<DisqueUsb>();
        using var recherche = new ManagementObjectSearcher("SELECT DeviceID, Model FROM Win32_DiskDrive WHERE InterfaceType = 'USB'");
        foreach (var d in recherche.Get().Cast<ManagementObject>())
            using (d)
            {
                int partitions = 0, lettres = 0, lisibles = 0;
                foreach (var p in d.GetRelated("Win32_DiskPartition").Cast<ManagementObject>())
                    using (p)
                    {
                        partitions++;
                        foreach (var l in p.GetRelated("Win32_LogicalDisk").Cast<ManagementObject>())
                            using (l)
                            {
                                lettres++;
                                if (l["FileSystem"] is string { Length: > 0 })
                                    lisibles++;
                            }
                    }
                disques.Add(new(((d["Model"] as string) ?? "").Replace("USB Device", "", StringComparison.OrdinalIgnoreCase).Trim(), partitions > 0 && lettres == 0, partitions == 0 || lettres > 0 && lisibles == 0));
            }
        return disques;
    }

    /// <summary>Fait le geste. Nul si c'est fait, sinon la raison, dite pour être lue.</summary>
    public static async Task<string?> FaireAsync(Geste geste)
    {
        if (geste.Genre == GenreGeste.Ouvrir || geste.Genre == GenreGeste.Service && !Relancables.Contains(geste.Cible))
            throw new ArgumentException("Ce geste ne se fait pas ici.", nameof(geste));
        try
        {
            switch (geste.Genre)
            {
                case GenreGeste.Son:
                    await Task.Run(() => SonWindows.Remettre(geste.Cible == Micro));
                    return null;
                case GenreGeste.Bluetooth:
                    if (await RadioAsync() is not { } radio)
                        return "Windows ne montre plus de Bluetooth à allumer.";
                    return await radio.SetStateAsync(RadioState.On) == RadioAccessStatus.Allowed ? null : "Windows a refusé : allume-le depuis ses réglages.";
                case GenreGeste.Impression:
                    return (await Imprimantes.DebloquerAsync()).Erreur;
                default:
                    return await RelancerAsync(geste.Cible);
            }
        }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            Suivi.NoterErreur("dépannage", e);
            return e.Message.Trim();
        }
    }

    /// <summary>Un service désactivé refuse de démarrer : il reprend d'abord le démarrage que Windows lui donne d'origine.</summary>
    private static async Task<string?> RelancerAsync(string service)
    {
        if (LireService(service) == EtatService.Desactive)
        {
            var (code, dit) = await OutilsWindows.ExecuterAsync("sc.exe", $"config {service} start= {(service == ServiceBluetooth ? "demand" : "auto")}", TimeSpan.FromSeconds(30));
            if (code != 0)
                return $"Windows a refusé. {dit.Trim()}".Trim();
        }
        var (depart, sortie) = await OutilsWindows.ExecuterAsync("net.exe", $"start {service}", TimeSpan.FromMinutes(1));
        // 2 : il tournait déjà.
        return depart is 0 or 2 ? null : $"Le service n'est pas reparti : redémarre Windows. {sortie.Trim()}".Trim();
    }
}
