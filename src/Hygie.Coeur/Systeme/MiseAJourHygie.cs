using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace Hygie.Coeur.Systeme;

/// <summary>Une version d'Hygie, telle que son annonce signée la décrit.</summary>
/// <param name="Fichier">Nom de l'installateur, sans chemin.</param>
/// <param name="Adresse">Où le prendre. Pas signée : c'est l'empreinte qui fait foi, d'où que vienne le fichier.</param>
public sealed record VersionPubliee(string Version, string Date, string Notes, string Fichier, long Taille, string Sha256,
    [property: System.Text.Json.Serialization.JsonIgnore] string Adresse = "");

/// <summary>La recherche ou le téléchargement a échoué ; le message s'affiche tel quel.</summary>
public sealed class ErreurMiseAJour(string message, Exception? cause = null) : Exception(message, cause);

/// <summary>
/// Cherche une nouvelle Hygie sur GitHub et la télécharge. Hygie tourne souvent en administrateur : rien n'est lancé
/// sans la signature de la clé de publication, qui ne quitte pas le PC de l'auteur. Un compte GitHub piraté, ou une
/// connexion détournée, ne suffit donc pas à faire installer autre chose.
/// </summary>
public sealed class MiseAJourHygie(HttpMessageHandler? reseau = null, string? clePublique = null)
{
    public const string Annonce = "hygie.json";
    public const string Signature = "hygie.json.sig";
    public const string ArgumentMiseAJour = "--mise-a-jour";

    /// <summary>Sans fenêtre, en notant le résultat, et en rouvrant Hygie dans la zone de notification quoi qu'il arrive.</summary>
    private const string ArgumentSilencieux = "--silencieux", ArgumentRouvrir = "--rouvrir", ArgumentJournal = "--journal";

    /// <summary>Par le numéro du dépôt : un nom de compte se change, et n'importe qui peut reprendre l'ancien.</summary>
    internal const string Publications = "https://api.github.com/repositories/1509075566/releases/latest";
    private const int AnnonceMax = 1 << 20;
    private const long InstallateurMax = 500L << 20;

    /// <summary>Moitié publique de la clé de publication (ECDSA P-256). L'autre moitié signe, dans outils/publier.ps1.</summary>
    private const string ClePublication =
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEBybj6C4xQt8lWVbkbOBuzrCEkcykwBglsPBdvdW0T0r/j0DsZV3BwJyyr50lCIYBOtyTg9f6ij3qUj0ywbS/kg==";

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    /// <summary>Rend la version publiée si elle est plus récente que celle-ci ; nul si tout est à jour.</summary>
    /// <exception cref="ErreurMiseAJour">Pas de réponse, ou une annonce qui n'est pas signée par la bonne clé.</exception>
    public async Task<VersionPubliee?> ChercherAsync(string installee, CancellationToken jeton = default)
    {
        using var client = Client(TimeSpan.FromSeconds(30));
        client.MaxResponseContentBufferSize = AnnonceMax;
        try
        {
            using var reponse = await client.GetAsync(Publications, jeton);
            // Rien n'a encore été publié.
            if (reponse.StatusCode == HttpStatusCode.NotFound)
                return null;
            reponse.EnsureSuccessStatusCode();
            using var publication = JsonDocument.Parse(await reponse.Content.ReadAsByteArrayAsync(jeton));
            var fichiers = publication.RootElement.GetProperty("assets").EnumerateArray()
                .GroupBy(a => a.GetProperty("name").GetString()!)
                .ToDictionary(g => g.Key, g => g.First().GetProperty("browser_download_url").GetString()!);
            if (!fichiers.TryGetValue(Annonce, out var annonce) || !fichiers.TryGetValue(Signature, out var signature))
                throw new ErreurMiseAJour("La dernière publication est incomplète : il lui manque son annonce signée.");
            var version = Lire(await client.GetByteArrayAsync(Sure(annonce), jeton), await client.GetByteArrayAsync(Sure(signature), jeton));
            // Une ancienne annonce, signée elle aussi, ne doit pas faire revenir en arrière.
            if (!EstPlusRecente(version.Version, installee))
                return null;
            return fichiers.TryGetValue(version.Fichier, out var adresse) ? version with { Adresse = adresse }
                : throw new ErreurMiseAJour($"La version {version.Version} est annoncée, mais son installateur manque.");
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException
            || e is OperationCanceledException && !jeton.IsCancellationRequested)
        {
            throw new ErreurMiseAJour("GitHub ne répond pas comme prévu. Vérifie ta connexion, ou réessaie plus tard.", e);
        }
    }

