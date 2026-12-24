using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Xml.Linq;

namespace Hygie.Coeur.Demarrage;

public sealed record DureeDemarrage(DateTime Date, TimeSpan Total, TimeSpan JusquAuBureau);

/// <summary>Un programme que Windows a jugé plus lent que d'habitude au démarrage, sur les démarrages enregistrés.</summary>
public sealed record Ralentissement(string Fichier, string Nom, string Chemin, int Fois, TimeSpan RetardMoyen);

public sealed record BilanDemarrage(IReadOnlyList<DureeDemarrage> Durees, IReadOnlyList<Ralentissement> Ralentissements)
{
    public TimeSpan? Moyenne => Durees.Count == 0 ? null : TimeSpan.FromMilliseconds(Durees.Average(d => d.Total.TotalMilliseconds));
}

/// <summary>
/// Durées de démarrage et programmes qui les ont allongées, dans le journal que Windows tient lui-même
/// (Diagnostics-Performance : événement 100 pour un démarrage, 101 pour un programme lent). Lisible
/// seulement en administrateur. Un programme absent de la liste n'est pas « sans effet » : Windows ne
/// note que ceux qui dépassent leur durée habituelle.
/// </summary>
public static class ImpactDemarrage
{
    private const string Journal = "Microsoft-Windows-Diagnostics-Performance/Operational";

    /// <summary>Lève UnauthorizedAccessException sans droits administrateur.</summary>
    public static BilanDemarrage Lire(int demarrages = Allumages.Lus)
    {
        var requete = new EventLogQuery(Journal, PathType.LogName, "*[System[(EventID=100 or EventID=101)]]") { ReverseDirection = true };
        using var lecteur = new EventLogReader(requete);
        var evenements = new List<string>();
        int vus = 0;
        while (vus < demarrages && lecteur.ReadEvent() is { } e)
            using (e)
            {
                evenements.Add(e.ToXml());
                if (e.Id == 100)
                    vus++;
            }
        return Analyser(evenements);
    }

    internal static BilanDemarrage Analyser(IEnumerable<string> evenements)
    {
        var durees = new List<DureeDemarrage>();
        var lents = new List<(string Fichier, string Nom, string Chemin, double Retard)>();
        foreach (var xml in evenements)
        {
            var racine = XElement.Parse(xml);
            var espace = racine.Name.Namespace;
            var donnees = racine.Descendants(espace + "Data")
                .Where(d => d.Attribute("Name") is not null)
                .GroupBy(d => d.Attribute("Name")!.Value)
                .ToDictionary(g => g.Key, g => g.First().Value.Trim());
            string Texte(string nom) => donnees.GetValueOrDefault(nom, "");
            double Millisecondes(string nom) => double.TryParse(Texte(nom), CultureInfo.InvariantCulture, out var v) ? v : 0;

            switch (racine.Descendants(espace + "EventID").First().Value)
            {
                case "100":
                    var date = DateTime.Parse(racine.Descendants(espace + "TimeCreated").First().Attribute("SystemTime")!.Value,
                        CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal).ToLocalTime();
                    durees.Add(new DureeDemarrage(date, TimeSpan.FromMilliseconds(Millisecondes("BootTime")),
                        TimeSpan.FromMilliseconds(Millisecondes("MainPathBootTime"))));
                    break;
                case "101":
                    lents.Add((Texte("Name"), Texte("FriendlyName"), Texte("Path"), Millisecondes("DegradationTime")));
                    break;
            }
        }
        return new BilanDemarrage(durees,
            lents.Where(l => l.Fichier.Length > 0)
                .GroupBy(l => l.Fichier, StringComparer.OrdinalIgnoreCase)
                .Select(g => new Ralentissement(g.Key, g.First().Nom.Length > 0 ? g.First().Nom : g.Key, g.First().Chemin,
                    g.Count(), TimeSpan.FromMilliseconds(g.Average(l => l.Retard))))
                .OrderByDescending(r => r.RetardMoyen * r.Fois)
                .ToList());
    }
}
