using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hygie.Coeur.Securite;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Pilotes;

/// <summary>Le fichier d'un pilote du catalogue, tel que Microsoft l'annonce.</summary>
/// <param name="Empreinte">SHA-1 du fichier, en base 64, donnée par le catalogue.</param>
public sealed record FichierCatalogue(Uri Adresse, string Nom, string Empreinte);

/// <param name="Redemarrage">Windows demande un redémarrage pour finir.</param>
public sealed record InstallationPilote(bool Reussie, bool Redemarrage, string Message);

/// <summary>
/// Installe un pilote du catalogue de Microsoft Update, comme le ferait Windows Update : le fichier vient des serveurs
/// de Windows Update, son empreinte doit être celle que le catalogue annonce, et c'est Windows qui l'installe, après
/// avoir vérifié la signature du pilote et qu'il convient bien à ce matériel. Rien ne s'installe sans un clic.
/// </summary>
public static partial class InstallationCatalogue
{
    private const string Dialogue = "https://www.catalog.update.microsoft.com/DownloadDialog.aspx";

    /// <summary>Au-delà, le fichier n'est pas celui annoncé ; un pilote graphique complet fait moins de 2 Go.</summary>
    internal const long TailleMaximale = 3L * 1024 * 1024 * 1024;

    /// <summary>
    /// Où poser le pilote : un dossier des programmes, où rien de ce qui tourne sans les droits d'administrateur ne peut
    /// échanger un fichier entre la vérification et l'installation.
    /// </summary>
    public static string Depot { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Hygie.pilote");

    /// <summary>L'adresse du fichier d'une ligne du catalogue. Null si le catalogue n'en donne pas de sûre.</summary>
    public static async Task<FichierCatalogue?> AdresseAsync(string idCatalogue, HttpClient client, CancellationToken jeton = default)
    {
        if (!Guid.TryParse(idCatalogue, out var id))
            return null;
        var demande = JsonSerializer.Serialize(new[] { new { size = 0, languages = "", uidInfo = id.ToString(), updateID = id.ToString() } });
        using var corps = new FormUrlEncodedContent([new("updateIDs", demande)]);
        using var reponse = await client.PostAsync(Dialogue, corps, jeton);
        reponse.EnsureSuccessStatusCode();
        return Lire(await reponse.Content.ReadAsStringAsync(jeton));
    }

    /// <summary>
    /// Le premier fichier .cab de la fenêtre de téléchargement du catalogue. Refusé s'il ne vient pas, en https, d'un
    /// serveur de Windows Update, ou si son empreinte manque.
    /// </summary>
    internal static FichierCatalogue? Lire(string page)
    {
        var champs = new Dictionary<(int, string), string>();
        foreach (Match m in ChampFichier().Matches(page))
            champs[(int.Parse(m.Groups["n"].Value), m.Groups["champ"].Value)] = m.Groups["valeur"].Value;
        foreach (var n in champs.Keys.Select(k => k.Item1).Distinct().Order())
        {
            if (!champs.TryGetValue((n, "url"), out var url) || !champs.TryGetValue((n, "digest"), out var empreinte)
                || !Uri.TryCreate(url, UriKind.Absolute, out var adresse) || !Sure(adresse) || !EmpreinteValide(empreinte))
                continue;
            var nom = Path.GetFileName(adresse.AbsolutePath);
            if (nom.EndsWith(".cab", StringComparison.OrdinalIgnoreCase) && nom.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
                return new FichierCatalogue(adresse, nom, empreinte);
        }
        return null;
    }

    internal static bool Sure(Uri adresse) => adresse.Scheme == Uri.UriSchemeHttps && adresse.IsDefaultPort
        && (adresse.Host.Equals("download.windowsupdate.com", StringComparison.OrdinalIgnoreCase)
            || adresse.Host.EndsWith(".download.windowsupdate.com", StringComparison.OrdinalIgnoreCase));

    private static bool EmpreinteValide(string empreinte)
    {
        Span<byte> octets = stackalloc byte[32];
        return Convert.TryFromBase64String(empreinte, octets, out var n) && n == SHA1.HashSizeInBytes;
    }

    /// <summary>
    /// Télécharge, vérifie, extrait et fait installer le pilote par Windows. Demande les droits d'administrateur.
    /// Le dossier de travail est vidé à la fin, réussite ou non.
    /// </summary>
    /// <param name="tailleAnnoncee">Taille donnée par la ligne du catalogue ; null si inconnue.</param>
    public static async Task<InstallationPilote> InstallerAsync(string idCatalogue, long? tailleAnnoncee, HttpClient client, IProgress<string>? avance = null,
        string? dossier = null, CancellationToken jeton = default)
    {
        dossier ??= Depot;
        try
        {
            avance?.Report("Adresse du fichier…");
            if (await AdresseAsync(idCatalogue, client, jeton) is not { } fichier)
                return new(false, false, "Le catalogue n'a pas donné de fichier sûr pour ce pilote.");
            Vider(dossier);
            Directory.CreateDirectory(dossier);
            var cab = Path.Combine(dossier, fichier.Nom);
            var plafond = tailleAnnoncee is > 0 and var t ? Math.Min(TailleMaximale, t + t / 10 + 1024 * 1024) : TailleMaximale;
            avance?.Report("Téléchargement depuis Windows Update…");
            if (!await TelechargerAsync(client, fichier, cab, plafond, jeton))
                return new(false, false, "Le fichier reçu n'est pas celui que le catalogue annonce : rien n'a été installé.");
            if (Signatures.Lire(cab).Etat is EtatSignature.Refusee or EtatSignature.Rompue)
                return new(false, false, "La signature du fichier est refusée par Windows : rien n'a été installé.");

            avance?.Report("Extraction…");
            var extrait = Path.Combine(dossier, "pilote");
            Directory.CreateDirectory(extrait);
            var (codeExtraction, sortieExtraction) = await OutilsWindows.ExecuterAsync("expand.exe", $"-F:* \"{cab}\" \"{extrait}\"", TimeSpan.FromMinutes(10), jeton);
            if (codeExtraction != 0 || !Directory.EnumerateFiles(extrait, "*.inf", SearchOption.AllDirectories).Any())
                return new(false, false, $"Le fichier ne contient pas de pilote lisible. {Derniere(sortieExtraction)}".Trim());

            avance?.Report("Installation par Windows…");
            var (code, sortie) = await OutilsWindows.ExecuterAsync("pnputil.exe", $"/add-driver \"{Path.Combine(extrait, "*.inf")}\" /subdirs /install",
                TimeSpan.FromMinutes(15), jeton);
            return Bilan(code, sortie);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException or TimeoutException
            || e is TaskCanceledException && !jeton.IsCancellationRequested)
        {
            Suivi.Noter("pilotes du catalogue", e.Message);
            return new(false, false, $"Installation interrompue : {e.Message}");
        }
        finally
        {
            try { Vider(dossier); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Suivi.Noter("pilotes du catalogue", e.Message); }
        }
    }

    /// <summary>Ce que pnputil a fait, d'après son code de sortie.</summary>
    internal static InstallationPilote Bilan(int code, string sortie) => code switch
    {
        0 => new(true, false, "Installé : Windows l'a mis en service."),
        3010 => new(true, true, "Installé : redémarre Windows pour finir."),
        // ERROR_NO_MORE_ITEMS : le pilote est ajouté au magasin, mais aucun périphérique ne le préfère au sien.
        259 => new(false, false, "Windows a gardé le pilote en service : il le juge mieux adapté que celui-ci."),
        // ERROR_ACCESS_DENIED
        5 => new(false, false, "Installer un pilote demande les droits d'administrateur."),
        _ => new(false, false, $"Windows a refusé ce pilote (code {code}). {Derniere(sortie)}".Trim()),
    };

    /// <summary>
    /// Ce que pnputil annonce, confronté à la version que Windows dit utiliser après coup : elle seule fait foi.
    /// </summary>
    /// <param name="voulue">Version du catalogue.</param>
    /// <param name="avant">Version en service avant le clic, telle qu'Hygie la connaissait.</param>
    /// <param name="apres">Version en service maintenant ; null si Windows ne l'a pas dit.</param>
    public static InstallationPilote Constater(InstallationPilote bilan, string voulue, string avant, string? apres) =>
        bilan.Redemarrage || apres is null ? bilan
        : apres == voulue ? new(true, false, bilan.Reussie ? $"Installé : la version {voulue} est en service." : $"La version {voulue} est déjà en service.")
        : bilan.Reussie && apres == avant ? new(false, false, $"Windows a pris la version {voulue}, mais la {apres} est encore en service. Redémarre Windows, puis relance la recherche.")
        : bilan;

    /// <summary>Sans un octet pendant ce temps, le serveur ne répond plus : le délai du client ne couvre que le début de la réponse.</summary>
    private static readonly TimeSpan Silence = TimeSpan.FromMinutes(1);

    private static async Task<bool> TelechargerAsync(HttpClient client, FichierCatalogue fichier, string chemin, long plafond, CancellationToken jeton)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(jeton);
        using (var reponse = await client.GetAsync(fichier.Adresse, HttpCompletionOption.ResponseHeadersRead, jeton))
        {
            reponse.EnsureSuccessStatusCode();
            if (reponse.Content.Headers.ContentLength > plafond)
                return false;
            await using var source = await reponse.Content.ReadAsStreamAsync(jeton);
            await using var cible = new FileStream(chemin, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            var tampon = new byte[81920];
            for (int lus; (lus = await RecevoirAsync()) > 0;)
            {
                await cible.WriteAsync(tampon.AsMemory(0, lus), jeton);
                if (cible.Length > plafond)
                    return false;
            }

            async ValueTask<int> RecevoirAsync()
            {
                patience.CancelAfter(Silence);
                try { return await source.ReadAsync(tampon, patience.Token); }
                catch (OperationCanceledException) when (!jeton.IsCancellationRequested) { throw new TimeoutException("le serveur de Microsoft ne répond plus."); }
            }
        }
        await using var lu = new FileStream(chemin, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToBase64String(await SHA1.HashDataAsync(lu, jeton)) == fichier.Empreinte;
    }

    private static void Vider(string dossier)
    {
        if (Directory.Exists(dossier))
            Directory.Delete(dossier, recursive: true);
    }

    private static string Derniere(string sortie) =>
        sortie.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault() ?? "";

    [GeneratedRegex(@"downloadInformation\[0\]\.files\[(?<n>\d+)\]\.(?<champ>url|digest)\s*=\s*'(?<valeur>[^']*)'")]
    private static partial Regex ChampFichier();
}
