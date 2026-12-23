using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Hygie.Coeur.Pilotes;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Optimisation;

public sealed record LigneFiche(string Sujet, string Valeur);

public sealed record ThemeFiche(string Nom, IReadOnlyList<LigneFiche> Lignes);

/// <summary>
/// De quoi est fait ce PC, à lire ou à coller dans une demande d'aide. Rien qui identifie la machine ou son
/// propriétaire : ni numéro de série, ni clé de licence, ni nom d'utilisateur, ni adresse réseau.
/// </summary>
public static partial class FichePc
{
    public static IReadOnlyList<ThemeFiche> Lire() =>
        new[]
        {
            Theme("Windows", Windows),
            Theme("Processeur", Processeur),
            Theme("Mémoire", Memoire),
            Theme("Carte graphique", Graphique),
            Theme("Disques", Disques),
            Theme("Carte mère", CarteMere),
        }.Where(t => t.Lignes.Count > 0).ToList();

    private static ThemeFiche Theme(string nom, Func<IEnumerable<LigneFiche>> lire)
    {
        try { return new(nom, lire().Where(l => l.Valeur.Length > 0).ToList()); }
        catch (Exception e) when (e is ManagementException or COMException or UnauthorizedAccessException or IOException)
        {
            return new(nom, [new("Illisible", e.Message.Trim())]);
        }
    }

    private static IEnumerable<LigneFiche> Windows()
    {
        foreach (var s in Requete("SELECT Caption, OSArchitecture, InstallDate, LastBootUpTime FROM Win32_OperatingSystem"))
        {
            using var cle = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            yield return new("Édition", $"{Texte(s["Caption"])} {Texte(cle?.GetValue("DisplayVersion"))}".Replace("Microsoft ", "").Trim());
            yield return new("Version", $"{Environment.OSVersion.Version.Build}.{cle?.GetValue("UBR") ?? 0}, {Texte(s["OSArchitecture"])}");
            yield return new("Installé le", Date(s["InstallDate"]) is { } d ? $"{d:dd/MM/yyyy}" : "");
            yield return new("Allumé depuis", Date(s["LastBootUpTime"]) is { } a ? Duree(DateTime.Now - a) : "");
        }
    }

    private static IEnumerable<LigneFiche> Processeur() =>
        from p in Requete("SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed FROM Win32_Processor").ToList()
        from l in new LigneFiche[]
        {
            new("Modèle", Net(Texte(p["Name"]))),
            new("Cœurs", $"{p["NumberOfCores"]} cœurs, {p["NumberOfLogicalProcessors"]} fils d'exécution"),
            new("Fréquence de base", $"{Convert.ToInt32(p["MaxClockSpeed"] ?? 0) / 1000.0:0.0} GHz"),
        }
        select l;

    private static IEnumerable<LigneFiche> Memoire()
    {
        var barrettes = Requete("SELECT Capacity, ConfiguredClockSpeed, SMBIOSMemoryType, Manufacturer, PartNumber FROM Win32_PhysicalMemory").ToList();
        if (barrettes.Count == 0)
            yield break;
        yield return new("Total", FormatTaille.Texte(barrettes.Sum(b => Convert.ToInt64(b["Capacity"] ?? 0L))));
        foreach (var groupe in barrettes.GroupBy(b => $"{FormatTaille.Texte(Convert.ToInt64(b["Capacity"] ?? 0L))} {TypeMemoire(Convert.ToInt32(b["SMBIOSMemoryType"] ?? 0))}".Trim()
            + $" à {b["ConfiguredClockSpeed"]} MT/s, {Net($"{Texte(b["Manufacturer"])} {Texte(b["PartNumber"])}")}"))
            yield return new("Barrettes", $"{groupe.Count()} × {groupe.Key}");
    }

    private static IEnumerable<LigneFiche> Graphique()
    {
        foreach (var g in PilotesGraphiques.Lire())
        {
            yield return new("Modèle", g.Carte);
            yield return new("Pilote", $"{g.Logiciel ?? g.Version}, du {g.Date:dd/MM/yyyy}");
        }
        foreach (var ecran in Requete("SELECT CurrentHorizontalResolution, CurrentVerticalResolution, CurrentRefreshRate FROM Win32_VideoController")
            .Where(v => v["CurrentHorizontalResolution"] is not null)
            .Select(v => $"{v["CurrentHorizontalResolution"]} × {v["CurrentVerticalResolution"]} à {v["CurrentRefreshRate"]} Hz").Distinct())
            yield return new("Affichage", ecran);
    }

    private static IEnumerable<LigneFiche> Disques() =>
        SanteDisques.Lire().Select(d => new LigneFiche(d.Type, $"{Net(d.Nom)}, {FormatTaille.Texte(d.Taille)}, état : {d.Sante.ToLowerInvariant()}"));

    private static IEnumerable<LigneFiche> CarteMere()
    {
        foreach (var c in Requete("SELECT Manufacturer, Product FROM Win32_BaseBoard"))
            yield return new("Modèle", Net($"{Texte(c["Manufacturer"])} {Texte(c["Product"])}"));
        foreach (var b in Requete("SELECT SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS"))
            yield return new("BIOS", $"{Texte(b["SMBIOSBIOSVersion"])}" + (Date(b["ReleaseDate"]) is { } d ? $", du {d:dd/MM/yyyy}" : ""));
    }

    /// <summary>La fiche en texte, une ligne par renseignement, prête à coller.</summary>
    public static string EnTexte(IReadOnlyList<ThemeFiche> fiche)
    {
        var texte = new StringBuilder();
        foreach (var theme in fiche)
        {
            if (texte.Length > 0)
                texte.AppendLine();
            texte.AppendLine(theme.Nom);
            foreach (var ligne in theme.Lignes)
                texte.AppendLine($"- {ligne.Sujet} : {ligne.Valeur}");
        }
        return texte.ToString();
    }

    private static IEnumerable<ManagementObject> Requete(string question)
    {
        using var recherche = new ManagementObjectSearcher(question);
        foreach (ManagementObject o in recherche.Get())
            yield return o;
    }

    private static string Texte(object? valeur) => valeur?.ToString()?.Trim() ?? "";

    private static DateTime? Date(object? valeur) =>
        valeur is string s && s.Length >= 14 ? ManagementDateTimeConverter.ToDateTime(s) : null;

    internal static string Duree(TimeSpan d) =>
        d.TotalDays >= 2 ? $"{(int)d.TotalDays} jours" : d.TotalHours >= 1 ? $"{(int)d.TotalHours} h {d.Minutes:00}" : Mots.Nombre(Math.Max(1, (int)d.TotalMinutes), "minute");

    /// <summary>Retire ce que les fabricants ajoutent au nom : marques déposées, espaces multiples, mentions vides du BIOS.</summary>
    internal static string Net(string nom) => Espaces().Replace(Marques().Replace(nom, ""), " ").Trim();

    /// <summary>Codes de la norme SMBIOS 3.7, tableau 77.</summary>
    internal static string TypeMemoire(int code) => code switch { 24 => "DDR3", 26 => "DDR4", 30 => "LPDDR4", 34 => "DDR5", 35 => "LPDDR5", _ => "" };

    [GeneratedRegex(@"\((R|TM|C)\)|To Be Filled By O\.E\.M\.|Default string|\bUnknown\b", RegexOptions.IgnoreCase)]
    private static partial Regex Marques();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Espaces();
}
