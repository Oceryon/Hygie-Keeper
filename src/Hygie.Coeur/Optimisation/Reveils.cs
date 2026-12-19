using System.Diagnostics.Eventing.Reader;
using System.Xml.Linq;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Optimisation;

/// <summary>Une sortie de veille, et ce qui l'a provoquée selon Windows.</summary>
public sealed record Reveil(DateTime Date, string Source)
{
    public bool LaNuit => Date.Hour < 6;
}

/// <summary>
/// « Mon PC se rallume tout seul » : les appareils autorisés à le sortir de veille (souris, clavier, carte réseau) et les
/// réveils récents notés par Windows. Lire ne demande aucun droit ; retirer à un appareil le droit de réveiller le PC
/// passe par powercfg, en administrateur, et se défait de la même façon.
/// </summary>
public static class Reveils
{
    public static async Task<IReadOnlyList<string>> AppareilsAsync(CancellationToken jeton = default)
    {
        var (code, sortie) = await OutilsWindows.ExecuterAsync("powercfg.exe", "/devicequery wake_armed", TimeSpan.FromSeconds(30), jeton);
        return code == 0 ? Appareils(sortie) : [];
    }

    /// <summary>Une ligne par appareil ; « NONE » quand aucun ne peut réveiller le PC.</summary>
    internal static IReadOnlyList<string> Appareils(string sortie) =>
        sortie.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.Equals("NONE", StringComparison.OrdinalIgnoreCase) && !l.Equals("AUCUN", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.Ordinal).ToList();

    public static Task<string?> NePlusReveillerAsync(string appareil, CancellationToken jeton = default) => PowercfgAsync("/devicedisablewake", appareil, jeton);

    public static Task<string?> RendreLeReveilAsync(string appareil, CancellationToken jeton = default) => PowercfgAsync("/deviceenablewake", appareil, jeton);

    private static async Task<string?> PowercfgAsync(string commande, string appareil, CancellationToken jeton)
    {
        if (!NomSur(appareil))
            return "Ce nom d'appareil ne se passe pas à powercfg sans risque : règle-le dans le Gestionnaire de périphériques, onglet Gestion de l'alimentation.";
        var (code, sortie) = await OutilsWindows.ExecuterAsync("powercfg.exe", Arguments(commande, appareil), TimeSpan.FromSeconds(30), jeton);
        return code == 0 ? null : sortie.Trim() is { Length: > 0 } s ? s : $"powercfg a refusé (code {code}).";
    }

    internal static string Arguments(string commande, string appareil) => $"{commande} \"{appareil}\"";

    internal static bool NomSur(string nom) => nom.Length is > 0 and <= 200 && !nom.Any(c => c == '"' || char.IsControl(c)) && !nom.EndsWith('\\');

    /// <summary>Les réveils notés par Windows depuis cette date, le plus récent d'abord.</summary>
    public static IReadOnlyList<Reveil> Lire(DateTime depuis)
    {
        var quand = depuis.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.000Z", System.Globalization.CultureInfo.InvariantCulture);
        var requete = new EventLogQuery("System", PathType.LogName,
            $"*[System[Provider[@Name='Microsoft-Windows-Power-Troubleshooter'] and EventID=1 and TimeCreated[@SystemTime>='{quand}']]]") { ReverseDirection = true };
        var liste = new List<Reveil>();
        using var lecteur = new EventLogReader(requete);
        for (var e = lecteur.ReadEvent(); e is not null && liste.Count < 200; e = lecteur.ReadEvent())
            using (e)
                liste.Add(new Reveil(e.TimeCreated ?? DateTime.Now, Source(e.ToXml())));
        return liste;
    }

    /// <summary>La source se lit par son nom dans l'événement : sa place change d'une version de Windows à l'autre.</summary>
    internal static string Source(string xml)
    {
        try
        {
            var donnees = XDocument.Parse(xml).Descendants().Where(d => d.Name.LocalName == "Data").ToList();
            string Champ(string nom) => donnees.FirstOrDefault(d => (string?)d.Attribute("Name") == nom)?.Value.Trim() ?? "";
            return Champ("WakeSourceText") is { Length: > 0 } texte ? texte : "Inconnue";
        }
        catch (System.Xml.XmlException)
        {
            return "Inconnue";
        }
    }

    /// <summary>Ce que les réveils de la nuit laissent penser, et quoi faire.</summary>
    public static string Avis(IReadOnlyList<Reveil> reveils, int appareils)
    {
        int nuit = reveils.Count(r => r.LaNuit);
        var debut = reveils.Count == 0 ? "Aucun réveil noté depuis un mois."
            : $"{Mots.Nombre(reveils.Count, "réveil")} en un mois" + (nuit > 0 ? $", dont {nuit} la nuit." : ".");
        if (nuit == 0)
            return debut + (appareils > 0 ? $" {Mots.Nombre(appareils, "appareil peut", "appareils peuvent")} réveiller le PC." : "");
        bool minuteur = reveils.Where(r => r.LaNuit).Any(r => r.Source.Contains("minuteur", StringComparison.OrdinalIgnoreCase) || r.Source.Contains("timer", StringComparison.OrdinalIgnoreCase));
        return debut + (minuteur
            ? " Un minuteur en est la cause : souvent la maintenance ou une mise à jour de Windows. Les options d'alimentation (« Autoriser les minuteurs de réveil ») le coupent."
            : " Une souris qui bouge ou une carte réseau suffit : « Ne plus réveiller » leur retire ce droit, le bouton d'alimentation reste.");
    }
}
