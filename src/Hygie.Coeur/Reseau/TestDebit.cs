using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.NetworkInformation;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Reseau;

/// <summary>Un test de débit. Débits en mégabits par seconde, latences en millisecondes.</summary>
/// <param name="LatenceEnCharge">Latence mesurée pendant la descente : ce que ressent un appel vidéo quand un téléchargement tourne.</param>
/// <param name="Serveur">Code du centre de Cloudflare qui a répondu (« CDG » : Paris) ; jamais l'adresse IP.</param>
/// <param name="Liaison">« câble » ou « Wi-Fi », au moment du test.</param>
/// <param name="Octets">Données échangées par le test, dans les deux sens.</param>
public sealed record ResultatDebit(DateTime Date, double Descente, double Montee, double Latence, double Gigue, double LatenceEnCharge, string Serveur, string Liaison, long Octets)
{
    /// <summary>Ce que la latence gagne quand la ligne est pleine.</summary>
    public double Engorgement => Math.Max(0, LatenceEnCharge - Latence);
}

/// <summary>Ce que le test est en train de mesurer, et la valeur du moment.</summary>
public sealed record EtapeDebit(string Etape, double Valeur, double Part);

/// <summary>Durées des phases ; les tests les raccourcissent.</summary>
public sealed record DureesDebit(int Pings, TimeSpan Descente, TimeSpan Montee, TimeSpan Chauffe)
{
    public static DureesDebit Normales { get; } = new(12, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(2));
}

/// <summary>
/// Test de débit, lancé seulement sur un clic. Il échange des données factices avec speed.cloudflare.com, comme les
/// tests en ligne : Cloudflare voit l'adresse IP de la box, rien d'autre ne part du PC. Hygie s'y présente sous son nom.
/// Plusieurs flux à la fois, et la première seconde de chaque phase écartée : un flux seul et le démarrage lent de TCP
/// sous-estimeraient une connexion rapide.
/// </summary>
public static class TestDebit
{
    public const string Hote = "https://speed.cloudflare.com";
    private const int Flux = 6;
    private const int MorceauDescente = 25_000_000;
    private const int MorceauMontee = 4_000_000;

    public static async Task<ResultatDebit> MesurerAsync(HttpMessageHandler? gestionnaire, DureesDebit durees, IProgress<EtapeDebit>? avance, CancellationToken jeton)
    {
        using var client = gestionnaire is null
            ? new HttpClient(new SocketsHttpHandler { MaxConnectionsPerServer = Flux + 2, AutomaticDecompression = DecompressionMethods.None })
            : new HttpClient(gestionnaire, disposeHandler: false);
        client.Timeout = TimeSpan.FromSeconds(30);
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Hygie", Produit.Version));
        long octets = 0;

        // Latence au repos. La première question ouvre la connexion chiffrée : elle ne compte pas.
        var pings = new List<double>();
        string serveur = "";
        for (int i = 0; i <= durees.Pings; i++)
        {
            var (duree, colo) = await PingAsync(client, jeton);
            serveur = colo ?? serveur;
            if (i > 0)
                pings.Add(duree);
            avance?.Report(new("Latence", Mediane(pings.DefaultIfEmpty(duree).ToList()), 0.1 * i / durees.Pings));
        }

        // Descente, avec la latence mesurée pendant qu'elle remplit la ligne.
        var enCharge = new List<double>();
        using (var finPings = CancellationTokenSource.CreateLinkedTokenSource(jeton))
        {
            var sondes = Task.Run(async () =>
            {
                while (!finPings.IsCancellationRequested)
                {
                    try
                    {
                        await Task.Delay(300, finPings.Token);
                        var (d, _) = await PingAsync(client, finPings.Token);
                        lock (enCharge)
                            enCharge.Add(d);
                    }
                    catch (OperationCanceledException) { }
                    catch (HttpRequestException) { }
                }
            }, CancellationToken.None);
            var (descente, recus) = await PhaseAsync(durees.Descente, durees.Chauffe, jeton, (compteur, fin) => DescendreAsync(client, compteur, fin),
                v => avance?.Report(new("Descente", v.Mbps, 0.1 + 0.5 * v.Part)));
            finPings.Cancel();
            await sondes;
            octets += recus;
            avance?.Report(new("Descente", descente, 0.6));

            var (montee, envoyes) = await PhaseAsync(durees.Montee, durees.Chauffe, jeton, (compteur, fin) => MonterAsync(client, compteur, fin),
                v => avance?.Report(new("Montée", v.Mbps, 0.6 + 0.4 * v.Part)));
            octets += envoyes;
            jeton.ThrowIfCancellationRequested();
            return new(DateTime.Now, Math.Round(descente, 1), Math.Round(montee, 1), Math.Round(Mediane(pings), 1), Math.Round(Gigue(pings), 1),
                Math.Round(enCharge.Count == 0 ? Mediane(pings) : Mediane(enCharge), 1), serveur, Liaison(), octets);
        }
    }