    /// <summary>Vérifie la signature, puis le contenu. Rien n'est cru avant la signature.</summary>
    internal VersionPubliee Lire(byte[] annonce, byte[] signature)
    {
        using var cle = ECDsa.Create();
        cle.ImportSubjectPublicKeyInfo(Convert.FromBase64String(clePublique ?? ClePublication), out _);
        if (!cle.VerifyData(annonce, signature, HashAlgorithmName.SHA256))
            throw new ErreurMiseAJour("Cette mise à jour n'est pas signée par l'auteur d'Hygie : elle est refusée.");
        var version = JsonSerializer.Deserialize<VersionPubliee>(annonce, Options);
        if (version is not { Version: not null, Notes: not null, Fichier: not null, Sha256.Length: 64, Taille: > 0 and < InstallateurMax }
            || !System.Version.TryParse(version.Version, out _)
            || Path.GetFileName(version.Fichier) != version.Fichier || !version.Fichier.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            || version.Fichier.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ErreurMiseAJour("L'annonce de la nouvelle version est illisible.");
        return version;
    }

    public static bool EstPlusRecente(string publiee, string installee) =>
        System.Version.TryParse(publiee, out var neuve) && System.Version.TryParse(installee, out var ancienne) && neuve > ancienne;

    /// <summary>
    /// Où poser l'installateur : en administrateur, là où aucun programme sans ces droits ne peut y toucher ni glisser
    /// un fichier à côté.
    /// </summary>
    public static string Depot { get; } = Privileges.EstAdministrateur() && !Produit.DonneesDEssai
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Hygie.telechargement")
        : Path.Combine(Produit.Donnees, "telechargement");

    /// <summary>Ce que l'installateur a noté la dernière fois qu'Hygie s'est mise à jour seule.</summary>
    public static string Journal { get; } = Path.Combine(Depot, "installation.txt");

    /// <summary>
    /// Vrai si cette version peut s'installer sans personne : c'est voulu, Windows ne posera pas de question, et elle n'a
    /// pas déjà échoué.
    /// </summary>
    public static bool PeutSInstallerSeule(string version, Preferences preferences, bool administrateur) =>
        preferences.ChercherVersions && preferences.InstallerVersions && administrateur && preferences.VersionTentee != version;

    /// <summary>
    /// Télécharge l'installateur et le vérifie. Le fichier est rendu ouvert : tant qu'il l'est, personne ne peut le
    /// remplacer entre la vérification et le lancement.
    /// </summary>
    public async Task<FileStream> TelechargerAsync(VersionPubliee version, string dossier, IProgress<double>? avance = null, CancellationToken jeton = default)
    {
        try
        {
            Vider(dossier);
            Directory.CreateDirectory(dossier);
            var fichier = Path.Combine(dossier, version.Fichier);
            using (var client = Client(TimeSpan.FromMinutes(30)))
            using (var reponse = await client.GetAsync(Sure(version.Adresse), HttpCompletionOption.ResponseHeadersRead, jeton))
            {
                reponse.EnsureSuccessStatusCode();
                await using var source = await reponse.Content.ReadAsStreamAsync(jeton);
                await using var cible = new FileStream(fichier, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                var tampon = new byte[81920];
                for (int lus; (lus = await source.ReadAsync(tampon, jeton)) > 0;)
                {
                    await cible.WriteAsync(tampon.AsMemory(0, lus), jeton);
                    if (cible.Length > version.Taille)
                        break;
                    avance?.Report((double)cible.Length / version.Taille);
                }
            }
            var tenu = new FileStream(fichier, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (tenu.Length == version.Taille && Convert.ToHexString(await SHA256.HashDataAsync(tenu, jeton)).Equals(version.Sha256, StringComparison.OrdinalIgnoreCase))
                return tenu;
            await tenu.DisposeAsync();
            Vider(dossier);
            throw new ErreurMiseAJour("Le fichier reçu n'est pas celui que l'auteur a signé : il est supprimé. Réessaie.");
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException
            || e is OperationCanceledException && !jeton.IsCancellationRequested)
        {
            throw new ErreurMiseAJour($"Le téléchargement a échoué : {e.Message}", e);
        }
    }

    /// <summary>Lance l'installateur vérifié, qui ferme Hygie, la remplace et la rouvre.</summary>
    /// <param name="arguments">Rendus à Hygie quand elle se rouvre.</param>
    public static void Lancer(FileStream installateur, params string[] arguments) => Demarrer(installateur, [ArgumentMiseAJour, .. arguments]);

    /// <summary>Lance l'installateur vérifié, sans fenêtre.</summary>
    public static void LancerSansFenetre(FileStream installateur) => Demarrer(installateur, [ArgumentSilencieux, ArgumentRouvrir, ArgumentJournal, Journal]);

    private static void Demarrer(FileStream installateur, string[] arguments)
    {
        var demande = new ProcessStartInfo(installateur.Name, arguments)
        {
            UseShellExecute = false,
            WorkingDirectory = Environment.SystemDirectory,
        };
        foreach (var nom in demande.Environment.Keys.Where(VariablesPiegees.EstPiegeuse).ToList())
            demande.Environment.Remove(nom);
        using var processus = Process.Start(demande);
    }

    /// <summary>Retire ce que la mise à jour précédente a laissé ; un installateur encore ouvert attendra la prochaine fois.</summary>
    public static void Vider(string dossier)
    {
        if (Directory.Exists(dossier))
            Directory.Delete(dossier, recursive: true);
    }

    private static Uri Sure(string adresse) => Uri.TryCreate(adresse, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? uri
        : throw new ErreurMiseAJour("L'adresse de la mise à jour n'est pas sûre : elle est refusée.");

    private HttpClient Client(TimeSpan limite)
    {
        var client = reseau is null ? new HttpClient() : new HttpClient(reseau, disposeHandler: false);
        client.Timeout = limite;
        // L'annonce et sa signature tiennent en quelques lignes ; l'installateur se reçoit par morceaux, à la taille signée.
        client.MaxResponseContentBufferSize = 1 << 20;
        // Ni version, ni système, ni identifiant : GitHub n'apprend rien de plus qu'à l'ouverture d'une page.
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Hygie", null));
        return client;
    }
}
