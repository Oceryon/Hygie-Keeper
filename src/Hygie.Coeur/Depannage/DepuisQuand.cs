using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Xml.Linq;
using Hygie.Coeur.Entretien;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Supervision;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Depannage;

public enum GenreChangement { Windows, Pilote, MisAJour, Installe, Retire, Service, Hygie }

/// <summary>Ce qui ne va plus, tel qu'on le dit ; sert à montrer d'abord ce qui peut y toucher.</summary>
public enum Souci { Autre, Son, Image, Reseau, Impression, Appareil, Lenteur, Logiciel }

/// <param name="Touche">Le domaine d'un pilote (son, image, réseau…) ; <see cref="Souci.Autre"/> s'il n'en dit rien.</param>
/// <param name="JourSeul">Windows n'a noté que le jour, pas l'heure.</param>
public sealed record Changement(DateTime Date, GenreChangement Genre, string Nom, string Detail = "", Souci Touche = Souci.Autre, bool JourSeul = false);

/// <summary>Quand le souci a commencé, aussi précis qu'on s'en souvient : entre <paramref name="Debut"/> et <paramref name="Fin"/>.</summary>
public sealed record Epoque(string Nom, DateTime Debut, DateTime Fin);

/// <param name="Premiers">Ceux qui peuvent toucher à ce souci, du plus proche au plus lointain.</param>
public sealed record Rapprochement(IReadOnlyList<Changement> Premiers, IReadOnlyList<Changement> Autres);

/// <summary>
/// Ce qui a changé sur le PC juste avant qu'un souci commence, d'après ce que Windows note lui-même : cela marche donc
/// aussi pour les jours où Hygie ne tournait pas. Un voisinage de dates n'est pas une preuve, et la page le dit.
/// </summary>
public static class DepuisQuand
{
    /// <summary>De quoi savoir si un logiciel était déjà là, avant la période regardée.</summary>
    private static readonly TimeSpan Memoire = TimeSpan.FromDays(30);

    public const string Page = "Ça ne marche pas › Depuis quand ?";

    /// <summary>On remarque un souci après coup : on regarde les jours d'avant.</summary>
    internal static readonly TimeSpan Recul = TimeSpan.FromDays(4);

    /// <summary>Au-delà, une série d'installations le même jour par le même éditeur ne fait qu'une ligne.</summary>
    private const int Serie = 4;

    public static IReadOnlyList<Epoque> Epoques(DateTime maintenant)
    {
        var jour = maintenant.Date;
        return
        [
            new("aujourd'hui", jour, maintenant), new("hier", jour.AddDays(-1), jour), new("il y a deux ou trois jours", jour.AddDays(-3), jour.AddDays(-1)),
            new("il y a une semaine", jour.AddDays(-9), jour.AddDays(-5)), new("il y a deux semaines", jour.AddDays(-18), jour.AddDays(-11)), new("il y a un mois", jour.AddDays(-40), jour.AddDays(-23)),
        ];
    }

    /// <summary>Un jour précis, quand une mesure le donne : les durées d'allumage, par exemple.</summary>
    public static Epoque Le(DateTime jour) => new($"le {jour:dd/MM/yyyy}", jour.Date, jour.Date.AddDays(1));

    /// <summary>Lit tout ce que Windows a noté entre ces dates. Une source refusée se dit, et n'empêche pas les autres.</summary>
    public static (IReadOnlyList<Changement> Changements, IReadOnlyList<string> NonLus) Lire(Epoque epoque)
    {
        var lectures = new Lectures("depuis quand");
        var (debut, fin) = (epoque.Debut - Recul, epoque.Fin);
        // Le journal des pilotes se lit plus loin en arrière : sans l'ancienne version, rien ne dit que celle-ci est nouvelle.
        var pilotes = lectures.Essayer("les pilotes", () => Pilotes(Evenements("Microsoft-Windows-Kernel-PnP/Configuration", "EventID=400", debut.AddDays(-60), fin)), []);
        var installes = lectures.Essayer("les installations", () => Installations(Evenements("Application", "Provider[@Name='MsiInstaller'] and (EventID=1033 or EventID=1034)", debut - Memoire, fin)), []);
        var inscrits = lectures.Essayer("les programmes", () => Inscrits(new InventaireProgrammes(SourcesProgrammes.Systeme()).ListerTout()), []);
        var windows = lectures.Essayer("Windows Update", () => DeWindows(WindowsUpdate.Historique()), []);
        var services = lectures.Essayer("le journal d'Hygie", () => DuJournal(new JournalSupervision(JournalSupervision.DossierParDefaut).Lire(debut)), []);
        var hygie = lectures.Essayer("l'historique d'Hygie", () => DHygie(Historique.Lire()), []);
        return (Reunir([.. windows, .. pilotes, .. installes, .. inscrits, .. services, .. hygie], debut, fin), lectures.Manquees);
    }

