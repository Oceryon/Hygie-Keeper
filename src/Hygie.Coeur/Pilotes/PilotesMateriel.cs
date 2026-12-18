using System.Globalization;
using System.Management;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Win32;
using Hygie.Coeur.Securite;

namespace Hygie.Coeur.Pilotes;

public enum FamillePilote { Graphique, Chipset, Son, Reseau, WiFi, Bluetooth, Stockage, Autre }

public sealed record LienPilote(string Nom, string Adresse);

/// <summary>Un périphérique et son pilote, tels que Windows les décrit (Win32_PnPSignedDriver).</summary>
/// <param name="Identifiant">Identifiant de l'instance (PCI\VEN_…\…), qui dit par où le matériel est branché.</param>
/// <param name="Materiel">Identifiant matériel qui a choisi le pilote : c'est lui que le catalogue de Microsoft connaît.</param>
public sealed record PeripheriquePilote(string Nom, string Classe, string Fournisseur, string Version, DateTime? Date, string Identifiant, string Materiel);

/// <summary>Ce qui, hors des pilotes, dit la version installée et la page à ouvrir.</summary>
/// <param name="RadeonSoftware">Version d'AMD Software, plus parlante que celle du pilote.</param>
/// <param name="ChipsetAmd">Version du programme « AMD Chipset Software », qui regroupe les pilotes du chipset.</param>
public sealed record ContextePilotes(CarteMere? Carte, string? RadeonSoftware, string? ChipsetAmd, bool Windows11);

/// <summary>Une ligne de la liste : un matériel, ou le chipset entier, et où trouver son pilote.</summary>
public sealed record PiloteMateriel(FamillePilote Famille, string Materiel, string Fournisseur, string Version, string? VersionCommerciale,
    DateTime? Date, string? IdentifiantMateriel, LienPilote? Page)
{
    /// <summary>Le catalogue de Microsoft Update cherché sur l'identifiant du matériel : marche pour tout pilote qu'il diffuse.</summary>
    public string? Catalogue => IdentifiantMateriel is { Length: > 0 } id ? PilotesMateriel.AdresseCatalogue(id) : null;

    public bool EstNvidia => Famille == FamillePilote.Graphique && Fournisseur.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase);
}

/// <summary>La dernière version qu'une source connaît, comparée à celle installée.</summary>
public sealed record VersionConnue(string Version, DateTime? Date, string Source, string? Page, bool PlusRecente);

/// <summary>
/// Les pilotes du matériel qui ne viennent pas de Windows, avec la page exacte où le fabricant publie le suivant.
/// Rien ne part sur Internet à la lecture. Sur demande seulement, Hygie demande la dernière version au catalogue de
/// Microsoft Update (l'identifiant du matériel, comme le fait Windows Update) et à NVIDIA (le nom de la carte). Les sites
/// qui refusent les programmes (AMD, Intel, les fabricants de cartes mères) ne sont pas lus : leur page s'ouvre d'un clic.
/// </summary>
public static partial class PilotesMateriel
{
    private const string Amd = "https://www.amd.com/fr/support/download/drivers.html";
    private const string AmdProduits = "https://www.amd.com/en/support/downloads/drivers.html";
    private const string Nvidia = "https://www.nvidia.com/fr-fr/drivers/";
    private const string IntelGraphique = "https://www.intel.com/content/www/us/en/download/785597/intel-arc-iris-xe-graphics-windows.html";
    private const string IntelChipset = "https://www.intel.com/content/www/us/en/download/19347/chipset-inf-utility.html";
    private const string IntelWiFi = "https://www.intel.com/content/www/us/en/download/19351/intel-wireless-wi-fi-drivers-for-windows-10-and-windows-11.html";
    private const string IntelBluetooth = "https://www.intel.com/content/www/us/en/download/18649/intel-wireless-bluetooth-drivers-for-windows-10-and-windows-11.html";
    private const string IntelEthernet = "https://www.intel.com/content/www/us/en/download/15084/intel-ethernet-adapter-complete-driver-pack.html";
    private const string RealtekReseau = "https://www.realtek.com/Download/List?cate_id=584";

