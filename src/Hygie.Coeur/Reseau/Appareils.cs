using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.Coeur.Reseau;

/// <param name="Adresse">Celle de sa carte réseau : elle ne change pas quand la box lui donne une autre adresse IP.</param>
/// <param name="Annonce">Le nom qu'il se donne sur le réseau ; vide s'il n'en dit pas.</param>
public sealed record AppareilReseau(string Ip, string Adresse, string Annonce, bool EstLaBox = false, bool EstCePc = false)
{
    /// <summary>Le deuxième bit du premier octet : une adresse tirée au hasard, que les téléphones changent exprès d'un réseau à l'autre.</summary>
    public bool Changeante => Adresse.Length >= 2 && byte.TryParse(Adresse.AsSpan(0, 2), System.Globalization.NumberStyles.HexNumber, null, out var o) && (o & 2) != 0;
}

/// <summary>Un appareil déjà vu sur ce réseau, et le nom que tu lui as donné.</summary>
public sealed class AppareilConnu
{
    public string Reseau { get; set; } = "";
    public string Adresse { get; set; } = "";
    public string Nom { get; set; } = "";
    public string Annonce { get; set; } = "";
    public DateTime Premier { get; set; }
    public DateTime Dernier { get; set; }
}

/// <param name="Cle">L'adresse de carte de la box : deux maisons ont souvent les mêmes adresses IP, jamais la même box.</param>
/// <param name="Public">Windows ne le dit pas privé.</param>
/// <param name="NomsDIci">Les noms se demandent à la box, pas à un serveur d'Internet, qui recevrait les adresses de la maison.</param>
public sealed record ReseauLocal(string Nom, string Cle, IPAddress Ip, IPAddress Masque, IPAddress Passerelle, string Carte, bool Public, bool NomsDIci = false);

/// <summary>
/// Qui est branché sur le réseau de la maison. Hygie envoie un petit signal à chaque adresse de ce réseau et lit la liste
/// que Windows en tire. Rien ne sort de la maison, et rien ne se fait sans un clic : ailleurs que chez soi, cela ne se fait pas.
/// </summary>
public static class Appareils
{
    public const string Page = "Appareils";

    /// <summary>Mille adresses : au-delà, ce n'est pas une maison.</summary>
    internal const int Maximum = 1022;

    internal static string Carnet { get; set; } = Path.Combine(Produit.Donnees, "appareils.json");

    // --- Le réseau ---

