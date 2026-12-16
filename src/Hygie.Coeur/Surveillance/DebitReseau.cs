using System.Diagnostics;
using System.Net.NetworkInformation;

namespace Hygie.Coeur.Surveillance;

/// <summary>
/// Octets reçus et envoyés par seconde, toutes cartes réunies. Seulement des compteurs : ni les adresses, ni les
/// sites, ni le programme en cause ne sont lus.
/// </summary>
public sealed class DebitReseau
{
    private long _instant;
    private Dictionary<string, (long Recu, long Envoye)> _avant = [];

    public (double Recu, double Envoye) Mesurer()
    {
        long maintenant = Stopwatch.GetTimestamp();
        var lu = Compteurs();
        double secondes = _instant == 0 ? 0 : Stopwatch.GetElapsedTime(_instant, maintenant).TotalSeconds;
        double recu = 0, envoye = 0;
        // Carte par carte : une carte qui apparaît ou repart de zéro ne doit pas faire un pic imaginaire.
        if (secondes > 0)
            foreach (var (carte, (r, e)) in lu)
                if (_avant.TryGetValue(carte, out var p))
                    (recu, envoye) = (recu + Math.Max(0, r - p.Recu), envoye + Math.Max(0, e - p.Envoye));
        (_instant, _avant) = (maintenant, lu);
        return secondes > 0 ? (recu / secondes, envoye / secondes) : (0, 0);
    }

    private static Dictionary<string, (long, long)> Compteurs()
    {
        var lu = new Dictionary<string, (long, long)>();
        try
        {
            foreach (var carte in NetworkInterface.GetAllNetworkInterfaces())
            {
                // Les cartes virtuelles (VPN, machines) recomptent ce qui passe déjà par la vraie.
                if (carte.OperationalStatus != OperationalStatus.Up || carte.NetworkInterfaceType is not (NetworkInterfaceType.Ethernet
                        or NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.Wwanpp or NetworkInterfaceType.Wwanpp2)
                    || carte.Description.Contains("Virtual", StringComparison.OrdinalIgnoreCase) || carte.Description.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase)
                    || carte.Description.Contains("TAP-", StringComparison.OrdinalIgnoreCase))
                    continue;
                var s = carte.GetIPStatistics();
                lu[carte.Id] = (s.BytesReceived, s.BytesSent);
            }
        }
        catch (NetworkInformationException) { }
        return lu;
    }
}