    /// <summary>Chipsets AMD des sockets AM4 et AM5, tels que la page d'AMD les nomme.</summary>
    private static readonly string[] Am4 = ["a320", "b350", "x370", "b450", "x470", "a520", "b550", "x570"];
    private static readonly string[] Bus = ["PCI\\", "USB\\", "HDAUDIO\\", "ACPI\\"];
    private static readonly string[] SortiesGraphiques = ["VEN_1002", "VEN_10DE"];
    private static readonly string[] Am5 = ["a620", "b650", "b650e", "x670", "x670e", "b840", "b850", "x870", "x870e"];

    // --- Lecture ---

    public static IReadOnlyList<PiloteMateriel> Lire()
    {
        var peripheriques = new List<PeripheriquePilote>();
        using var recherche = new ManagementObjectSearcher(
            "SELECT DeviceName, DeviceClass, DriverProviderName, DriverVersion, DriverDate, DeviceID, HardWareID FROM Win32_PnPSignedDriver");
        foreach (ManagementObject p in recherche.Get())
            using (p)
            {
                DateTime? date = null;
                try { date = p["DriverDate"] is string brut ? ManagementDateTimeConverter.ToDateTime(brut) : null; }
                catch (ArgumentOutOfRangeException) { }
                peripheriques.Add(new(Texte(p["DeviceName"]), Texte(p["DeviceClass"]), Texte(p["DriverProviderName"]), Texte(p["DriverVersion"]),
                    date, Texte(p["DeviceID"]), Texte(p["HardWareID"])));
            }
        var contexte = new ContextePilotes(Bios.Lire(Registry.LocalMachine), RadeonSoftware(), ProgrammeInstalle("AMD Chipset Software"),
            Environment.OSVersion.Version.Build >= 22000);
        return Regrouper(peripheriques, contexte);
    }

    /// <summary>
    /// Garde le matériel branché (PCI, USB, son, ACPI) dont le pilote ne vient pas de Microsoft, réunit les pilotes du
    /// chipset en une ligne par fabricant, et range la sortie son d'une carte graphique avec elle.
    /// </summary>
    internal static IReadOnlyList<PiloteMateriel> Regrouper(IEnumerable<PeripheriquePilote> peripheriques, ContextePilotes contexte)
    {
        var retenus = peripheriques.Where(Retenu).ToList();
        var lignes = new List<PiloteMateriel>();

        foreach (var chipset in retenus.Where(EstChipset).GroupBy(p => Marque(p.Fournisseur)))
        {
            var amd = chipset.Key == "AMD";
            var puce = amd ? PuceAmd(contexte.Carte) : null;
            var version = amd && contexte.ChipsetAmd is { Length: > 0 } c ? c : Plusieurs(chipset);
            lignes.Add(new(FamillePilote.Chipset, $"Chipset {chipset.Key}{(puce is null ? "" : " " + puce.ToUpperInvariant())}", chipset.Key, version,
                amd && contexte.ChipsetAmd is { Length: > 0 } ? "AMD Chipset Software" : null, chipset.Max(p => p.Date), null,
                amd ? new("Page d'AMD", PageChipsetAmd(puce) ?? Amd) : new("Page d'Intel", IntelChipset)));
        }

        foreach (var p in retenus.Where(p => !EstChipset(p)).DistinctBy(p => (p.Nom.ToLowerInvariant(), p.Version)))
        {
            var famille = Famille(p);
            string? commerciale = famille == FamillePilote.Graphique
                ? p.Identifiant.Contains("VEN_1002", StringComparison.OrdinalIgnoreCase) && contexte.RadeonSoftware is { Length: > 0 } r ? $"AMD Software {r}"
                : p.Identifiant.Contains("VEN_10DE", StringComparison.OrdinalIgnoreCase) && VersionNvidia(p.Version) is { } n ? $"GeForce {n}"
                : null
                : null;
            lignes.Add(new(famille, p.Nom, Marque(p.Fournisseur), p.Version, commerciale, p.Date, p.Materiel.Length > 0 ? p.Materiel : null, Page(famille, p, contexte)));
        }
        return lignes.OrderBy(l => l.Famille).ThenBy(l => l.Materiel, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static bool Retenu(PeripheriquePilote p) =>
        p.Nom.Length > 0 && p.Fournisseur.Length > 0
        && !p.Fournisseur.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase)
        && Bus.Any(b => p.Identifiant.StartsWith(b, StringComparison.OrdinalIgnoreCase))
        && !p.Classe.Equals("MONITOR", StringComparison.OrdinalIgnoreCase)
        // La sortie son HDMI d'une carte graphique, et son contrôleur, suivent le pilote de la carte.
        && !(!p.Classe.Equals("DISPLAY", StringComparison.OrdinalIgnoreCase)
             && (p.Identifiant.StartsWith("HDAUDIO\\", StringComparison.OrdinalIgnoreCase) || p.Identifiant.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase))
             && SortiesGraphiques.Any(v => p.Identifiant.Contains(v, StringComparison.OrdinalIgnoreCase)));