    /// <summary>Temps d'aller-retour d'une question vide, moins le temps que le serveur dit avoir pris.</summary>
    private static async Task<(double Ms, string? Colo)> PingAsync(HttpClient client, CancellationToken jeton)
    {
        long depart = Stopwatch.GetTimestamp();
        using var r = await client.GetAsync($"{Hote}/__down?bytes=0", HttpCompletionOption.ResponseHeadersRead, jeton);
        double ms = Stopwatch.GetElapsedTime(depart).TotalMilliseconds;
        r.EnsureSuccessStatusCode();
        double serveur = r.Headers.TryGetValues("Server-Timing", out var t) ? DureeServeur(string.Join(",", t)) : 0;
        string? colo = r.Headers.TryGetValues("colo", out var c) || r.Headers.TryGetValues("cf-meta-colo", out c) ? c.FirstOrDefault() : null;
        return (Math.Max(0.1, ms - serveur), colo);
    }

    /// <summary>
    /// « cfSpeedEdge;dur=3, cfSpeedWorker;dur=257 » : la part du serveur dans le temps mesuré, toutes étapes réunies. Le
    /// programme qui répond chez Cloudflare met parfois plusieurs centaines de millisecondes à démarrer : sans le retirer,
    /// la latence et sa variation seraient celles du serveur, pas de la ligne (vu le 20/12/2026).
    /// </summary>
    internal static double DureeServeur(string entete)
    {
        double total = 0;
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(entete, @"(?<![a-z])dur=([0-9.]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            if (double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                total += d;
        return total;
    }

    /// <summary>
    /// Fait tourner <see cref="Flux"/> flux jusqu'à la fin de la phase, puis rend le débit compté après la chauffe et le
    /// total des octets échangés.
    /// </summary>
    private static async Task<(double Mbps, long Octets)> PhaseAsync(TimeSpan duree, TimeSpan chauffe, CancellationToken jeton,
        Func<Compteur, CancellationToken, Task> flux, Action<(double Mbps, double Part)> montrer)
    {
        var compteur = new Compteur();
        using var fin = CancellationTokenSource.CreateLinkedTokenSource(jeton);
        fin.CancelAfter(duree);
        long depart = Stopwatch.GetTimestamp();
        var taches = Enumerable.Range(0, Flux).Select(_ => Task.Run(async () =>
        {
            while (!fin.IsCancellationRequested)
                try { await flux(compteur, fin.Token); }
                catch (OperationCanceledException) { }
                catch (Exception e) when (e is HttpRequestException or IOException) { await Task.Delay(200, CancellationToken.None); }
        }, CancellationToken.None)).ToList();
        long apresChauffe = -1, octetsChauffe = 0;
        while (!fin.IsCancellationRequested)
        {
            try { await Task.Delay(250, fin.Token); }
            catch (OperationCanceledException) { break; }
            var ecoule = Stopwatch.GetElapsedTime(depart);
            if (apresChauffe < 0 && ecoule >= chauffe)
                (apresChauffe, octetsChauffe) = (Stopwatch.GetTimestamp(), compteur.Octets);
            if (apresChauffe >= 0)
                montrer((Mbps(compteur.Octets - octetsChauffe, Stopwatch.GetElapsedTime(apresChauffe)), ecoule / duree));
        }
        await Task.WhenAll(taches);
        jeton.ThrowIfCancellationRequested();
        var mesure = apresChauffe < 0 ? Stopwatch.GetElapsedTime(depart) : Stopwatch.GetElapsedTime(apresChauffe);
        return (Mbps(compteur.Octets - octetsChauffe, mesure), compteur.Octets);
    }

    private static async Task DescendreAsync(HttpClient client, Compteur compteur, CancellationToken fin)
    {
        using var r = await client.GetAsync($"{Hote}/__down?bytes={MorceauDescente}", HttpCompletionOption.ResponseHeadersRead, fin);
        r.EnsureSuccessStatusCode();
        await using var flux = await r.Content.ReadAsStreamAsync(fin);
        var tampon = new byte[64 * 1024];
        int lus;
        while ((lus = await flux.ReadAsync(tampon, fin)) > 0)
            compteur.Ajouter(lus);
    }

    private static async Task MonterAsync(HttpClient client, Compteur compteur, CancellationToken fin)
    {
        using var r = await client.PostAsync($"{Hote}/__up", new ContenuCompte(MorceauMontee, compteur), fin);
        r.EnsureSuccessStatusCode();
    }

    internal static double Mbps(long octets, TimeSpan duree) => duree.TotalSeconds <= 0 ? 0 : octets * 8 / duree.TotalSeconds / 1_000_000;

    internal static double Mediane(IReadOnlyList<double> valeurs)
    {
        if (valeurs.Count == 0)
            return 0;
        var tries = valeurs.Order().ToList();
        return tries.Count % 2 == 1 ? tries[tries.Count / 2] : (tries[tries.Count / 2 - 1] + tries[tries.Count / 2]) / 2;
    }

    /// <summary>Écart moyen entre deux mesures qui se suivent : ce qui hache un appel, plus que la latence elle-même.</summary>
    internal static double Gigue(IReadOnlyList<double> valeurs) =>
        valeurs.Count < 2 ? 0 : valeurs.Zip(valeurs.Skip(1)).Average(p => Math.Abs(p.Second - p.First));

    /// <summary>La carte qui porte la route vers Internet : celle qui a une passerelle, la plus rapide d'abord.</summary>
    private static string Liaison()
    {
        try
        {
            var carte = NetworkInterface.GetAllNetworkInterfaces()
                .Where(c => c.OperationalStatus == OperationalStatus.Up && c.GetIPProperties().GatewayAddresses.Count > 0
                    && c.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.Wireless80211)
                .OrderByDescending(c => c.Speed).FirstOrDefault();
            return carte?.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "Wi-Fi" : carte is null ? "" : "câble";
        }
        catch (NetworkInformationException) { return ""; }
    }

    private sealed class Compteur
    {
        private long _octets;
        public long Octets => Interlocked.Read(ref _octets);
        public void Ajouter(long n) => Interlocked.Add(ref _octets, n);
    }

    /// <summary>Des octets sans signification, comptés au fur et à mesure qu'ils partent.</summary>
    private sealed class ContenuCompte(int taille, Compteur compteur) : HttpContent
    {
        private static readonly byte[] Bloc = RandomNumberGenerator(64 * 1024);

        private static byte[] RandomNumberGenerator(int n)
        {
            var b = new byte[n];
            Random.Shared.NextBytes(b);
            return b;
        }

        protected override async Task SerializeToStreamAsync(Stream flux, TransportContext? contexte, CancellationToken jeton)
        {
            for (int reste = taille; reste > 0; reste -= Bloc.Length)
            {
                int n = Math.Min(reste, Bloc.Length);
                await flux.WriteAsync(Bloc.AsMemory(0, n), jeton);
                compteur.Ajouter(n);
            }
        }

        protected override Task SerializeToStreamAsync(Stream flux, TransportContext? contexte) => SerializeToStreamAsync(flux, contexte, CancellationToken.None);

        protected override bool TryComputeLength(out long longueur)
        {
            longueur = taille;
            return true;
        }
    }
}

/// <summary>Les tests passés, dans debits.tsv : de quoi comparer une heure ou un jour à l'habitude.</summary>
public static class HistoriqueDebit
{
    public static string Fichier { get; set; } = Path.Combine(Produit.Donnees, "debits.tsv");

