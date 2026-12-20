using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using Windows.Networking.Connectivity;

namespace Hygie.Coeur.Reseau;

/// <summary>Ce qu'une application a reçu et envoyé sur la période, toutes connexions réunies.</summary>
/// <param name="Chemin">Programme ou paquet du Microsoft Store ; vide pour les services de Windows.</param>
public sealed record Consommation(string Nom, string Chemin, long Recus, long Envoyes)
{
    public long Total => Recus + Envoyes;
}

/// <summary>
/// Le compte que Windows tient lui-même, application par application (Paramètres › Réseau › Utilisation des données).
/// Seulement des totaux : ni les sites, ni les adresses, ni le contenu. Aucun droit d'administrateur n'est demandé.
/// </summary>
public static class ConsommationReseau
{
    public const string NomWindows = "Windows et ses services";

    public static async Task<IReadOnlyList<Consommation>> LireAsync(TimeSpan periode, CancellationToken jeton)
    {
        var fin = DateTimeOffset.Now;
        var etats = new NetworkUsageStates { Roaming = TriStates.DoNotCare, Shared = TriStates.DoNotCare };
        var totaux = new Dictionary<string, (long Recus, long Envoyes)>(StringComparer.OrdinalIgnoreCase);
        foreach (var profil in NetworkInformation.GetConnectionProfiles())
        {
            jeton.ThrowIfCancellationRequested();
            IReadOnlyList<AttributedNetworkUsage> usages;
            try { usages = await profil.GetAttributedNetworkUsageAsync(fin - periode, fin, etats).AsTask(jeton); }
            catch (Exception e) when (e is COMException or UnauthorizedAccessException or ArgumentException) { continue; }
            foreach (var u in usages)
            {
                totaux.TryGetValue(u.AttributionId ?? "", out var t);
                totaux[u.AttributionId ?? ""] = (t.Recus + (long)u.BytesReceived, t.Envoyes + (long)u.BytesSent);
            }
        }
        var volumes = Volumes();
        return Regrouper(totaux.Select(t => (Nommer(t.Key, volumes), t.Value.Recus, t.Value.Envoyes)));
    }

    /// <summary>Deux versions d'un même programme, ou ses deux exécutables, font une ligne.</summary>
    internal static IReadOnlyList<Consommation> Regrouper(IEnumerable<((string Nom, string Chemin) Qui, long Recus, long Envoyes)> lignes) =>
        lignes.Where(l => l.Recus + l.Envoyes > 0)
            .GroupBy(l => l.Qui.Nom, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new Consommation(g.Key, g.OrderByDescending(l => l.Recus + l.Envoyes).First().Qui.Chemin, g.Sum(l => l.Recus), g.Sum(l => l.Envoyes)))
            .OrderByDescending(c => c.Total).ToList();

    /// <summary>
    /// « \device\harddiskvolume3\program files\x\x.exe » : un programme, nommé par sa description. Sans barre oblique,
    /// c'est la famille d'un paquet du Store (« Editeur.Nom_empreinte »). Vide : les services de Windows.
    /// </summary>
    internal static (string Nom, string Chemin) Nommer(string id, IReadOnlyDictionary<string, string> volumes)
    {
        if (id.Length == 0)
            return (NomWindows, "");
        if (!id.Contains('\\'))
        {
            var famille = id.Split('_')[0];
            var nom = famille.Contains('.') ? famille[(famille.LastIndexOf('.') + 1)..] : famille;
            return (Espacer(nom), id);
        }
        var chemin = Chemin(id, volumes);
        string? description = null;
        try
        {
            if (File.Exists(chemin))
                description = FileVersionInfo.GetVersionInfo(chemin) is { } v ? (string.IsNullOrWhiteSpace(v.FileDescription) ? v.ProductName : v.FileDescription)?.Trim() : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        var lisible = string.IsNullOrWhiteSpace(description) ? Path.GetFileNameWithoutExtension(chemin) : description;
        return (lisible.Length > 0 && char.IsLower(lisible[0]) ? char.ToUpper(lisible[0]) + lisible[1..] : lisible, chemin);
    }

    /// <summary>
    /// Où freiner ce qui charge la ligne en fond : seulement les programmes connus pour télécharger beaucoup sans qu'on
    /// le leur demande, et seulement s'ils sont en tête. Rien n'est coupé par Hygie ; chacun a son réglage.
    /// </summary>
    public static IReadOnlyList<string> Conseils(IReadOnlyList<Consommation> lignes)
    {
        var gros = lignes.Take(8).Where(l => l.Total >= 1L << 30).Select(l => l.Nom).ToList();
        bool Present(string nom) => gros.Any(g => g.Contains(nom, StringComparison.OrdinalIgnoreCase));
        var conseils = new List<string>();
        if (Present("Steam"))
            conseils.Add("Steam : Paramètres › Téléchargements, « Limiter la bande passante », et décocher « Autoriser les téléchargements pendant une partie ». Les mises à jour des jeux qu'on ne lance plus se coupent jeu par jeu (Propriétés › Mises à jour).");
        if (Present("Epic") || Present("Battle.net") || Present("EA app") || Present("Ubisoft"))
            conseils.Add("Les lanceurs de jeux (Epic, Battle.net, EA, Ubisoft) ont chacun une limite de téléchargement dans leurs paramètres, et mettent à jour en fond même fermés.");
        if (Present("OneDrive") || Present("Dropbox") || Present("Google Drive"))
            conseils.Add("Synchronisation de fichiers (OneDrive, Dropbox, Google Drive) : une limite d'envoi et de réception se règle dans ses paramètres, onglet Réseau ; la pause dure deux, huit ou vingt-quatre heures.");
        if (gros.Contains(NomWindows))
            conseils.Add("Windows : les mises à jour peuvent être plafonnées, en arrière-plan comme au premier plan (Paramètres › Windows Update › Options avancées › Optimisation de la distribution › Options avancées).");
        return conseils;
    }

    /// <summary>« DesktopAppInstaller » devient « Desktop App Installer ».</summary>
    internal static string Espacer(string nom)
    {
        var b = new StringBuilder();
        for (int i = 0; i < nom.Length; i++)
        {
            if (i > 0 && char.IsUpper(nom[i]) && char.IsLower(nom[i - 1]))
                b.Append(' ');
            b.Append(nom[i]);
        }
        return b.ToString();
    }

    /// <summary>Le chemin du noyau ramené à une lettre de lecteur, quand elle existe.</summary>
    internal static string Chemin(string id, IReadOnlyDictionary<string, string> volumes)
    {
        foreach (var (peripherique, lettre) in volumes)
            if (id.StartsWith(peripherique + "\\", StringComparison.OrdinalIgnoreCase))
                return lettre + id[peripherique.Length..];
        return id;
    }

    /// <summary>« \device\harddiskvolume3 » → « C: », pour chaque lettre.</summary>
    private static Dictionary<string, string> Volumes()
    {
        var volumes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var tampon = new StringBuilder(512);
        foreach (var d in DriveInfo.GetDrives())
        {
            var lettre = d.Name[..2];
            if (QueryDosDevice(lettre, tampon, tampon.Capacity) > 0)
                volumes[tampon.ToString()] = lettre;
        }
        return volumes;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "QueryDosDeviceW")]
    private static extern int QueryDosDevice(string nom, StringBuilder cible, int taille);
}

