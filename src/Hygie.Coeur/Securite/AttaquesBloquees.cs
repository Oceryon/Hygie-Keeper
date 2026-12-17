using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Xml.Linq;
using Hygie.Coeur.Supervision;

namespace Hygie.Coeur.Securite;

/// <summary>
/// Ce que Windows et l'antivirus ont déjà arrêté, lu dans leurs journaux. Les événements bavards n'y sont pas : un
/// navigateur qui se prive lui-même d'un droit (n° 10 et 12) en écrit des centaines, sans que personne n'attaque.
/// </summary>
public static class AttaquesBloquees
{
    /// <summary>Techniques d'exploitation arrêtées dans un programme : lecture de ses adresses, détournement de sa pile, appels simulés.</summary>
    internal const string Exploitation = "Microsoft-Windows-Security-Mitigations/UserMode", Pilotes = "Microsoft-Windows-CodeIntegrity/Operational",
        Defender = "Microsoft-Windows-Windows Defender/Operational";

    internal static readonly string FiltreExploitation = SondeJournal.Filtre(("Microsoft-Windows-Security-Mitigations", [14, 16, 18, 20, 22, 24]));
    internal static readonly string FiltrePilotes = SondeJournal.Filtre(("Microsoft-Windows-CodeIntegrity", [3023, 3077]));
    internal static readonly int[] NumerosDefender = [1116, 1117, 1121, 1123, 1126, 1127];

    private static readonly Dictionary<string, string> Regles = new(StringComparer.OrdinalIgnoreCase)
    {
        [ReglagesDefender.Regles[0]] = "pilote vulnérable déposé",
        [ReglagesDefender.Regles[1]] = "lecture des mots de passe en mémoire",
        [ReglagesDefender.Regles[2]] = "programme lancé depuis un courrier",
        [ReglagesDefender.Regles[3]] = "programme lancé par Outlook ou Teams",
    };

    /// <summary>Du plus récent au plus ancien. Un journal illisible sans droits d'administrateur est passé.</summary>
    public static IReadOnlyList<Vu> Lire(DateTime depuis, int maximum = 200)
    {
        var vus = new List<Vu>();
        var traitees = new HashSet<string>();
        foreach (var (journal, filtre, decrire) in new (string, string, Func<EventRecord, Vu?>)[]
        {
            (Defender, SondeJournal.Filtre(("Microsoft-Windows-Windows Defender", NumerosDefender)), CatalogueSupervision.Defender),
            (Exploitation, FiltreExploitation, Decrire), (Pilotes, FiltrePilotes, Decrire),
        })
            try
            {
                var requete = $"*[System[({filtre}) and TimeCreated[@SystemTime > '{depuis.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)}']]]";
                using var lecteur = new EventLogReader(new EventLogQuery(journal, PathType.LogName, requete) { ReverseDirection = true });
                for (int i = 0; i < maximum && lecteur.ReadEvent() is { } e; i++)
                    using (e)
                        // Du plus récent au plus ancien : une menace traitée a déjà dit ce que sa détection répéterait.
                        if (!(journal == Defender && (e.Id == 1117 && !traitees.Add(SondeJournal.Propriete(e, 2)) || e.Id == 1116 && traitees.Contains(SondeJournal.Propriete(e, 2))))
                            && decrire(e) is { } vu)
                            vus.Add(vu with { Date = e.TimeCreated });
            }
            catch (Exception e) when (e is EventLogException or UnauthorizedAccessException) { Systeme.Suivi.NoterErreur("attaques bloquées", e); }
        return vus.OrderByDescending(v => v.Date).Take(maximum).ToList();
    }

    internal static Vu Decrire(EventRecord e) => Decrire(e.Id, nom => Donnee(e, nom), SondeJournal.Message(e));

    internal static Vu Decrire(int numero, Func<string, string> donnee, string message) => numero switch
    {
        1121 => new(Gravite.Attention, $"Technique d'attaque bloquée : {Regles.GetValueOrDefault(donnee("ID").Trim('{', '}'), "règle de Defender")}", Vers(donnee("Process Name"), donnee("Path"))),
        1123 or 1127 => new(Gravite.Attention, $"{Nom(donnee("Process Name"))} empêché d'écrire dans un dossier protégé", donnee("Path")),
        1126 => new(Gravite.Attention, $"Adresse dangereuse bloquée : {donnee("Destination")}", donnee("Process Name") is { Length: > 0 } p ? $"Demandée par {p}." : ""),
        3023 or 3077 => new(Gravite.Attention, "Windows a refusé un pilote ou un programme", message),
        _ => new(Gravite.Alerte, $"Tentative d'exploitation bloquée dans {Nom(donnee("ProcessPath"))}", $"{message} Un vieux logiciel de protection de jeux peut aussi en déclencher."),
    };

    private static string Nom(string chemin) => Path.GetFileName(chemin) is { Length: > 0 } nom ? nom : "un programme";

    private static string Vers(string programme, string cible) => programme.Length == 0 ? cible : cible.Length == 0 ? programme : $"{programme} vers {cible}";

    /// <summary>Par son nom : le rang des champs change d'une version de Windows à l'autre.</summary>
    private static string Donnee(EventRecord e, string nom)
    {
        try { return XElement.Parse(e.ToXml()).Descendants().FirstOrDefault(d => d.Name.LocalName == "Data" && (string?)d.Attribute("Name") == nom)?.Value.Trim() ?? ""; }
        catch (Exception x) when (x is EventLogException or System.Xml.XmlException) { return ""; }
    }
}