    public static void Ajouter(ResultatDebit r) => DossierDonnees.Ajouter(Fichier, string.Join('\t',
        r.Date.ToString("s", CultureInfo.InvariantCulture), Texte(r.Descente), Texte(r.Montee), Texte(r.Latence), Texte(r.Gigue), Texte(r.LatenceEnCharge),
        r.Serveur, r.Liaison, r.Octets.ToString(CultureInfo.InvariantCulture)) + "\n");

    public static IReadOnlyList<ResultatDebit> Lire()
    {
        try
        {
            return !File.Exists(Fichier) ? [] : File.ReadLines(Fichier).Select(Ligne).OfType<ResultatDebit>().OrderBy(r => r.Date).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    internal static ResultatDebit? Ligne(string ligne)
    {
        var c = ligne.Split('\t');
        return c.Length >= 9 && DateTime.TryParse(c[0], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            && Nombre(c[1]) is { } d && Nombre(c[2]) is { } m && Nombre(c[3]) is { } l && Nombre(c[4]) is { } g && Nombre(c[5]) is { } lc
            && long.TryParse(c[8], CultureInfo.InvariantCulture, out var o)
            ? new(date, d, m, l, g, lc, c[6], c[7], o) : null;
    }

    private static string Texte(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);

    private static double? Nombre(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    /// <summary>
    /// Ce qu'un test veut dire, dit simplement. Rien d'un classement : une connexion lente n'est pas « mauvaise » si elle
    /// suffit. Seulement ce qui s'explique et sur quoi on peut agir.
    /// </summary>
    public static IReadOnlyList<string> Avis(ResultatDebit r, IReadOnlyList<ResultatDebit> avant, long? lienFilaire)
    {
        var avis = new List<string>();
        var habituels = avant.Where(a => a.Date < r.Date).TakeLast(20).ToList();
        if (habituels.Count >= 3)
        {
            double habitude = TestDebit.Mediane(habituels.Select(a => a.Descente).ToList());
            if (r.Descente < habitude * 0.6)
                avis.Add($"Plus lent que d'habitude : {Mbits(r.Descente)} contre {Mbits(habitude)} d'ordinaire. Un téléchargement en cours sur un autre appareil, ou l'heure de pointe chez l'opérateur, l'expliquent le plus souvent.");
        }
        if (r.Engorgement >= 100)
            avis.Add($"La latence passe de {r.Latence:0} à {r.LatenceEnCharge:0} ms quand la ligne est pleine : un appel vidéo ou un jeu hachent pendant un gros téléchargement. C'est la box qui laisse s'empiler les paquets ; certaines savent l'éviter (réglage « SQM » ou « QoS »).");
        if (r.Liaison == "câble" && lienFilaire is { } lien && lien <= 100_000_000 && r.Descente >= lien / 1e6 * 0.8)
            avis.Add("La carte réseau est reliée à 100 Mbit/s seulement, et le test bute dessus : un câble abîmé ou ancien (catégorie 5), ou une prise de la box limitée, plafonnent tout.");
        else if (r.Liaison == "Wi-Fi")
            avis.Add("Le test passe par le Wi-Fi : le signal, les murs et les voisins comptent autant que l'abonnement. Un câble donne en général plus, et une latence plus stable.");
        if (r.Gigue >= 30)
            avis.Add($"La latence varie beaucoup d'une mesure à l'autre ({r.Gigue:0} ms en moyenne) : les appels peuvent hacher même quand le débit suffit.");
        return avis;
    }

    /// <summary>Les centres de Cloudflare les plus proches, par leur code d'aéroport.</summary>
    public static string Lieu(string colo) => colo.ToUpperInvariant() switch
    {
        "CDG" => "Paris", "MRS" => "Marseille", "LYS" => "Lyon", "BOD" => "Bordeaux", "TLS" => "Toulouse", "NCE" => "Nice",
        "MXP" => "Milan", "FCO" => "Rome", "FRA" => "Francfort", "DUS" => "Düsseldorf", "MUC" => "Munich", "HAM" => "Hambourg",
        "AMS" => "Amsterdam", "BRU" => "Bruxelles", "LUX" => "Luxembourg", "ZRH" => "Zurich", "GVA" => "Genève", "LHR" => "Londres",
        "MAD" => "Madrid", "BCN" => "Barcelone", "LIS" => "Lisbonne", "VIE" => "Vienne", "WAW" => "Varsovie", "ARN" => "Stockholm",
        "" => "",
        var autre => autre,
    };

    public static string Mbits(double mbps) => mbps >= 100 ? $"{mbps:0} Mbit/s" : $"{mbps:0.#} Mbit/s";
}
