using System.Buffers;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Securite;

/// <summary>Les versions d'un produit qu'une faille touche. <paramref name="Exacte"/> : une seule version, sans plage.</summary>
internal sealed record Plage(string Produit, bool Esr, string Exacte, string Des, string Apres, string Jusqua, string Avant);

/// <summary>Une faille publiée. <paramref name="Gravite"/> : note CVSS de 0 à 10, nulle si elle n'a pas encore été notée.</summary>
internal sealed record FaillePubliee(string Id, double? Gravite, DateTime Date, IReadOnlyList<Plage> Plages);

/// <summary>Où en est la base gardée sur ce PC.</summary>
public sealed record EtatBase(DateTime Complete, DateTime Fraiche, int Failles, int Exploitees);

/// <summary>La base n'a pas pu être prise ou lue ; le message s'affiche tel quel.</summary>
public sealed class ErreurBase(string message, Exception? cause = null) : Exception(message, cause);

/// <summary>
/// Les failles publiées, prises au NIST (la base américaine NVD) et à la CISA (celles qui servent vraiment à attaquer).
/// La base est téléchargée en entier, et comparée ici : personne n'apprend quels programmes sont installés sur ce PC.
/// </summary>
public sealed partial class BaseFailles(string? dossier = null, HttpMessageHandler? reseau = null)
{
    private const string Nvd = "https://nvd.nist.gov/feeds/json/cve/2.0/nvdcve-2.0-";
    private const string Cisa = "https://www.cisa.gov/sites/default/files/feeds/known_exploited_vulnerabilities.json";

    /// <summary>Années gardées, celle en cours comprise. Plus ancien, un programme encore touché l'est aussi par plus récent.</summary>
    private const int Annees = 3;

    /// <summary>Le fichier des changements couvre huit jours : au-delà, il en manquerait.</summary>
    private static readonly TimeSpan Couverture = TimeSpan.FromDays(7);

    /// <summary>Très au-dessus de la réalité (650 Mo par an, déplié) : arrête une réponse qui ne finirait pas.</summary>
    private const long DeplieMax = 4L << 30;

    /// <summary>Le même garde-fou pour une seule faille, et pour la liste de la CISA : elles tiennent en mémoire d'un bloc.</summary>
    internal const int ElementMax = 64 << 20;

    private readonly string _dossier = dossier ?? Path.Combine(Produit.Donnees, "securite");

    private string Failles => Path.Combine(_dossier, "failles.gz");
    private string Exploitees => Path.Combine(_dossier, "exploitees.txt");
    private string Suivi => Path.Combine(_dossier, "etat.json");