    /// <summary>Le réseau qui porte Internet, s'il est privé ; sinon, la raison de ne pas chercher.</summary>
    public static (ReseauLocal? Reseau, string Refus) Ici()
    {
        if (Entreprise.Gere)
            return (null, "Ce PC est géré par ton entreprise ou ton école : chercher les appareils de son réseau ne se fait pas sans son accord.");
        var carte = NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.GigabitEthernet)
            .Select(n => (Carte: n, Proprietes: n.GetIPProperties()))
            .Select(n => (n.Carte, Ip: n.Proprietes.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork),
                Passerelle: n.Proprietes.GatewayAddresses.Select(g => g.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any))))
            .Where(n => n is { Ip: not null, Passerelle: not null }).OrderByDescending(n => n.Carte.Speed).FirstOrDefault();
        if (carte.Carte is null)
            return (null, "Ce PC n'est relié à aucun réseau.");
        if (!EstPrive(carte.Ip!.Address))
            return (null, "Ce PC est relié directement à Internet, sans box : il n'y a pas de réseau de la maison à regarder.");
        if (Adresses(carte.Ip.Address, carte.Ip.IPv4Mask) is null)
            return (null, "Ce réseau est trop grand pour être celui d'une maison : Hygie ne le parcourt pas.");
        var (nom, publique) = Profil();
        return (new(nom, Box(carte.Passerelle!), carte.Ip.Address, carte.Ip.IPv4Mask, carte.Passerelle!, Ecrire(carte.Carte.GetPhysicalAddress().GetAddressBytes()), publique, DIci(carte.Carte.GetIPProperties().DnsAddresses)), "");
    }

    /// <summary>Windows parle sans cesse à la box : son adresse est toujours dans la table.</summary>
    private static string Box(IPAddress passerelle) => Voisins().FirstOrDefault(v => v.Ip == passerelle.ToString()).Adresse ?? "";

    /// <summary>Vrai s'il faut demander avant de chercher : ce réseau n'est pas dit privé, et personne n'a encore répondu qu'il est à lui.</summary>
    public static bool ADemander(ReseauLocal reseau) => reseau.Public && (reseau.Cle.Length == 0 || Connus(reseau.Cle).Count == 0);

    /// <summary>Les plages que personne n'a sur Internet : 10.x, 172.16 à 172.31, 192.168.x.</summary>
    internal static bool EstPrive(IPAddress ip) => ip.GetAddressBytes() is [var a, var b, _, _] && (a == 10 || a == 172 && b is >= 16 and <= 31 || a == 192 && b == 168);

    /// <summary>Vrai si tous ces serveurs de noms sont à la maison. Un seul au dehors suffit à ne rien demander : Windows choisit lequel il interroge.</summary>
    internal static bool DIci(ICollection<IPAddress> serveurs) => serveurs.Count > 0
        && serveurs.All(s => s.AddressFamily == AddressFamily.InterNetwork ? EstPrive(s) : s.IsIPv6LinkLocal || s.IsIPv6UniqueLocal);

    /// <summary>Toutes les adresses du réseau sauf la première et la dernière, qui ne sont à personne ; nul s'il y en a trop, ou aucune.</summary>
    internal static IReadOnlyList<IPAddress>? Adresses(IPAddress ip, IPAddress masque)
    {
        static uint Lire(IPAddress a) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(a.GetAddressBytes());
        uint m = Lire(masque), debut = Lire(ip) & m, nombre = ~m;
        if ((nombre & nombre + 1) != 0 || nombre < 3 || nombre - 1 > Maximum)
            return null;
        return Enumerable.Range(1, (int)nombre - 1).Select(i =>
        {
            var octets = new byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(octets, debut + (uint)i);
            return new IPAddress(octets);
        }).ToList();
    }

    /// <summary>Son nom, et si Windows le tient pour public. Sans réponse claire, ou s'il y en a plusieurs, il l'est : on demande alors.</summary>
    private static (string Nom, bool Public) Profil()
    {
        const int Branches = 1, Prive = 1;
        try
        {
            var reseaux = new List<(string Nom, bool Public)>();
            foreach (dynamic r in ComposantsWindows.Reseaux().GetNetworks(Branches))
                reseaux.Add(((string)r.GetName(), (int)r.GetCategory() != Prive));
            return reseaux.Count == 1 ? reseaux[0] : ("", reseaux.Count == 0 || reseaux.Any(r => r.Public));
        }
        catch (Exception e) when (ErreurWindows.Est(e) || e is Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { return ("", true); }
    }

    // --- La recherche ---

    public static async Task<(ReseauLocal Reseau, IReadOnlyList<AppareilReseau> Appareils)> ChercherAsync(ReseauLocal reseau, IProgress<double>? avance, CancellationToken jeton)
    {
        var adresses = Adresses(reseau.Ip, reseau.Masque) ?? throw new IOException("Ce réseau est trop grand pour être celui d'une maison.");
        int faits = 0;
        // Beaucoup d'appareils taisent ce signal, mais pour l'envoyer Windows a dû demander leur adresse de carte, et ils y répondent toujours.
        await Parallel.ForEachAsync(adresses, new ParallelOptions { MaxDegreeOfParallelism = 64, CancellationToken = jeton }, async (ip, j) =>
        {
            using var signal = new Ping();
            try { await signal.SendPingAsync(ip, TimeSpan.FromMilliseconds(700), cancellationToken: j); }
            catch (PingException) { }
            avance?.Report((double)Interlocked.Increment(ref faits) / adresses.Count * 0.9);
        });
        var vues = Voisins().Where(v => adresses.Any(a => a.ToString() == v.Ip) && v.Ip != reseau.Ip.ToString()).DistinctBy(v => v.Ip).ToList();
        var noms = await Task.WhenAll(vues.Select(v => reseau.NomsDIci ? NommerAsync(v.Ip, jeton) : Task.FromResult("")));
        var trouves = vues.Zip(noms, (v, n) => new AppareilReseau(v.Ip, v.Adresse, n, EstLaBox: v.Ip == reseau.Passerelle.ToString()))
            .Append(new(reseau.Ip.ToString(), reseau.Carte, Environment.MachineName, EstCePc: true))
            // Une box répond parfois à plusieurs adresses : une carte, un appareil.
            .GroupBy(a => a.Adresse).Select(g => g.OrderByDescending(a => a.EstLaBox).First())
            .OrderByDescending(a => a.EstLaBox).ThenByDescending(a => a.EstCePc).ThenBy(a => a.Ip, Comparer<string>.Create(ComparerIp)).ToList();
        avance?.Report(1);
        Suivi.Noter("appareils", $"{trouves.Count} sur le réseau");
        return (reseau with { Cle = trouves.FirstOrDefault(a => a.EstLaBox)?.Adresse ?? reseau.Passerelle.ToString() }, trouves);
    }

    internal static int ComparerIp(string? a, string? b) => IPAddress.TryParse(a, out var x) && IPAddress.TryParse(b, out var y) ? x.GetAddressBytes().AsSpan().SequenceCompareTo(y.GetAddressBytes()) : string.CompareOrdinal(a, b);

    /// <summary>La box connaît souvent le nom de chacun. Celui qui ne répond pas vite n'en a pas.</summary>
    private static async Task<string> NommerAsync(string ip, CancellationToken jeton)
    {
        try { return Propre((await Dns.GetHostEntryAsync(ip, AddressFamily.Unspecified, jeton).WaitAsync(TimeSpan.FromSeconds(3), jeton)).HostName, ip); }
        catch (Exception e) when (e is SocketException or TimeoutException or ArgumentException) { return ""; }
    }

    /// <summary>« tele-salon.home » devient « tele-salon ». Ce nom vient de l'appareil : il ne porte ni retour à la ligne ni caractère qui se cache.</summary>
    internal static string Propre(string nom, string ip)
    {
        var net = new string(nom.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' or ' ').Take(60).ToArray()).Trim();
        return net.Length == 0 || net == ip || IPAddress.TryParse(net, out _) ? "" : net.Split('.')[0];
    }

    // --- Les appareils connus ---

    /// <summary>
    /// Range ce qui vient d'être vu et rend ceux qui sont nouveaux. La première fois, tout l'est : personne n'est signalé.
    /// </summary>
    public static IReadOnlySet<string> Noter(ReseauLocal reseau, IReadOnlyList<AppareilReseau> vus, DateTime maintenant)
    {
        var connus = Lire();
        var dIci = connus.Where(c => c.Reseau == reseau.Cle).ToDictionary(c => c.Adresse, StringComparer.OrdinalIgnoreCase);
        var nouveaux = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in vus.Where(a => a.Adresse.Length > 0))
        {
            if (!dIci.TryGetValue(a.Adresse, out var connu))
            {
                if (dIci.Count > 0 && !a.EstCePc)
                    nouveaux.Add(a.Adresse);
                connus.Add(connu = new() { Reseau = reseau.Cle, Adresse = a.Adresse, Premier = maintenant });
            }
            connu.Dernier = maintenant;
            if (a.Annonce.Length > 0)
                connu.Annonce = a.Annonce;
        }
        // Un téléphone qui change d'adresse exprès en laisse une derrière lui à chaque fois.
        connus.RemoveAll(c => c.Nom.Length == 0 && maintenant - c.Dernier > TimeSpan.FromDays(180));
        Ecrire(connus);
        return nouveaux;
    }

    public static void Nommer(string reseau, string adresse, string nom)
    {
        var connus = Lire();
        if (connus.FirstOrDefault(c => c.Reseau == reseau && string.Equals(c.Adresse, adresse, StringComparison.OrdinalIgnoreCase)) is not { } connu)
            return;
        connu.Nom = new string(nom.Where(c => !char.IsControl(c)).Take(60).ToArray()).Trim();
        Ecrire(connus);
    }

    public static IReadOnlyList<AppareilConnu> Connus(string reseau) => Lire().Where(c => c.Reseau == reseau).ToList();

    private static List<AppareilConnu> Lire()
    {
        try
        {
            return new FileInfo(Carnet) is { Exists: true, Length: < 1 << 20 }
                ? (JsonSerializer.Deserialize<List<AppareilConnu?>>(File.ReadAllText(Carnet)) ?? []).OfType<AppareilConnu>()
                    .Where(c => c is { Reseau: not null, Adresse.Length: > 0, Nom: not null, Annonce: not null }).DistinctBy(c => (c.Reseau, c.Adresse.ToUpperInvariant())).ToList() : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    private static void Ecrire(List<AppareilConnu> connus) => DossierDonnees.Ecrire(Carnet, JsonSerializer.Serialize(connus));

    // --- La table de Windows ---

    internal static string Ecrire(ReadOnlySpan<byte> adresse)
    {
        var parties = new string[adresse.Length];
        for (int i = 0; i < adresse.Length; i++)
            parties[i] = adresse[i].ToString("X2");
        return string.Join(":", parties);
    }

    private static List<(string Ip, string Adresse)> Voisins()
    {
        // La taille d'une ligne de la table, et la place de chaque champ : MIB_IPNETROW.
        const int Ligne = 24, Statique = 4, Invalide = 2;
        int taille = 0;
        _ = GetIpNetTable(IntPtr.Zero, ref taille, false);
        var tampon = Marshal.AllocHGlobal(taille += 4096);
        try
        {
            var voisins = new List<(string, string)>();
            if (GetIpNetTable(tampon, ref taille, false) != 0)
                return voisins;
            int nombre = Marshal.ReadInt32(tampon);
            for (int i = 0; i < nombre; i++)
            {
                var ligne = tampon + 4 + i * Ligne;
                int longueur = Marshal.ReadInt32(ligne, 4), genre = Marshal.ReadInt32(ligne, 20);
                if (longueur != 6 || genre is Statique or Invalide)
                    continue;
                var carte = new byte[6];
                Marshal.Copy(ligne + 8, carte, 0, 6);
                // Nul : personne n'a répondu. Bit de diffusion : ce n'est pas un appareil.
                if (carte.All(o => o == 0) || (carte[0] & 1) != 0)
                    continue;
                var ip = new byte[4];
                Marshal.Copy(ligne + 16, ip, 0, 4);
                voisins.Add((new IPAddress(ip).ToString(), Ecrire(carte)));
            }
            return voisins;
        }
        finally { Marshal.FreeHGlobal(tampon); }
    }

    [DllImport("iphlpapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GetIpNetTable(IntPtr table, ref int taille, bool trier);
}