    /// <summary>Un même logiciel vu par deux sources ne se dit qu'une fois, par celle qui sait l'heure ; une longue série fait une ligne.</summary>
    internal static IReadOnlyList<Changement> Reunir(IReadOnlyList<Changement> tous, DateTime debut, DateTime fin)
    {
        var retenus = tous.Where(c => c.Date >= (c.JourSeul ? debut.Date : debut) && c.Date <= fin)
            .GroupBy(c => (c.Date.Date, CatalogueSupervision.Versions.Racine(c.Nom).ToUpperInvariant(), c.Genre == GenreChangement.MisAJour ? GenreChangement.Installe : c.Genre))
            .Select(g => g.OrderBy(c => c.JourSeul).ThenBy(c => c.Genre).ThenByDescending(c => c.Date).First());
        return retenus.GroupBy(c => (c.Date.Date, c.Genre, Editeur: c.Genre is GenreChangement.Installe or GenreChangement.MisAJour or GenreChangement.Retire ? c.Detail : c.Nom))
            .SelectMany(g => g.Count() < Serie || g.Key.Editeur.Length == 0 ? g.ToList()
                : (List<Changement>)[g.MaxBy(c => c.Date)! with { Nom = g.Key.Editeur, Detail = $"{Mots.Nombre(g.Count(), "élément")}, dont {string.Join(", ", g.Select(c => c.Nom).Order(StringComparer.CurrentCultureIgnoreCase).Take(3))}" }])
            .OrderByDescending(c => c.Date).ToList();
    }

    public static Rapprochement Rapprocher(IReadOnlyList<Changement> changements, Souci souci)
    {
        var parQuestion = changements.ToLookup(c => Concerne(c, souci));
        return new(parQuestion[true].ToList(), parQuestion[false].ToList());
    }

    /// <summary>Une mise à jour de Windows remplace un peu de tout : elle concerne tous les soucis.</summary>
    internal static bool Concerne(Changement c, Souci souci) => souci != Souci.Autre && (c.Genre == GenreChangement.Windows || souci switch
    {
        Souci.Lenteur => c.Genre is GenreChangement.Installe or GenreChangement.MisAJour or GenreChangement.Service || c.Touche == Souci.Image,
        Souci.Logiciel => c.Genre is GenreChangement.Installe or GenreChangement.MisAJour or GenreChangement.Retire or GenreChangement.Hygie,
        _ => c.Touche == souci,
    });

    // --- Les pilotes ---

