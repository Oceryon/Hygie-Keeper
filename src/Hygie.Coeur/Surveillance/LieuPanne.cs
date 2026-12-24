using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Hygie.Coeur.Surveillance;

/// <summary>
/// Où une coupure a eu lieu, vu de ce PC. Pour le savoir, Hygie demande seulement à la box si elle est là : la question
/// ne sort pas de la maison, et une box qui répond pendant qu'Internet manque met la ligne ou le fournisseur en cause.
/// </summary>
public static class LieuPanne
{
    public const string Ligne = "ligne ou fournisseur", Box = "box", SansFil = "Wi-Fi", Cable = "câble ou box éteinte";

    /// <summary>La phrase à lire pendant la panne ; vide si le lieu n'est pas connu.</summary>
    public static string Phrase(string lieu) => lieu switch
    {
        Ligne => "La box répond : c'est la ligne ou le fournisseur",
        Box => "La box ne répond plus : c'est elle qu'il faut redémarrer",
        SansFil => "Le Wi-Fi est perdu : c'est entre ce PC et la box",
        Cable => "Plus rien au bout du câble : il est débranché, ou la box est éteinte",
        _ => "",
    };

    /// <summary>Le lieu vu le plus souvent pendant la coupure ; à égalité le premier, car redémarrer la box vient après la panne.</summary>
    internal static string Retenir(IEnumerable<string> vus) => vus.Where(v => v.Length > 0).GroupBy(v => v).MaxBy(g => g.Count())?.Key ?? "";
}

/// <param name="Reliee">Faux si le câble ou le Wi-Fi est perdu.</param>
/// <param name="Repond">Nul si personne ne peut être interrogé.</param>
internal sealed record EtatLiaison(bool Reliee, bool SansFil, IPAddress? Box, bool? Repond);

/// <summary>
/// Interroge la box d'une carte réseau. Certaines ne répondent jamais à cette question : leur silence ne prouve rien,
/// Hygie ne les accuse donc que si elles ont déjà répondu quand tout allait bien.
/// </summary>
public sealed class VigieBox
{
    private static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(700);

    private readonly Func<string, IPAddress?, EtatLiaison?> _lire;
    private readonly Dictionary<string, IPAddress> _connues = [];

    public VigieBox() : this(Lire) { }

    internal VigieBox(Func<string, IPAddress?, EtatLiaison?> lire) => _lire = lire;

    /// <summary>Quand tout va bien : retient les box qui répondent.</summary>
    public void Apprendre(IEnumerable<string> cartes)
    {
        foreach (var carte in cartes)
            if (_lire(carte, null) is { Repond: true, Box: { } box })
                _connues[carte] = box;
    }

    /// <summary>Pendant une coupure ; vide si on ne peut rien en dire.</summary>
    public string Situer(string carte)
    {
        var connue = _connues.GetValueOrDefault(carte);
        return _lire(carte, connue) switch
        {
            null => "",
            { Reliee: false, SansFil: true } => LieuPanne.SansFil,
            { Reliee: false } => LieuPanne.Cable,
            { Repond: true } => LieuPanne.Ligne,
            { Repond: false } when connue is not null => LieuPanne.Box,
            _ => "",
        };
    }

    /// <param name="connue">La box d'avant la panne : une box qui redémarre ne donne plus son adresse.</param>
    private static EtatLiaison? Lire(string carte, IPAddress? connue)
    {
        try
        {
            if (NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(c => JournalConnexions.Cle(c.Id) == carte) is not { } trouvee
                || trouvee.NetworkInterfaceType is NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp or NetworkInterfaceType.Loopback)
                return null;
            bool sansFil = trouvee.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
            if (trouvee.OperationalStatus != OperationalStatus.Up)
                return new(false, sansFil, connue, null);
            var box = trouvee.GetIPProperties().GatewayAddresses.Select(g => g.Address).Where(a => !a.Equals(IPAddress.Any) && !a.Equals(IPAddress.IPv6Any))
                .OrderBy(a => a.AddressFamily != AddressFamily.InterNetwork).FirstOrDefault() ?? connue;
            // Hors des adresses privées, ce serait déjà quelqu'un d'autre : la question resterait sans être posée.
            return new(true, sansFil, box, box is not null && EstDeLaMaison(box) ? Repond(box) : null);
        }
        catch (NetworkInformationException) { return null; }
    }

    internal static bool EstDeLaMaison(IPAddress a) => a.AddressFamily == AddressFamily.InterNetworkV6 ? a.IsIPv6LinkLocal || a.IsIPv6UniqueLocal
        : a.GetAddressBytes() is [10, ..] or [172, >= 16 and <= 31, ..] or [192, 168, ..] or [100, >= 64 and <= 127, ..] or [169, 254, ..];

    /// <summary>La box répond-elle ? Nul si l'adresse n'est pas celle d'une box : la question resterait sans être posée.</summary>
    internal static bool? Interroger(IPAddress box) => EstDeLaMaison(box) ? Repond(box) : null;

    private static bool Repond(IPAddress box)
    {
        using var question = new Ping();
        for (int essai = 0; essai < 2; essai++)
            try
            {
                // « Hôte injoignable » vient de ce PC, pas de la box : seul un vrai succès compte.
                if (question.Send(box, (int)Patience.TotalMilliseconds) is { Status: IPStatus.Success } r && r.Address.Equals(box))
                    return true;
            }
            catch (PingException) { }
        return false;
    }
}