    private static bool EstChipset(PeripheriquePilote p) =>
        p.Classe is "System" or "SYSTEM" or "SecurityDevices" or "SECURITYDEVICES"
        && (Marque(p.Fournisseur) == "AMD" && (p.Identifiant.Contains("VEN_1022", StringComparison.OrdinalIgnoreCase) || p.Identifiant.StartsWith("ACPI\\AMD", StringComparison.OrdinalIgnoreCase))
            || Marque(p.Fournisseur) == "Intel" && p.Identifiant.Contains("VEN_8086", StringComparison.OrdinalIgnoreCase));

    internal static FamillePilote Famille(PeripheriquePilote p) => p.Classe.ToUpperInvariant() switch
    {
        "DISPLAY" => FamillePilote.Graphique,
        "MEDIA" => FamillePilote.Son,
        "NET" => SansFil().IsMatch(p.Nom) ? FamillePilote.WiFi : FamillePilote.Reseau,
        "BLUETOOTH" => FamillePilote.Bluetooth,
        "SCSIADAPTER" or "HDC" => FamillePilote.Stockage,
        _ => FamillePilote.Autre,
    };

    /// <summary>La page exacte du fabricant quand elle se déduit du matériel, sinon le site d'assistance de la carte ou du PC.</summary>
    internal static LienPilote? Page(FamillePilote famille, PeripheriquePilote p, ContextePilotes contexte)
    {
        var marque = Marque(p.Fournisseur);
        bool intel = marque == "Intel" || p.Nom.Contains("Killer", StringComparison.OrdinalIgnoreCase);
        switch (famille)
        {
            case FamillePilote.Graphique when p.Identifiant.Contains("VEN_1002", StringComparison.OrdinalIgnoreCase):
                return new("Page d'AMD", PageRadeon(p.Nom) ?? Amd);
            case FamillePilote.Graphique when p.Identifiant.Contains("VEN_10DE", StringComparison.OrdinalIgnoreCase):
                return new("Page de NVIDIA", Nvidia);
            case FamillePilote.Graphique when p.Identifiant.Contains("VEN_8086", StringComparison.OrdinalIgnoreCase):
                return new("Page d'Intel", IntelGraphique);
            case FamillePilote.WiFi when intel:
                return new("Page d'Intel", IntelWiFi);
            case FamillePilote.Bluetooth when intel:
                return new("Page d'Intel", IntelBluetooth);
            case FamillePilote.Reseau when intel:
                return new("Page d'Intel", IntelEthernet);
            case FamillePilote.Reseau when marque == "Realtek" && p.Identifiant.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase):
                return new("Page de Realtek", RealtekReseau);
        }
        // Son, Wi-Fi et Bluetooth d'autres marques : le fabricant de la carte ou du PC les adapte, c'est chez lui qu'ils se trouvent.
        return Bios.Assistance(contexte.Carte) is { } site ? new($"Site de {site.Nom}", site.Lien) : null;
    }

    /// <summary>« AMD Radeon RX 9070 XT » : page de ce modèle chez AMD, avec la dernière version. Null pour un autre nom.</summary>
    internal static string? PageRadeon(string nom)
    {
        var m = Radeon().Match(nom.Trim());
        if (!m.Success)
            return null;
        var serie = m.Groups["serie"].Value;
        var modele = m.Groups["modele"].Value + (m.Groups["suffixe"].Success ? "-" + m.Groups["suffixe"].Value.ToLowerInvariant() : "");
        return $"{AmdProduits}/graphics/radeon-rx/radeon-rx-{serie}000-series/amd-radeon-rx-{modele}.html";
    }

    /// <summary>Page des pilotes du chipset AMD (X570, B650E…), d'après le nom de la carte mère.</summary>
    internal static string? PageChipsetAmd(string? puce) =>
        puce is null ? null
        : Am4.Contains(puce) ? $"{AmdProduits}/chipsets/am4/{puce}.html"
        : Am5.Contains(puce) ? $"{AmdProduits}/chipsets/am5/{puce}.html"
        : null;

    internal static string? PuceAmd(CarteMere? carte) =>
        carte is null ? null
        : Puce().Match(carte.Modele) is { Success: true } m && m.Value.ToLowerInvariant() is var puce && (Am4.Contains(puce) || Am5.Contains(puce)) ? puce
        : null;

    /// <summary>Version d'un pilote NVIDIA telle que NVIDIA la nomme : 32.0.15.9147 devient 591.47.</summary>
    public static string? VersionNvidia(string versionWindows)
    {
        var morceaux = versionWindows.Split('.');
        if (morceaux.Length != 4 || morceaux[2].Length != 2 || morceaux[3].Length != 4 || !morceaux.All(m => m.All(char.IsAsciiDigit)))
            return null;
        var chiffres = morceaux[2][^1] + morceaux[3];
        return $"{int.Parse(chiffres[..3], CultureInfo.InvariantCulture)}.{chiffres[3..]}";
    }

    public static string AdresseCatalogue(string identifiant) =>
        "https://www.catalog.update.microsoft.com/Search.aspx?q=" + Uri.EscapeDataString(identifiant);

    // --- Dernières versions, sur demande ---

    /// <summary>Un client qui dit qui il est, sans version ni système : Hygie ne se fait passer pour aucun navigateur.</summary>
    public static HttpClient Client(HttpMessageHandler? reseau = null)
    {
        var client = reseau is null ? new HttpClient() : new HttpClient(reseau, disposeHandler: false);
        client.Timeout = TimeSpan.FromSeconds(25);
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Hygie", null));
        return client;
    }

    /// <summary>La dernière version connue de NVIDIA ou du catalogue de Microsoft. Null si aucune source ne répond.</summary>
    public static async Task<VersionConnue?> ChercherAsync(PiloteMateriel pilote, HttpClient client, bool windows11, CancellationToken jeton = default)
    {
        try
        {
            if (pilote.EstNvidia && await NvidiaAsync(pilote, client, windows11, jeton) is { } nvidia)
                return nvidia;
            if (pilote.IdentifiantMateriel is not { Length: > 0 } id)
                return null;
            foreach (var essai in Raccourcis(id))
                if (Catalogue(await client.GetStringAsync(AdresseCatalogue(essai), jeton), windows11) is { } trouve)
                    return Comparer(trouve.Version, pilote.Version, trouve.Date, "Catalogue Microsoft Update", AdresseCatalogue(essai));
            return null;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or System.Xml.XmlException || e is TaskCanceledException && !jeton.IsCancellationRequested)
        {
            Systeme.Suivi.Noter("pilotes du matériel", $"{pilote.Materiel} : {e.Message}");
            return null;
        }
    }

    /// <summary>
    /// L'identifiant tel quel, puis sans la révision de la puce, puis sans le sous-système : le catalogue range souvent
    /// un pilote sous un identifiant plus court que celui que Windows a retenu.
    /// </summary>
    internal static IEnumerable<string> Raccourcis(string identifiant)
    {
        var vus = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var morceau in new[] { identifiant, Coupe(identifiant, "&REV_"), Coupe(identifiant, "&SUBSYS_") })
            if (vus.Add(morceau))
                yield return morceau;

        static string Coupe(string id, string marque) => id.IndexOf(marque, StringComparison.OrdinalIgnoreCase) is var i and > 0 ? id[..i] : id;
    }

    /// <summary>
    /// La plus récente version du catalogue pour ce Windows. Chaque ligne du tableau : titre, produits, classe, date
    /// (mois/jour/année), version, taille.
    /// </summary>
    internal static (string Version, DateTime? Date)? Catalogue(string html, bool windows11)
    {
        var produit = windows11 ? "Windows 11" : "Windows 10";
        (Version Version, string Texte, DateTime? Date)? meilleure = null;
        foreach (Match ligne in LigneCatalogue().Matches(html))
        {
            var cellules = Cellule().Matches(ligne.Groups["contenu"].Value).Select(c => WebUtility.HtmlDecode(Balise().Replace(c.Groups[1].Value, " ")).Trim()).ToList();
            if (cellules.Count < 6 || !cellules[2].Contains(produit, StringComparison.OrdinalIgnoreCase) || !Version.TryParse(cellules[5], out var version))
                continue;
            DateTime? date = DateTime.TryParseExact(cellules[4], "M/d/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
            if (meilleure is null || version > meilleure.Value.Version)
                meilleure = (version, cellules[5], date);
        }
        return meilleure is { } m ? (m.Texte, m.Date) : null;
    }

    private static async Task<VersionConnue?> NvidiaAsync(PiloteMateriel pilote, HttpClient client, bool windows11, CancellationToken jeton)
    {
        const string Api = "https://www.nvidia.com/Download/API/lookupValueSearch.aspx";
        var series = ListeNvidia(await client.GetStringAsync($"{Api}?TypeID=2", jeton));
        foreach (var serie in SeriesProbables(series, pilote.Materiel).Take(4))
        {
            var produit = ListeNvidia(await client.GetStringAsync($"{Api}?TypeID=3&ParentID={serie.Id}", jeton))
                .FirstOrDefault(p => MemeCarte(p.Nom, pilote.Materiel));
            if (produit.Nom is null)
                continue;
            var reponse = await client.GetStringAsync("https://gfwsl.geforce.com/services_toolkit/services/com/nvidia/services/AjaxDriverService.php"
                + $"?func=DriverManualLookup&psid={serie.Id}&pfid={produit.Id}&osID={(windows11 ? 135 : 57)}&languageCode=1033&isWHQL=1&dch=1&sort1=0&numberOfResults=1", jeton);
            return ReponseNvidia(reponse) is { } derniere && VersionNvidia(pilote.Version) is { } installee
                ? Comparer(derniere.Version, installee, derniere.Date, "NVIDIA", derniere.Page ?? Nvidia)
                : null;
        }
        return null;
    }

    internal static IReadOnlyList<(string Nom, int Id)> ListeNvidia(string xml) =>
        XDocument.Parse(xml).Descendants("LookupValue")
            .Select(v => ((string?)v.Element("Name") ?? "", int.TryParse((string?)v.Element("Value"), out var id) ? id : 0))
            .Where(v => v.Item1.Length > 0 && v.Item2 > 0)
            .ToList();

    /// <summary>Les séries GeForce où chercher la carte, la plus probable d'abord (« RTX 4070 » : la série RTX 40).</summary>
    internal static IEnumerable<(string Nom, int Id)> SeriesProbables(IEnumerable<(string Nom, int Id)> series, string carte)
    {
        bool portable = carte.Contains("Laptop", StringComparison.OrdinalIgnoreCase) || carte.Contains("Notebook", StringComparison.OrdinalIgnoreCase);
        var famille = FamilleGeForce().Match(carte) is { Success: true } m ? $"{m.Groups[1].Value} {m.Groups[2].Value}" : null;
        return series.Where(s => s.Nom.StartsWith("GeForce", StringComparison.OrdinalIgnoreCase)
                && s.Nom.Contains("Notebook", StringComparison.OrdinalIgnoreCase) == portable)
            .OrderByDescending(s => famille is not null && s.Nom.Contains(famille + " ", StringComparison.OrdinalIgnoreCase));
    }

    private static bool MemeCarte(string nom, string carte) =>
        Normal(nom).Equals(Normal(carte), StringComparison.OrdinalIgnoreCase);

    private static string Normal(string nom) => Regex.Replace(nom.Replace("NVIDIA", "", StringComparison.OrdinalIgnoreCase), @"\s+", " ").Trim();

    internal static (string Version, DateTime? Date, string? Page)? ReponseNvidia(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("IDS", out var ids) || ids.ValueKind != JsonValueKind.Array || ids.GetArrayLength() == 0
            || !ids[0].TryGetProperty("downloadInfo", out var info) || !info.TryGetProperty("Version", out var version) || version.GetString() is not { Length: > 0 } texte)
            return null;
        DateTime? date = info.TryGetProperty("ReleaseDateTime", out var d) && DateTime.TryParseExact(d.GetString(), "ddd MMM dd, yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var jour) ? jour : null;
        var page = info.TryGetProperty("DetailsURL", out var u) && Uri.TryCreate(u.GetString(), UriKind.Absolute, out var adresse)
            && adresse.Scheme == Uri.UriSchemeHttps && adresse.Host.EndsWith("nvidia.com", StringComparison.OrdinalIgnoreCase) ? adresse.ToString() : null;
        return (texte, date, page);
    }

    internal static VersionConnue Comparer(string derniere, string installee, DateTime? date, string source, string? page) =>
        new(derniere, date, source, page, Version.TryParse(derniere, out var a) && Version.TryParse(installee, out var b) && a > b);

    // --- Outils ---

    private static string Marque(string fournisseur) =>
        fournisseur.StartsWith("Advanced Micro Devices", StringComparison.OrdinalIgnoreCase) || fournisseur.StartsWith("AMD", StringComparison.OrdinalIgnoreCase) ? "AMD"
        : fournisseur.StartsWith("Intel", StringComparison.OrdinalIgnoreCase) ? "Intel"
        : fournisseur.StartsWith("Realtek", StringComparison.OrdinalIgnoreCase) ? "Realtek"
        : fournisseur.StartsWith("NVIDIA", StringComparison.OrdinalIgnoreCase) ? "NVIDIA"
        : fournisseur.Trim();

    private static string Plusieurs(IEnumerable<PeripheriquePilote> pilotes) =>
        pilotes.Select(p => p.Version).Distinct().Count() is var n && n == 1 ? pilotes.First().Version : $"{n} pilotes";

    private static string Texte(object? valeur) => (valeur as string ?? "").Trim();

    private static string? RadeonSoftware()
    {
        using var classe = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
        foreach (var nom in classe?.GetSubKeyNames().Where(n => n.Length == 4 && n.All(char.IsAsciiDigit)) ?? [])
            using (var cle = classe!.OpenSubKey(nom))
                if (cle?.GetValue("RadeonSoftwareVersion") is string version && version.Length > 0)
                    return version;
        return null;
    }

    private static string? ProgrammeInstalle(string nom)
    {
        foreach (var racine in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
        {
            using var liste = Registry.LocalMachine.OpenSubKey(racine);
            foreach (var sous in liste?.GetSubKeyNames() ?? [])
                using (var cle = liste!.OpenSubKey(sous))
                    if (cle?.GetValue("DisplayName") as string == nom && cle.GetValue("DisplayVersion") is string version)
                        return version;
        }
        return null;
    }

    [GeneratedRegex(@"Wi-?Fi|Wireless|WLAN|802\.11", RegexOptions.IgnoreCase)]
    private static partial Regex SansFil();

    [GeneratedRegex(@"^AMD Radeon RX (?<modele>(?<serie>[5-9])\d{3})(?: (?<suffixe>XTX|XT|GRE))?$", RegexOptions.IgnoreCase)]
    private static partial Regex Radeon();

    [GeneratedRegex(@"\b[ABX]\d{3}E?\b", RegexOptions.IgnoreCase)]
    private static partial Regex Puce();

    [GeneratedRegex(@"\b(RTX|GTX)\s?(\d{2})\d{2}\b", RegexOptions.IgnoreCase)]
    private static partial Regex FamilleGeForce();

    [GeneratedRegex(@"<tr id=""[0-9a-fA-F-]+_R\d+""[^>]*>(?<contenu>.*?)</tr>", RegexOptions.Singleline)]
    private static partial Regex LigneCatalogue();

    [GeneratedRegex(@"<td[^>]*>(.*?)</td>", RegexOptions.Singleline)]
    private static partial Regex Cellule();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex Balise();
}