    /// <summary>
    /// Windows note chaque appareil qu'il configure, même quand rien n'a changé. Seuls comptent un pilote dont la version
    /// n'est plus celle d'avant, et un pilote jamais vu alors que le journal remonte assez loin pour le savoir.
    /// </summary>
    internal static IReadOnlyList<Changement> Pilotes(IEnumerable<string> evenements)
    {
        var vus = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var trouves = new List<Changement>();
        DateTime? premier = null;
        foreach (var (date, d, _, _) in evenements.Select(Decoder).OrderBy(e => e.Date))
        {
            premier ??= date;
            var paquet = d.GetValueOrDefault("DriverPackageId", "");
            // « oem81.inf » : apporté par un fabricant. Les autres sont ceux de Windows, et suivent ses mises à jour.
            if (!d.GetValueOrDefault("DriverName", "").StartsWith("oem", StringComparison.OrdinalIgnoreCase) || paquet.IndexOf(".inf", StringComparison.OrdinalIgnoreCase) is not (> 0 and var fin))
                continue;
            var (nom, version, fabricant) = (paquet[..fin], d.GetValueOrDefault("DriverVersion", ""), d.GetValueOrDefault("DriverProvider", ""));
            bool connu = vus.TryGetValue(nom, out var avant);
            vus[nom] = version;
            if (connu ? avant == version : date - premier < TimeSpan.FromDays(7))
                continue;
            var touche = Domaine(d.GetValueOrDefault("ClassGuid", ""));
            trouves.Add(new(date, GenreChangement.Pilote, $"{Nommer(touche)}{(fabricant.Length > 0 ? $" {fabricant}" : "")}", connu ? $"version {avant} remplacée par {version}" : $"version {version}, nouveau sur ce PC", touche));
        }
        // Une carte son ou graphique pose plusieurs morceaux d'un coup.
        return trouves.GroupBy(c => (c.Nom, c.Date.Date)).Select(g => g.MaxBy(c => c.Date)!).ToList();
    }

    private static string Nommer(Souci touche) => touche switch
    {
        Souci.Son => "Pilote du son",
        Souci.Image => "Pilote de l'affichage",
        Souci.Reseau => "Pilote du réseau",
        Souci.Impression => "Pilote d'imprimante",
        Souci.Appareil => "Pilote d'appareil",
        _ => "Pilote",
    };

    /// <summary>Les classes d'appareils de Windows, celles que Microsoft documente.</summary>
    internal static Souci Domaine(string classe) => classe.Trim('{', '}').ToLowerInvariant() switch
    {
        "4d36e96c-e325-11ce-bfc1-08002be10318" or "c166523c-fe0c-4a94-a586-f1a80cfbbf3e" => Souci.Son,
        "4d36e968-e325-11ce-bfc1-08002be10318" or "4d36e96e-e325-11ce-bfc1-08002be10318" => Souci.Image,
        "4d36e972-e325-11ce-bfc1-08002be10318" or "e0cbf06c-cd8b-4647-bb8a-263b43f0f974" => Souci.Reseau,
        "4d36e979-e325-11ce-bfc1-08002be10318" or "1ed2bbf9-11f0-4084-b21f-ad83a8e6dcdc" => Souci.Impression,
        "36fc9e60-c465-11cf-8056-444553540000" or "745a17a0-74d3-11d0-b6fe-00a0c90f57da" or "4d36e96b-e325-11ce-bfc1-08002be10318" or "4d36e96f-e325-11ce-bfc1-08002be10318"
            or "ca3e7ab9-b4c3-4ae6-8251-579ef933890f" or "6bdd1fc6-810f-11d0-bec7-08002be2092f" => Souci.Appareil,
        _ => Souci.Autre,
    };

    // --- Les logiciels ---

    /// <summary>Installé puis retiré dans l'heure, sous le même nom sans son numéro : c'est une mise à jour.</summary>
    internal static IReadOnlyList<Changement> Installations(IEnumerable<string> evenements)
    {
        var lus = evenements.Select(Decoder).Where(e => e.Suite.Count >= 5 && e.Suite[3] == "0" && e.Suite[0].Length > 0).ToList();
        string Cle(string nom) => CatalogueSupervision.Versions.Racine(nom).ToUpperInvariant();
        var poses = lus.Where(e => e.Id == 1033).ToList();
        var retires = lus.Where(e => e.Id == 1034).ToList();
        bool EnsembleDe((DateTime Date, IReadOnlyDictionary<string, string> D, IReadOnlyList<string> Suite, int Id) e, IEnumerable<(DateTime Date, IReadOnlyDictionary<string, string> D, IReadOnlyList<string> Suite, int Id)> autres) =>
            autres.Any(a => (a.Date - e.Date).Duration() <= TimeSpan.FromHours(1) && Cle(a.Suite[0]) == Cle(e.Suite[0]));
        // Réparé ou reposé à l'identique, comme certains le font chaque jour : rien n'a changé.
        bool Repose((DateTime Date, IReadOnlyDictionary<string, string> D, IReadOnlyList<string> Suite, int Id) e) =>
            poses.Where(p => p.Date < e.Date && p.Suite[0] == e.Suite[0] && p.Suite[1] == e.Suite[1]).Select(p => (DateTime?)p.Date).Max() is { } avant && !retires.Any(r => r.Date >= avant && r.Date <= e.Date && Cle(r.Suite[0]) == Cle(e.Suite[0]));
        return [.. poses.Where(e => !Repose(e)).Select(e => new Changement(e.Date, EnsembleDe(e, retires) ? GenreChangement.MisAJour : GenreChangement.Installe, e.Suite[0], Editeur(e.Suite[4]))),
            .. retires.Where(e => !EnsembleDe(e, poses)).Select(e => new Changement(e.Date, GenreChangement.Retire, e.Suite[0], Editeur(e.Suite[4])))];

        static string Editeur(string texte) => texte == "(NULL)" ? "" : texte;
    }

