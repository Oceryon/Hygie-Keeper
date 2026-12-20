using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Surveillance;

/// <summary>Là où vise l'antenne, en degrés : azimut depuis le nord, hauteur au-dessus de l'horizon.</summary>
public sealed record Orientation(double Azimut, double Hauteur)
{
    /// <summary>Angle entre les deux directions, dans le ciel : près de la verticale, un grand écart d'azimut ne pèse presque rien.</summary>
    public double Ecart(Orientation autre)
    {
        double a = Radians(Hauteur), b = Radians(autre.Hauteur), d = Radians(Azimut - autre.Azimut);
        return double.RadiansToDegrees(Math.Acos(Math.Clamp(Math.Sin(a) * Math.Sin(b) + Math.Cos(a) * Math.Cos(b) * Math.Cos(d), -1, 1)));
    }

    /// <summary>De combien tourner pour rejoindre l'autre ; positif dans le sens des aiguilles d'une montre, vu du dessus.</summary>
    public double Rotation(Orientation autre) => Math.IEEERemainder(autre.Azimut - Azimut, 360);

    private static double Radians(double degres) => double.DegreesToRadians(degres);
}

/// <param name="Voulue">Là où Starlink voudrait qu'elle vise ; nul si elle ne le dit pas.</param>
/// <param name="Fiable">Faux tant qu'elle cherche encore sa propre position, après un redémarrage par exemple.</param>
/// <param name="Motorisee">Elle s'oriente seule : qu'elle bouge ne veut alors rien dire.</param>
/// <param name="Alertes">Ce dont elle se plaint elle-même.</param>
/// <param name="Masque">Part du ciel que l'antenne voit masquée (arbre, toit), de 0 à 1 ; nulle si elle ne l'a pas encore mesurée.</param>
/// <param name="Latence">Aller-retour jusqu'à la station de Starlink, en millisecondes.</param>
/// <param name="Pertes">Part des questions de l'antenne restées sans réponse, de 0 à 1.</param>
public sealed record EtatAntenne(Orientation Vise, Orientation? Voulue, bool Fiable, bool Motorisee, IReadOnlyList<string> Alertes,
    double? Masque = null, double? Latence = null, double? Pertes = null);

public sealed record CoupureAntenne(DateTime Debut, TimeSpan Duree, string Cause);

/// <summary>
/// Demande son état à une antenne Starlink, qui répond sur le réseau local à l'adresse 192.168.100.1. En lecture
/// seulement : aucun réglage, et jamais sa position géographique. Cet accès n'est pas officiel ; s'il disparaît,
/// tout rend simplement « rien ».
/// </summary>
public sealed class AntenneStarlink : IDisposable
{
    private const string Adresse = "http://192.168.100.1:9200/SpaceX.API.Device.Device/Handle";

    // Numéros des champs, tels que l'antenne les décrit elle-même à qui le lui demande.
    private const int DemanderEtat = 1004, DemanderHistorique = 1007, ReponseEtat = 2004, ReponseHistorique = 2006;

    /// <summary>Quatre routeurs au plus : sans antenne, la question se perd à la maison au lieu de partir chez l'opérateur.</summary>
    private const short Portee = 4;

    private static readonly (int Champ, string Texte)[] Plaintes =
    [
        (1, "moteurs bloqués"), (2, "arrêt pour surchauffe"), (3, "surchauffe, débit réduit"), (5, "mât trop penché"),
        (6, "câble réseau trop lent"), (17, "signal plus faible que prévu"), (20, "eau détectée dans l'antenne"), (21, "eau détectée dans le routeur"),
    ];

