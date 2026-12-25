using System.Runtime.InteropServices;
using System.Text;

namespace Hygie.Coeur.Reseau;

/// <summary>Une antenne entendue par le PC : une box en a souvent deux, un relais aussi.</summary>
/// <param name="Force">En dBm : -40 tout près, -80 presque plus rien.</param>
/// <param name="Frequence">En mégahertz.</param>
public sealed record AntenneWiFi(string Reseau, string Adresse, int Force, int Frequence)
{
    /// <summary>2,4 GHz porte loin et se partage avec les voisins ; 5 et 6 GHz vont vite et passent mal les murs.</summary>
    public string Bande => Frequence < 3000 ? "2,4 GHz" : Frequence < 5925 ? "5 GHz" : "6 GHz";
    public int Canal => Frequence == 2484 ? 14 : Frequence < 3000 ? (Frequence - 2407) / 5 : Frequence < 5925 ? (Frequence - 5000) / 5 : (Frequence - 5950) / 5;
}

public enum EtatWiFi
{
    Connecte,
    SansCarte,
    PasConnecte,

    /// <summary>Depuis Windows 11 24H2, le nom des réseaux autour vaut une position : il faut que la localisation soit permise.</summary>
    LocalisationRefusee,
}

/// <param name="Antenne">Celle qui sert le PC ; nulle s'il n'est pas connecté.</param>
/// <param name="Debit">En mégabits par seconde, tel que la carte et l'antenne se le sont accordé.</param>
public sealed record ReleveWiFi(EtatWiFi Etat, AntenneWiFi? Antenne, int Debit, IReadOnlyList<AntenneWiFi> Autour);

/// <summary>La force du Wi-Fi à cet instant, par l'interface officielle de Windows (wlanapi). Rien n'est envoyé ni réglé.</summary>
public static class SignalWiFi
{
    private const uint AccesRefuse = 5, ConnexionActuelle = 7;

    /// <param name="chercher">Demande à la carte d'écouter tous les canaux ; sinon Windows rend ce qu'il a entendu dernièrement.</param>
    public static async Task<ReleveWiFi> LireAsync(bool chercher, CancellationToken jeton)
    {
        if (WlanOpenHandle(2, IntPtr.Zero, out _, out var client) != 0)
            return new(EtatWiFi.SansCarte, null, 0, []);
        try
        {
            var cartes = WiFi.Interfaces(client);
            if (cartes.Count == 0)
                return new(EtatWiFi.SansCarte, null, 0, []);
            if (chercher)
            {
                foreach (var carte in cartes)
                    WlanScan(client, carte, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                // Quatre secondes : ce que Windows accorde à une carte pour finir son écoute.
                await Task.Delay(TimeSpan.FromSeconds(4), jeton);
            }
            var etat = EtatWiFi.PasConnecte;
            foreach (var carte in cartes)
            {
                var (code, connexion) = Connexion(client, carte);
                var (refus, autour) = Antennes(client, carte);
                if (code == AccesRefuse || refus == AccesRefuse)
                    etat = EtatWiFi.LocalisationRefusee;
                else if (connexion is { } c && autour.FirstOrDefault(a => a.Adresse == c.Adresse) is { } antenne)
                    return new(EtatWiFi.Connecte, antenne, c.Debit, autour);
            }
            return new(etat, null, 0, []);
        }
        finally { WlanCloseHandle(client, IntPtr.Zero); }
    }

    private static (uint Code, (string Adresse, int Debit)?) Connexion(IntPtr client, Guid carte)
    {
        uint code = WlanQueryInterface(client, carte, ConnexionActuelle, IntPtr.Zero, out int taille, out var brut, IntPtr.Zero);
        if (code != 0)
            return (code, null);
        try
        {
            var octets = new byte[taille];
            Marshal.Copy(brut, octets, 0, taille);
            return (0, LireConnexion(octets));
        }
        finally { WlanFreeMemory(brut); }
    }

    // WLAN_CONNECTION_ATTRIBUTES : état et mode (4 + 4), nom du profil (512), SSID (4 + 32), genre (4), adresse (6, puis 2 vides),
    // norme et son rang (4 + 4), qualité (4), réception et émission (4 + 4, en kilobits par seconde).
    private const int DebutAdresse = 8 + 512 + 36 + 4, DebutReception = DebutAdresse + 8 + 12;

    internal static (string Adresse, int Debit)? LireConnexion(ReadOnlySpan<byte> brut) => brut.Length < DebutReception + 8 || BitConverter.ToInt32(brut) != 1 ? null
        : (Convert.ToHexString(brut.Slice(DebutAdresse, 6)), (int)(BitConverter.ToUInt32(brut[DebutReception..]) / 1000));

    private static (uint Code, IReadOnlyList<AntenneWiFi>) Antennes(IntPtr client, Guid carte)
    {
        const int ToutGenre = 3;
        uint code = WlanGetNetworkBssList(client, carte, IntPtr.Zero, ToutGenre, false, IntPtr.Zero, out var brut);
        if (code != 0)
            return (code, []);
        try
        {
            var octets = new byte[Math.Clamp(Marshal.ReadInt32(brut), 0, 1 << 24)];
            Marshal.Copy(brut, octets, 0, octets.Length);
            return (0, LireAntennes(octets));
        }
        finally { WlanFreeMemory(brut); }
    }

    // WLAN_BSS_LIST : taille totale et nombre (4 + 4), puis des entrées de 360 octets. Dans chacune : SSID (4 + 32), rang (4),
    // adresse (6, puis 2 vides), genre et norme (4 + 4), force (4), qualité (4), région, période, deux dates (8 + 8), aptitudes, fréquence en kilohertz.
    private const int Entree = 360, OuForce = 56, OuFrequence = 92;

    internal static IReadOnlyList<AntenneWiFi> LireAntennes(ReadOnlySpan<byte> brut)
    {
        var liste = new List<AntenneWiFi>();
        if (brut.Length < 8)
            return liste;
        int nombre = BitConverter.ToInt32(brut[4..]);
        for (int i = 0; i < nombre && 8 + (i + 1L) * Entree <= brut.Length; i++)
        {
            var e = brut.Slice(8 + i * Entree, Entree);
            // Un voisin nomme son réseau comme il veut : ni retour à la ligne ni caractère qui renverse le texte.
            var nom = new string(Encoding.UTF8.GetString(e.Slice(4, Math.Clamp(BitConverter.ToInt32(e), 0, 32))).Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format).ToArray());
            var (force, frequence) = (BitConverter.ToInt32(e[OuForce..]), (int)(BitConverter.ToUInt32(e[OuFrequence..]) / 1000));
            if (force is < 0 and > -120 && frequence is > 2400 and < 7200)
                liste.Add(new(nom, Convert.ToHexString(e.Slice(40, 6)), force, frequence));
        }
        return liste;
    }

    [DllImport("wlanapi.dll")]
    private static extern uint WlanOpenHandle(uint version, IntPtr reserve, out uint versionNegociee, out IntPtr client);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanCloseHandle(IntPtr client, IntPtr reserve);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanScan(IntPtr client, in Guid carte, IntPtr reseau, IntPtr informations, IntPtr reserve);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanQueryInterface(IntPtr client, in Guid carte, uint question, IntPtr reserve, out int taille, out IntPtr reponse, IntPtr genre);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanGetNetworkBssList(IntPtr client, in Guid carte, IntPtr reseau, int genre, [MarshalAs(UnmanagedType.Bool)] bool securite, IntPtr reserve, out IntPtr liste);

    [DllImport("wlanapi.dll")]
    private static extern void WlanFreeMemory(IntPtr memoire);
}