    /// <summary>La plupart des logiciels ne passent pas par l'installateur de Windows, et n'y notent que le jour de leur dernière pose.</summary>
    internal static IReadOnlyList<Changement> Inscrits(IEnumerable<ProgrammeInstalle> programmes) =>
        programmes.Where(p => p.DateInstallation is not null && !p.Nom.StartsWith(Produit.Nom, StringComparison.OrdinalIgnoreCase))
            .Select(p => new Changement(p.DateInstallation!.Value.Date, GenreChangement.Installe, p.Nom, p.Editeur ?? "", JourSeul: true)).ToList();

    internal static IReadOnlyList<Changement> DeWindows(IEnumerable<MiseAJourWindows> historique) =>
        historique.Where(m => m.Issue is IssueMiseAJour.Reussie or IssueMiseAJour.ReussieAvecErreurs)
            .Select(m => new Changement(m.Date, m.Kb is null ? GenreChangement.MisAJour : GenreChangement.Windows, m.Titre)).ToList();

    /// <summary>Du journal des veilleurs, seulement ce que Windows ne note pas ailleurs.</summary>
    internal static IReadOnlyList<Changement> DuJournal(IEnumerable<Evenement> journal) =>
        journal.Where(e => e.Veilleur == "services").Select(e => new Changement(e.Date, GenreChangement.Service, e.Titre)).ToList();

    /// <summary>Hygie aussi change des choses : elle se met dans la liste.</summary>
    internal static IReadOnlyList<Changement> DHygie(IEnumerable<EntreeHistorique> historique) =>
        historique.Where(h => h.Elements > 0).Select(h => new Changement(h.Date, GenreChangement.Hygie, h.Origine, Mots.Nombre(h.Elements, "élément"))).ToList();

    // --- Lecture ---

    private static IEnumerable<string> Evenements(string journal, string filtre, DateTime debut, DateTime fin)
    {
        static string Heure(DateTime d) => d.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);
        var requete = new EventLogQuery(journal, PathType.LogName, $"*[System[{filtre} and TimeCreated[@SystemTime>='{Heure(debut)}' and @SystemTime<='{Heure(fin)}']]]");
        using var lecteur = new EventLogReader(requete);
        while (lecteur.ReadEvent() is { } e)
            using (e)
                yield return e.ToXml();
    }

    private static (DateTime Date, IReadOnlyDictionary<string, string> Donnees, IReadOnlyList<string> Suite, int Id) Decoder(string xml)
    {
        var racine = XElement.Parse(xml);
        var espace = racine.Name.Namespace;
        var donnees = racine.Descendants(espace + "Data").ToList();
        return (DateTime.Parse(racine.Descendants(espace + "TimeCreated").First().Attribute("SystemTime")!.Value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal).ToLocalTime(),
            donnees.Where(d => d.Attribute("Name") is not null).GroupBy(d => d.Attribute("Name")!.Value).ToDictionary(g => g.Key, g => g.First().Value.Trim()),
            donnees.Select(d => d.Value.Trim()).ToList(), int.Parse(racine.Descendants(espace + "EventID").First().Value, CultureInfo.InvariantCulture));
    }
}
