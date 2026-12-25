using System.Runtime.InteropServices;
using System.Xml.Linq;
using Microsoft.Win32;

namespace Hygie.Coeur.Reseau;

/// <summary>Un réseau Wi-Fi que le PC a mémorisé. Le mot de passe n'est jamais lu.</summary>
/// <param name="Authentification">Tel que Windows le note : open, WPA2PSK, WPA3SAE…</param>
/// <param name="Chiffrement">none, WEP, TKIP, AES, GCMP…</param>
/// <param name="Automatique">Le PC s'y connecte tout seul dès qu'il le voit.</param>
/// <param name="Prive">Classé « privé » : le PC s'y montre aux autres appareils. Null si inconnu.</param>
public sealed record WiFiEnregistre(string Nom, string Authentification, string Chiffrement, bool Automatique, DateTime? DernierAcces, bool? Prive, Guid Interface)
{
    public bool Ouvert => Chiffrement.Equals("none", StringComparison.OrdinalIgnoreCase)
        && Authentification is "open" or "OPEN" or "Open";

    public string Securite => Ouvert ? "Ouvert, sans chiffrement"
        : Chiffrement.Equals("WEP", StringComparison.OrdinalIgnoreCase) ? "WEP"
        : Authentification.ToUpperInvariant() switch
        {
            "OWE" => "Ouvert chiffré (OWE)",
            var a when a.StartsWith("WPA3", StringComparison.Ordinal) => "WPA3",
            var a when a.StartsWith("WPA2", StringComparison.Ordinal) => Chiffrement.Equals("TKIP", StringComparison.OrdinalIgnoreCase) ? "WPA2 (TKIP)" : "WPA2",
            var a when a.StartsWith("WPA", StringComparison.Ordinal) => "WPA",
            var a => a,
        };
}

public enum NiveauWiFi { Rien, Information, Attention, Alerte }

public sealed record AvisWiFi(NiveauWiFi Niveau, string Texte);

/// <summary>
/// Les réseaux Wi-Fi mémorisés, par l'interface officielle de Windows (wlanapi), et la date de dernière connexion que
/// Windows garde pour chaque réseau. Hygie ne lit jamais de mot de passe.
/// </summary>
public static class WiFi
{
    private const string Reseaux = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\NetworkList\Profiles";
    private static readonly XNamespace Profil = "http://www.microsoft.com/networking/WLAN/profile/v1";

    public static IReadOnlyList<WiFiEnregistre> Lire()
    {
        var connus = Historique(Registry.LocalMachine);
        var liste = new List<WiFiEnregistre>();
        if (WlanOpenHandle(2, IntPtr.Zero, out _, out var client) != 0)
            return liste;
        try
        {
            foreach (var interfaceWiFi in Interfaces(client))
                foreach (var nom in NomsDeProfils(client, interfaceWiFi))
                {
                    var g = interfaceWiFi;
                    uint options = 0;
                    if (WlanGetProfile(client, ref g, nom, IntPtr.Zero, out var xml, ref options, out _) != 0)
                        continue;
                    try
                    {
                        if (LireProfil(Marshal.PtrToStringUni(xml) ?? "") is { } profil && liste.All(w => w.Nom != nom))
                        {
                            connus.TryGetValue(nom, out var connu);
                            liste.Add(new(nom, profil.Authentification, profil.Chiffrement, profil.Automatique, connu.Dernier, connu.Prive, interfaceWiFi));
                        }
                    }
                    finally { WlanFreeMemory(xml); }
                }
        }
        finally { WlanCloseHandle(client, IntPtr.Zero); }
        return liste.OrderByDescending(w => w.DernierAcces ?? DateTime.MinValue).ToList();
    }

    /// <summary>Fait oublier le réseau à Windows. Null si c'est fait, sinon la raison.</summary>
    public static string? Oublier(WiFiEnregistre reseau)
    {
        if (WlanOpenHandle(2, IntPtr.Zero, out _, out var client) != 0)
            return "Le service Wi-Fi de Windows ne répond pas.";
        try
        {
            var g = reseau.Interface;
            return WlanDeleteProfile(client, ref g, reseau.Nom, IntPtr.Zero) switch
            {
                0 => null,
                5 => "Accès refusé : ce réseau est partagé par tous les comptes du PC, il faut les droits d'administrateur.",
                1168 => null,
                var code => $"Windows a refusé (code {code}).",
            };
        }
        finally { WlanCloseHandle(client, IntPtr.Zero); }
    }

