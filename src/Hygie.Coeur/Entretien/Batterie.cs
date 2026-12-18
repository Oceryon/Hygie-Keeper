using System.Globalization;
using System.Management;
using System.Xml.Linq;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Entretien;

/// <summary>Une batterie, telle que le rapport de Windows la décrit. Capacités en mWh.</summary>
/// <param name="Cycles">Charges complètes cumulées ; null si la batterie ne le dit pas.</param>
public sealed record EtatBatterie(string Nom, long CapaciteOrigine, long CapaciteActuelle, int? Cycles)
{
    /// <summary>Part de la capacité d'origine encore disponible, en pour cent.</summary>
    public int Sante => CapaciteOrigine <= 0 ? 0 : (int)Math.Round(Math.Min(100.0, 100.0 * CapaciteActuelle / CapaciteOrigine));

    public string Detail => $"{CapaciteActuelle:N0} mWh sur {CapaciteOrigine:N0} mWh" + (Cycles is { } c ? $", {c} cycles de charge" : "");

    public string Avis => Sante switch
    {
        >= 80 => "En bonne forme.",
        >= 60 => "Usée : l'autonomie a nettement baissé. Rien d'urgent, mais une batterie de rechange se prévoit.",
        _ => "Très usée : elle ne tient plus qu'une petite part de sa charge d'origine. Si le portable s'éteint sans prévenir, il est temps de la changer.",
    };
}

/// <summary>
/// L'usure de la batterie d'un portable, par le rapport de batterie de Windows (powercfg /batteryreport), qui ne
/// demande pas de droits particuliers. Un PC fixe n'a pas de batterie : rien n'est affiché.
/// </summary>
public static class Batterie
{
    public static bool Presente()
    {
        using var recherche = new ManagementObjectSearcher("SELECT DeviceID FROM Win32_Battery");
        using var resultats = recherche.Get();
        return resultats.Count > 0;
    }

    public static async Task<IReadOnlyList<EtatBatterie>> LireAsync(CancellationToken jeton = default)
    {
        var fichier = Path.Combine(Path.GetTempPath(), $"hygie-batterie-{Guid.NewGuid():N}.xml");
        try
        {
            var (code, _) = await OutilsWindows.ExecuterAsync("powercfg.exe", $"/batteryreport /xml /output \"{fichier}\"", TimeSpan.FromMinutes(1), jeton);
            return code == 0 && File.Exists(fichier) ? Lire(await File.ReadAllTextAsync(fichier, jeton)) : [];
        }
        finally
        {
            try { File.Delete(fichier); }
            catch (IOException) { }
        }
    }

    /// <summary>Le rapport complet, lisible, que Windows ouvre dans le navigateur.</summary>
    public static async Task<string?> RapportAsync(CancellationToken jeton = default)
    {
        var fichier = Path.Combine(Path.GetTempPath(), "hygie-rapport-batterie.html");
        var (code, _) = await OutilsWindows.ExecuterAsync("powercfg.exe", $"/batteryreport /output \"{fichier}\"", TimeSpan.FromMinutes(1), jeton);
        return code == 0 && File.Exists(fichier) ? fichier : null;
    }

    /// <summary>Les batteries du rapport XML. Les éléments sont lus par leur nom local : l'espace de noms change d'une version de Windows à l'autre.</summary>
    internal static IReadOnlyList<EtatBatterie> Lire(string xml)
    {
        try
        {
            return XDocument.Parse(xml).Descendants().Where(e => e.Name.LocalName == "Battery")
                .Select(b =>
                {
                    string Champ(string nom) => b.Elements().FirstOrDefault(e => e.Name.LocalName == nom)?.Value.Trim() ?? "";
                    long.TryParse(Champ("DesignCapacity"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var origine);
                    long.TryParse(Champ("FullChargeCapacity"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var actuelle);
                    int? cycles = int.TryParse(Champ("CycleCount"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var c) && c > 0 ? c : null;
                    var nom = string.Join(" ", new[] { Champ("Manufacturer"), Champ("Id") }.Where(s => s.Length > 0));
                    return new EtatBatterie(nom.Length > 0 ? nom : "Batterie", origine, actuelle, cycles);
                })
                .Where(b => b.CapaciteOrigine > 0 && b.CapaciteActuelle > 0)
                .ToList();
        }
        catch (System.Xml.XmlException)
        {
            return [];
        }
    }
}