    private readonly HttpClient _client = new(new SocketsHttpHandler
    {
        UseProxy = false,
        AllowAutoRedirect = false,
        ConnectTimeout = TimeSpan.FromSeconds(2),
        PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
        ConnectCallback = async (contexte, arret) =>
        {
            var prise = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true, Ttl = Portee };
            try { await prise.ConnectAsync(contexte.DnsEndPoint, arret).ConfigureAwait(false); }
            catch { prise.Dispose(); throw; }
            return new NetworkStream(prise, ownsSocket: true);
        },
    })
    { Timeout = TimeSpan.FromSeconds(5), MaxResponseContentBufferSize = 4 << 20 };

    /// <summary>Vrai si une antenne a déjà répondu sur ce PC : sans elle, Hygie n'en parle nulle part.</summary>
    public static bool EstConnue => File.Exists(Path.Combine(Supervision.JournalSupervision.DossierParDefaut, "reperes", "antenne.json"));

    /// <summary>Dernière réponse reçue ; nul si elle n'a jamais répondu.</summary>
    public DateTime? Vue { get; private set; }

    /// <summary>Plus personne ne la suit : elle redevient inconnue, et on ne lui demande plus rien.</summary>
    public void Oublier() => Vue = null;

    /// <summary>Nul si aucune antenne ne répond.</summary>
    public EtatAntenne? Lire() => Demander(DemanderEtat, ReponseEtat, Etat);

    /// <summary>Les dernières coupures qu'elle a notées, jusqu'à mille ; nul si elle ne répond pas.</summary>
    public IReadOnlyList<CoupureAntenne>? Coupures() => Demander(DemanderHistorique, ReponseHistorique, Historique);

    private T? Demander<T>(int demande, int reponse, Func<Protobuf, T> lire) where T : class
    {
        try
        {
            using var question = new HttpRequestMessage(HttpMethod.Post, Adresse)
            {
                Version = HttpVersion.Version20,
                VersionPolicy = HttpVersionPolicy.RequestVersionExact,
                Content = new ByteArrayContent(Question(demande)) { Headers = { ContentType = new MediaTypeHeaderValue("application/grpc") } },
            };
            question.Headers.TE.Add(new TransferCodingWithQualityHeaderValue("trailers"));
            using var retour = _client.SendAsync(question).GetAwaiter().GetResult();
            var octets = retour.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
            if (Contenu(octets)?.Message(reponse) is not { } message)
                return null;
            var lu = lire(message);
            Vue = DateTime.Now;
            return lu;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or SocketException or InvalidDataException) { return null; }
    }

    /// <summary>Un message vide dans le champ demandé, précédé de sa longueur.</summary>
    internal static byte[] Question(int champ)
    {
        var message = new List<byte>();
        for (uint cle = (uint)champ << 3 | 2; ; cle >>= 7)
        {
            message.Add((byte)(cle < 128 ? cle : cle & 127 | 128));
            if (cle < 128)
                break;
        }
        message.Add(0);
        return [0, 0, 0, 0, (byte)message.Count, .. message];
    }

    internal static Protobuf? Contenu(byte[] reponse)
    {
        if (reponse.Length < 5 || reponse[0] != 0)
            return null;
        int longueur = BinaryPrimitives.ReadInt32BigEndian(reponse.AsSpan(1));
        return longueur < 0 || longueur > reponse.Length - 5 ? null : new Protobuf(reponse.AsMemory(5, longueur));
    }

    internal static EtatAntenne Etat(Protobuf m)
    {
        var alignement = m.Message(1027);
        var vise = new Orientation(m.Decimal(1011), m.Decimal(1012));
        var voulue = alignement is null ? null : new Orientation(alignement.Decimal(8), alignement.Decimal(9));
        var alertes = m.Message(1005) is { } a ? Plaintes.Where(p => a.Vrai(p.Champ)).Select(p => p.Texte).ToList() : [];
        // Champs de dish_get_status : 1003 pertes, 1004 obstructions (1 : part masquée), 1009 latence.
        var masque = m.Message(1004)?.Decimal(1);
        float latence = m.Decimal(1009);
        return new(vise, voulue is null or { Azimut: 0, Hauteur: 0 } ? null : voulue, alignement?.Nombre(6) == 2 && vise is not { Azimut: 0, Hauteur: 0 },
            Motorisee: m.Nombre(1023) == 1, alertes, masque is >= 0 and <= 1 ? masque : null, latence is > 0 and < 10_000 ? latence : null,
            m.Decimal(1003) is var pertes and >= 0 and <= 1 ? pertes : null);
    }

    internal static IReadOnlyList<CoupureAntenne> Historique(Protobuf m) =>
        m.Messages(1009).Select(c => new CoupureAntenne(Heure(c.Nombre(2)), TimeSpan.FromTicks((long)(c.Nombre(3) / 100)), Cause((int)c.Nombre(1)))).ToList();

    /// <summary>Elle compte en nanosecondes depuis le 6 janvier 1980, à l'heure du GPS : dix-huit secondes d'avance sur la nôtre.</summary>
    internal static DateTime Heure(ulong nanosecondes) =>
        new DateTime(1980, 1, 6, 0, 0, 0, DateTimeKind.Utc).AddTicks((long)(nanosecondes / 100)).AddSeconds(-18).ToLocalTime();

    private static string Cause(int numero) => numero switch
    {
        1 => "redémarrage de l'antenne",
        2 => "antenne repliée",
        3 => "surchauffe de l'antenne",
        4 => "attente d'un créneau de Starlink",
        5 => "aucun satellite en vue",
        6 => "obstacle devant l'antenne",
        7 => "signal des satellites perdu",
        8 => "réseau de Starlink sans réponse",
        9 => "antenne en mouvement",
        10 => "vérification du câble",
        11 => "veille programmée",
        13 => "recherche des satellites",
        14 => "émission suspendue",
        _ => "",
    };

    public void Dispose() => _client.Dispose();
}