    /// <summary>Ce qui mérite d'être dit d'un réseau, le plus grave d'abord.</summary>
    /// <summary>
    /// Le PC ne rejoint plus ce réseau tout seul ; il reste mémorisé, mot de passe compris, et se rejoint d'un clic. Par
    /// netsh, l'outil de Windows. Rend nul si c'est fait, sinon la raison.
    /// </summary>
    public static async Task<string?> ALaDemandeAsync(WiFiEnregistre reseau, CancellationToken jeton = default)
    {
        if (!NomSur(reseau.Nom))
            return "Ce nom de réseau ne se passe pas à netsh sans risque : règle-le dans Paramètres, Wi-Fi.";
        var (code, sortie) = await Systeme.OutilsWindows.ExecuterAsync("netsh.exe", Arguments(reseau.Nom), TimeSpan.FromSeconds(30), jeton);
        return code == 0 ? null : sortie.Trim() is { Length: > 0 } s ? s : $"netsh a refusé (code {code}).";
    }

    internal static string Arguments(string nom) => $"wlan set profileparameter name=\"{nom}\" connectionmode=manual";

    /// <summary>Un nom de réseau tient en 32 octets ; un guillemet ou un caractère de contrôle changerait le sens de la commande.</summary>
    internal static bool NomSur(string nom) =>
        nom.Length is > 0 and <= 32 && System.Text.Encoding.UTF8.GetByteCount(nom) <= 32 && !nom.Any(c => c == '"' || char.IsControl(c)) && !nom.EndsWith('\\');

    public static AvisWiFi Juger(WiFiEnregistre w, DateTime maintenant)
    {
        if (w.Ouvert && w.Automatique)
            return new(NiveauWiFi.Alerte, "Sans chiffrement, et le PC s'y reconnecte tout seul : n'importe qui peut créer un réseau de ce nom et voir passer ce qui n'est pas chiffré. Oublie-le, ou décoche la connexion automatique.");
        if (w.Chiffrement.Equals("WEP", StringComparison.OrdinalIgnoreCase))
            return new(NiveauWiFi.Alerte, "Chiffrement WEP, cassé depuis 2001 : il se perce en quelques minutes.");
        if (w.Ouvert && w.Prive == true)
            return new(NiveauWiFi.Alerte, "Sans chiffrement, et classé « privé » : le PC s'y montre aux autres appareils.");
        if (w.Securite is "WPA" or "WPA2 (TKIP)")
            return new(NiveauWiFi.Attention, "Ancien chiffrement (WPA ou TKIP) : la box peut sans doute passer en WPA2 ou WPA3 (AES).");
        if (w.Ouvert)
            return new(NiveauWiFi.Attention, "Sans chiffrement : à n'utiliser qu'avec des sites en https.");
        if (w.DernierAcces is { } d && (maintenant - d).TotalDays > 365)
            return new(NiveauWiFi.Information, $"Pas utilisé depuis {d:MM/yyyy} : il peut être oublié.");
        return new(NiveauWiFi.Rien, "");
    }

