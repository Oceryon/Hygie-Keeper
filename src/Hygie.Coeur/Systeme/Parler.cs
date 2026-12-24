using System.Globalization;

namespace Hygie.Coeur.Systeme;

/// <summary>
/// Ce qu'une langue a de propre et qui ne tient pas dans un dictionnaire : ses nombres, ses dates, ses petits mots de liaison.
/// Une langue de plus, c'est un fichier dans Langues et une ligne ici.
/// </summary>
internal sealed class Parler
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    public static Parler Anglais { get; } = new("en-US")
    {
        Et = " and ", Ou = " or ", Du = ", ", Le = " on ", LeEnTete = "on ", DuEnTete = "dated ", Mille = ",", Virgule = ".", Unite = " ", Pourcent = "%", ParSeconde = " per second",
        Date = (j, mois, a, _) => Unir(j.TrimStart('0'), Anglais!.MoisCourts[mois - 1], a), AvantHeure = ", ", Jour = (jour, j, mois, a) => Unir(jour, j, mois, a), MoisSeul = (mois, a) => mois + a,
    };

    public static Parler Espagnol { get; } = new("es-ES")
    {
        Et = " y ", Ou = " o ", Du = " del ", Le = " el ", LeEnTete = "el ", DuEnTete = "del ", Mille = "\u202F", Virgule = ",", Unite = "\u00A0", Pourcent = "\u00A0%", ParSeconde = " por segundo",
        // « 24/12/2026 » s'écrit comme en français.
        Date = (_, _, _, ecrite) => ecrite, AvantHeure = " a las ",
        Jour = (jour, j, mois, a) => Unir(jour, j, j.Length > 0 && mois.Length > 0 ? "de" : "", mois, a.Length > 0 && mois.Length > 0 ? "de" : "", a), MoisSeul = (mois, a) => a.Length == 0 ? mois : mois + " de" + a,
    };

    public static Parler Pour(string code) => code == "es" ? Espagnol : Anglais;

    private Parler(string culture)
    {
        var la = CultureInfo.GetCultureInfo(culture).DateTimeFormat;
        MoisCourts = la.AbbreviatedMonthNames;
        Mois = Paires(la, f => f.MonthNames, f => f.AbbreviatedMonthNames);
        Jours = Paires(la, f => f.DayNames, f => f.AbbreviatedDayNames);
    }

    public required string Et { get; init; }
    public required string Ou { get; init; }
    public required string Du { get; init; }
    public required string Le { get; init; }
    public required string LeEnTete { get; init; }
    public required string DuEnTete { get; init; }
    public required string Mille { get; init; }
    public required string Virgule { get; init; }
    /// <summary>Ce qui sépare un nombre de son unité.</summary>
    public required string Unite { get; init; }
    public required string Pourcent { get; init; }
    public required string ParSeconde { get; init; }
    public required string AvantHeure { get; init; }
    /// <summary>Une date en chiffres : le jour, le numéro du mois, l'année ou rien, et la date telle qu'écrite en français.</summary>
    public required Func<string, int, string, string, string> Date { get; init; }
    /// <summary>Une date en lettres, dont chaque partie peut manquer : « jeudi », « 24 », « décembre », « 2026 ».</summary>
    public required Func<string, string, string, string, string> Jour { get; init; }
    public required Func<string, string, string> MoisSeul { get; init; }

    public string[] MoisCourts { get; }
    /// <summary>Du nom français, entier ou abrégé, à celui de la langue.</summary>
    public Dictionary<string, string> Mois { get; }
    public Dictionary<string, string> Jours { get; }

    private static string Unir(params string[] parties) => string.Join(' ', parties.Where(p => p.Length > 0));

    private static Dictionary<string, string> Paires(DateTimeFormatInfo la, params Func<DateTimeFormatInfo, string[]>[] listes)
    {
        var paires = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var liste in listes)
            foreach (var (francais, traduit) in liste(Fr.DateTimeFormat).Zip(liste(la)).Where(p => p.First.Length > 0))
                paires.TryAdd(francais.TrimEnd('.'), traduit);
        return paires;
    }
}