/// <summary>Mode de l'Optimisation de la distribution : de qui Windows reçoit ses mises à jour, et à qui il en renvoie.</summary>
/// <param name="Mode">0 : Microsoft seulement ; 1 : et les PC du réseau local ; 2 : d'un groupe ; 3 : et des PC sur Internet ; 99, 100 : réduit.</param>
/// <param name="ParRegle">Fixé par une stratégie ou un gestionnaire : seul l'administrateur du parc peut le changer.</param>
public sealed record EtatDistribution(int Mode, bool ParRegle, long EnvoyesInternet, long EnvoyesLocal, long RecusDesAutres)
{
    public bool VersInternet => Mode == 3;

    public string Texte => Mode switch
    {
        0 or 99 or 100 => "Windows télécharge ses mises à jour chez Microsoft seulement, et n'en envoie à personne.",
        1 => "Windows échange des morceaux de mises à jour avec les PC de ta maison seulement.",
        2 => "Windows échange des morceaux de mises à jour avec un groupe de PC choisi par ton administrateur.",
        3 => "Windows envoie aussi des morceaux de ses mises à jour à des PC inconnus, sur Internet.",
        _ => $"Mode {Mode}, que Hygie ne connaît pas.",
    };
}

/// <summary>
/// Optimisation de la distribution, lue par WMI comme le fait le module PowerShell de Windows, et réglée par la même
/// méthode que l'interrupteur des Paramètres.
/// </summary>
public static class Distribution
{
    private const string Espace = @"root\Microsoft\Windows\DeliveryOptimization";
    private const int ParRegistre = 5, ParGestionnaire = 7;

    public static EtatDistribution? Lire()
    {
        try
        {
            var scope = new ManagementScope(Espace);
            using var config = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM MSFT_DeliveryOptimizationConfig")).Get().OfType<ManagementObject>().FirstOrDefault();
            if (config is null)
                return null;
            using var envoi = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM MSFT_DOUploadUsage")).Get().OfType<ManagementObject>().FirstOrDefault();
            using var reception = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM MSFT_DODownloadUsage")).Get().OfType<ManagementObject>().FirstOrDefault();
            int fournisseur = Convert.ToInt32(config["DownloadModeProvider"] ?? 0);
            return new(Convert.ToInt32(config["DownloadMode"] ?? 0), fournisseur is ParRegistre or ParGestionnaire,
                Octets(envoi, "MonthlyInternetBytes"), Octets(envoi, "MonthlyLanBytes"),
                Octets(reception, "MonthlyInternetBytes") + Octets(reception, "MonthlyLanBytes"));
        }
        catch (Exception e) when (e is ManagementException or COMException or UnauthorizedAccessException or InvalidCastException or FormatException) { return null; }
    }

    private static long Octets(ManagementObject? o, string propriete) => o?[propriete] is { } v ? Convert.ToInt64(v) : 0;

    /// <summary>
    /// Garde l'échange avec les PC de la maison, coupe celui avec Internet. Droits d'administrateur requis. Nul si c'est
    /// fait, sinon la raison.
    /// </summary>
    public static string? LimiterAuReseauLocal()
    {
        try
        {
            using var classe = new ManagementClass(new ManagementScope(Espace), new ManagementPath("MSFT_DeliveryOptimizationConfig"), null);
            var arguments = classe.GetMethodParameters("SetDownloadMode");
            arguments["downloadMode"] = (byte)1;
            classe.InvokeMethod("SetDownloadMode", arguments, null);
            return Lire() is { Mode: 1 } ? null : "Windows n'a pas pris le réglage.";
        }
        catch (Exception e) when (e is ManagementException or COMException or UnauthorizedAccessException)
        {
            return e is UnauthorizedAccessException || e.Message.Contains("Access", StringComparison.OrdinalIgnoreCase) ? "Il faut ouvrir Hygie en administrateur." : e.Message;
        }
    }
}