    /// <summary>Authentification, chiffrement et mode de connexion d'un profil, sans jamais sa clé.</summary>
    internal static (string Authentification, string Chiffrement, bool Automatique)? LireProfil(string xml)
    {
        try
        {
            var racine = XDocument.Parse(xml).Root;
            var securite = racine?.Element(Profil + "MSM")?.Element(Profil + "security")?.Element(Profil + "authEncryption");
            if (racine is null || securite is null)
                return null;
            var mode = racine.Element(Profil + "connectionMode")?.Value ?? "auto";
            return (securite.Element(Profil + "authentication")?.Value ?? "", securite.Element(Profil + "encryption")?.Value ?? "",
                mode.Equals("auto", StringComparison.OrdinalIgnoreCase));
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
    }

    /// <summary>Dernière connexion et catégorie de chaque réseau connu, par nom.</summary>
    internal static Dictionary<string, (DateTime? Dernier, bool? Prive)> Historique(RegistryKey machine)
    {
        var connus = new Dictionary<string, (DateTime?, bool?)>(StringComparer.Ordinal);
        RegistryKey? profils;
        // Sans droits d'administrateur, Windows refuse cette clé : la liste se fait alors sans les dates.
        try { profils = machine.OpenSubKey(Reseaux); }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException) { return connus; }
        using var _ = profils;
        foreach (var id in profils?.GetSubKeyNames() ?? [])
            using (var cle = Ouvrir(profils!, id))
            {
                if (cle?.GetValue("ProfileName") is not string nom || nom.Length == 0)
                    continue;
                var date = DateSysteme(cle.GetValue("DateLastConnected") as byte[]);
                bool? prive = cle.GetValue("Category") is int c ? c != 0 : null;
                if (!connus.TryGetValue(nom, out var deja) || (date ?? DateTime.MinValue) > (deja.Item1 ?? DateTime.MinValue))
                    connus[nom] = (date, prive);
            }
        return connus;
    }

    private static RegistryKey? Ouvrir(RegistryKey parent, string nom)
    {
        try { return parent.OpenSubKey(nom); }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Une date SYSTEMTIME telle que Windows la range : huit nombres de 16 bits (année, mois, jour de la semaine, jour…).</summary>
    internal static DateTime? DateSysteme(byte[]? brut)
    {
        if (brut is not { Length: >= 16 })
            return null;
        int N(int i) => BitConverter.ToUInt16(brut, i * 2);
        try { return new DateTime(N(0), N(1), N(3), N(4), N(5), N(6)); }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    internal static List<Guid> Interfaces(IntPtr client)
    {
        var liste = new List<Guid>();
        if (WlanEnumInterfaces(client, IntPtr.Zero, out var brut) != 0)
            return liste;
        try
        {
            int nombre = Marshal.ReadInt32(brut);
            for (int i = 0; i < nombre; i++)
                liste.Add(Marshal.PtrToStructure<Guid>(brut + 8 + i * TailleInterface));
        }
        finally { WlanFreeMemory(brut); }
        return liste;
    }

    private static List<string> NomsDeProfils(IntPtr client, Guid interfaceWiFi)
    {
        var liste = new List<string>();
        if (WlanGetProfileList(client, ref interfaceWiFi, IntPtr.Zero, out var brut) != 0)
            return liste;
        try
        {
            int nombre = Marshal.ReadInt32(brut);
            for (int i = 0; i < nombre; i++)
                if (Marshal.PtrToStringUni(brut + 8 + i * TailleProfil) is { Length: > 0 } nom)
                    liste.Add(nom);
        }
        finally { WlanFreeMemory(brut); }
        return liste;
    }

    // WLAN_INTERFACE_INFO : GUID (16), description (256 caractères larges), état (4). WLAN_PROFILE_INFO : nom (256 caractères larges), options (4).
    private const int TailleInterface = 16 + 512 + 4;
    private const int TailleProfil = 512 + 4;

    [DllImport("wlanapi.dll")]
    private static extern uint WlanOpenHandle(uint version, IntPtr reserve, out uint versionNegociee, out IntPtr client);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanCloseHandle(IntPtr client, IntPtr reserve);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanEnumInterfaces(IntPtr client, IntPtr reserve, out IntPtr liste);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanGetProfileList(IntPtr client, ref Guid interfaceWiFi, IntPtr reserve, out IntPtr liste);

    [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)]
    private static extern uint WlanGetProfile(IntPtr client, ref Guid interfaceWiFi, string nom, IntPtr reserve, out IntPtr xml, ref uint options, out uint acces);

    [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)]
    private static extern uint WlanDeleteProfile(IntPtr client, ref Guid interfaceWiFi, string nom, IntPtr reserve);

    [DllImport("wlanapi.dll")]
    private static extern void WlanFreeMemory(IntPtr memoire);
}