    /// <summary>Nul tant que la base n'a jamais été prise, ou si elle est abîmée.</summary>
    public EtatBase? Etat()
    {
        try { return File.Exists(Failles) && File.Exists(Exploitees) ? JsonSerializer.Deserialize<EtatBase>(File.ReadAllText(Suivi)) : null; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Vrai si la prochaine mise à jour reprend tout (une centaine de mégaoctets) au lieu des seuls changements (sept).</summary>
    public bool ToutReprendre(DateTime maintenant) => Etat() is not { } e || maintenant - e.Fraiche > Couverture || e.Fraiche > maintenant || e.Complete.Year < maintenant.Year;

    /// <exception cref="ErreurBase">Pas de réponse, ou une réponse illisible. La base d'avant reste en place.</exception>
    public async Task<EtatBase> MettreAJourAsync(DateTime maintenant, IProgress<string>? avance = null, CancellationToken jeton = default)
    {
        try
        {
            using var client = reseau is null ? new HttpClient() : new HttpClient(reseau, disposeHandler: false);
            client.Timeout = TimeSpan.FromMinutes(30);
            client.MaxResponseContentBufferSize = ElementMax;
            client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Hygie", null));

            bool tout = ToutReprendre(maintenant);
            // Les changements se lisent en dernier : ce qu'ils disent remplace ce que disent les années.
            var changees = new Dictionary<string, FaillePubliee?>();
            avance?.Report("Derniers changements…");
            await foreach (var (id, faille) in LireAsync(client, "modified", jeton))
                changees[id] = faille;

            Directory.CreateDirectory(_dossier);
            var temporaire = Failles + ".tmp";
            int nombre = 0;
            await using (var fichier = DossierDonnees.Ouvrir(temporaire))
            {
                fichier.SetLength(0);
                await using var serre = new GZipStream(fichier, CompressionLevel.Optimal);
                await using var ecriture = new StreamWriter(serre, new UTF8Encoding(false));
                void Ecrire(FaillePubliee? faille)
                {
                    if (faille is null)
                        return;
                    ecriture.WriteLine(Ligne(faille));
                    nombre++;
                }
                if (tout)
                    for (int annee = maintenant.Year - Annees + 1; annee <= maintenant.Year; annee++)
                    {
                        avance?.Report($"Failles de {annee}…");
                        try
                        {
                            await foreach (var (id, faille) in LireAsync(client, $"{annee}", jeton))
                                if (!changees.ContainsKey(id))
                                    Ecrire(faille);
                        }
                        // Aux premiers jours de janvier, l'année n'a pas encore son fichier.
                        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound && annee == maintenant.Year) { }
                    }
                else
                    foreach (var ligne in Lignes())
                        if (!changees.ContainsKey(ligne[..ligne.IndexOf('\t')]))
                        {
                            ecriture.WriteLine(ligne);
                            nombre++;
                        }
                foreach (var faille in changees.Values)
                    Ecrire(faille);
            }

            avance?.Report("Failles utilisées par des attaquants…");
            var exploitees = LireExploitees(await client.GetByteArrayAsync(Cisa, jeton));
            if (nombre == 0 || exploitees.Count == 0)
                throw new ErreurBase("La base de failles reçue est vide : l'ancienne reste en place.");
            Remplacer(Exploitees, string.Join('\n', exploitees.Select(e => $"{e.Key}\t{(e.Value ? "1" : "0")}")));
            File.Move(temporaire, Failles, overwrite: true);
            var etat = new EtatBase(tout ? maintenant : Etat()?.Complete ?? maintenant, maintenant, nombre, exploitees.Count);
            Remplacer(Suivi, JsonSerializer.Serialize(etat));
            return etat;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or InvalidDataException or KeyNotFoundException or InvalidOperationException or FormatException
            || e is OperationCanceledException && !jeton.IsCancellationRequested)
        {
            throw new ErreurBase("Le NIST ou la CISA ne répondent pas comme prévu. Vérifie ta connexion, ou réessaie plus tard.", e);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ErreurBase($"La base de failles n'a pas pu être enregistrée : {e.Message}", e);
        }
    }

    private static void Remplacer(string fichier, string texte)
    {
        DossierDonnees.Ecrire(fichier + ".tmp", texte);
        File.Move(fichier + ".tmp", fichier, overwrite: true);
    }

    private static async IAsyncEnumerable<(string Id, FaillePubliee? Faille)> LireAsync(HttpClient client, string partie,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken jeton)
    {
        using var reponse = await client.GetAsync($"{Nvd}{partie}.json.gz", HttpCompletionOption.ResponseHeadersRead, jeton);
        reponse.EnsureSuccessStatusCode();
        await using var deplie = new GZipStream(await reponse.Content.ReadAsStreamAsync(jeton), CompressionMode.Decompress);
        await foreach (var element in ElementsAsync(deplie, "vulnerabilities", jeton))
            using (element)
                if (Interpreter(element.RootElement.GetProperty("cve")) is { Id: not null } lue)
                    yield return lue;
    }

    /// <summary>Les éléments d'un tableau à la racine du document, un par un : un an de failles ne tient pas en mémoire.</summary>
    internal static async IAsyncEnumerable<JsonDocument> ElementsAsync(Stream source, string tableau, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken jeton = default)
    {
        var tampon = new byte[1 << 20];
        int plein = 0;
        long total = 0;
        bool dedans = false, fini = false;
        var etat = new JsonReaderState();
        var prets = new List<JsonDocument>();
        while (!fini)
        {
            int lus = await source.ReadAtLeastAsync(tampon.AsMemory(plein), tampon.Length - plein, throwOnEndOfStream: false, jeton);
            bool dernier = lus < tampon.Length - plein;
            plein += lus;
            if ((total += lus) > DeplieMax)
                throw new InvalidDataException("Réponse sans fin.");
            int consommes = Avancer(tampon.AsSpan(0, plein), dernier);
            foreach (var document in prets)
                yield return document;
            prets.Clear();
            if (dernier && !fini)
                throw new InvalidDataException("Réponse coupée avant la fin.");
            tampon.AsSpan(consommes, plein - consommes).CopyTo(tampon);
            plein -= consommes;
            // Un seul élément plus grand que le tampon.
            if (plein == tampon.Length && plein >= ElementMax)
                throw new InvalidDataException("Un élément sans fin.");
            if (plein == tampon.Length)
                Array.Resize(ref tampon, tampon.Length * 2);
        }

        int Avancer(ReadOnlySpan<byte> octets, bool dernier)
        {
            var lecteur = new Utf8JsonReader(octets, dernier, etat);
            while (true)
            {
                var avant = lecteur;
                if (!lecteur.Read())
                    break;
                if (!dedans)
                {
                    if (lecteur.TokenType == JsonTokenType.PropertyName && lecteur.CurrentDepth == 1)
                    {
                        bool bon = lecteur.ValueTextEquals(tableau);
                        if (!bon ? !lecteur.TrySkip() : !lecteur.Read())
                        {
                            lecteur = avant;
                            break;
                        }
                        dedans = bon;
                    }
                    continue;
                }
                if (lecteur.TokenType == JsonTokenType.EndArray)
                {
                    fini = true;
                    break;
                }
                if (!JsonDocument.TryParseValue(ref lecteur, out var document))
                {
                    lecteur = avant;
                    break;
                }
                prets.Add(document);
            }
            etat = lecteur.CurrentState;
            return (int)lecteur.BytesConsumed;
        }
    }

    [GeneratedRegex(@"^CVE-\d{4}-\d{4,9}$")]
    private static partial Regex Identifiant();

    /// <summary>Nulle pour une faille qui ne concerne aucun logiciel de Windows, retirée, ou contestée par l'éditeur.</summary>
    internal static (string Id, FaillePubliee? Faille) Interpreter(JsonElement cve)
    {
        var id = cve.GetProperty("id").GetString()!;
        // Il finit dans l'adresse d'une page : rien d'autre qu'un vrai numéro.
        if (!Identifiant().IsMatch(id))
            return (null!, null);
        if (!cve.TryGetProperty("configurations", out var configurations) || cve.GetProperty("vulnStatus").GetString() == "Rejected"
            || cve.TryGetProperty("cveTags", out var marques) && marques.GetRawText().Contains("\"disputed\"", StringComparison.Ordinal))
            return (id, null);
        var plages = configurations.EnumerateArray().SelectMany(Plages).Distinct().ToList();
        return (id, plages.Count == 0 ? null : new(id, Note(cve), cve.GetProperty("published").GetDateTime(), plages));
    }

    private static IEnumerable<Plage> Plages(JsonElement configuration)
    {
        var cibles = configuration.GetProperty("nodes").EnumerateArray().SelectMany(n => n.GetProperty("cpeMatch").EnumerateArray())
            .Select(m => (Vulnerable: m.GetProperty("vulnerable").GetBoolean(), Champs: Champs(m.GetProperty("criteria").GetString()!), Regle: m))
            .Where(c => c.Champs.Length == 13).ToList();
        // « Chrome, sur Android » : le système est dit à part, sans être lui-même en faute.
        var systemes = cibles.Where(c => !c.Vulnerable && c.Champs[2] == "o").ToList();
        if (systemes.Count > 0 && !systemes.Any(c => c.Champs[3] == "microsoft" && c.Champs[4].StartsWith("windows", StringComparison.Ordinal)))
            yield break;
        foreach (var (vulnerable, c, regle) in cibles)
        {
            bool windows = c[2] == "o" && c[3] == "microsoft" && (c[4].StartsWith("windows_10", StringComparison.Ordinal) || c[4].StartsWith("windows_11", StringComparison.Ordinal));
            if (!vulnerable || !windows && (c[2] != "a" || c[10] is not ("*" or "-" or "windows")) || c[5] == "-" || c[5] != "*" && c[6] is not ("*" or "-"))
                continue;
            string Borne(string nom) => regle.TryGetProperty(nom, out var v) ? v.GetString() ?? "" : "";
            var plage = new Plage($"{c[3]}:{c[4]}", c[9] == "esr" || c[7] == "esr", c[5] == "*" ? "" : c[5],
                Borne("versionStartIncluding"), Borne("versionStartExcluding"), Borne("versionEndIncluding"), Borne("versionEndExcluding"));
            // « Toutes les versions », sans borne haute : souvent une fiche incomplète, et jamais de correctif à proposer.
            if (plage.Exacte.Length + plage.Jusqua.Length + plage.Avant.Length > 0 && !Ligne(plage).Contains('\t'))
                yield return plage;
        }
    }

    /// <summary>Les treize champs d'un nom CPE ; un deux-points précédé d'une barre oblique inverse fait partie du nom.</summary>
    internal static string[] Champs(string cpe) => Separateur().Split(cpe).Select(c => Echappement().Replace(c, "$1")).ToArray();

    [GeneratedRegex(@"(?<!\\):")]
    private static partial Regex Separateur();

    [GeneratedRegex(@"\\(.)")]
    private static partial Regex Echappement();

    private static double? Note(JsonElement cve)
    {
        if (!cve.TryGetProperty("metrics", out var mesures))
            return null;
        foreach (var version in new[] { "cvssMetricV31", "cvssMetricV30", "cvssMetricV40", "cvssMetricV2" })
            if (mesures.TryGetProperty(version, out var notes) && notes.GetArrayLength() > 0)
                return notes.EnumerateArray().Max(n => n.GetProperty("cvssData").GetProperty("baseScore").GetDouble());
        return null;
    }

    internal static Dictionary<string, bool> LireExploitees(byte[] json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.GetProperty("vulnerabilities").EnumerateArray()
            .Select(v => (Id: v.GetProperty("cveID").GetString() ?? "", Rancon: v.TryGetProperty("knownRansomwareCampaignUse", out var r) && r.GetString() == "Known"))
            .Where(v => Identifiant().IsMatch(v.Id)).GroupBy(v => v.Id).ToDictionary(g => g.Key, g => g.Any(v => v.Rancon));
    }

    // --- Sur le disque : une faille par ligne, ses plages à la suite ---

    private static string Ligne(Plage p) => string.Join('|', p.Produit, p.Esr ? "esr" : "", p.Exacte, p.Des, p.Apres, p.Jusqua, p.Avant);

    internal static string Ligne(FaillePubliee f) => string.Join('\t',
        [f.Id, f.Gravite?.ToString(CultureInfo.InvariantCulture) ?? "", f.Date.ToString("yyyyMMdd", CultureInfo.InvariantCulture), .. f.Plages.Select(Ligne)]);

    private IEnumerable<string> Lignes()
    {
        using var lecture = new StreamReader(new GZipStream(new FileStream(Failles, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), CompressionMode.Decompress));
        while (lecture.ReadLine() is { } ligne)
            yield return ligne;
    }

    /// <summary>Les failles qui touchent un des produits retenus, avec leurs seules plages utiles.</summary>
    /// <param name="retenir">Reçoit « éditeur:produit ».</param>
    internal IEnumerable<FaillePubliee> Lire(Func<string, bool> retenir)
    {
        var connus = new Dictionary<string, bool>();
        foreach (var ligne in Lignes())
        {
            var champs = ligne.Split('\t');
            var plages = new List<Plage>();
            for (int i = 3; i < champs.Length; i++)
            {
                var produit = champs[i][..Math.Max(0, champs[i].IndexOf('|'))];
                if (!connus.TryGetValue(produit, out bool garder))
                    connus[produit] = garder = retenir(produit);
                if (garder && champs[i].Split('|') is { Length: 7 } p)
                    plages.Add(new(p[0], p[1] == "esr", p[2], p[3], p[4], p[5], p[6]));
            }
            if (plages.Count > 0 && Identifiant().IsMatch(champs[0]) && DateTime.TryParseExact(champs[2], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                yield return new(champs[0], double.TryParse(champs[1], CultureInfo.InvariantCulture, out var note) ? note : null, date, plages);
        }
    }

    /// <summary>Failles dont la CISA sait qu'elles servent à attaquer ; vrai si c'est pour rançonner.</summary>
    internal Dictionary<string, bool> LireExploitees() => File.ReadLines(Exploitees).Select(l => l.Split('\t')).Where(c => c.Length == 2)
        .GroupBy(c => c[0]).ToDictionary(g => g.Key, g => g.First()[1] == "1");
}
