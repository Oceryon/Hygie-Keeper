using System.Globalization;

namespace Hygie.Coeur.Nettoyage;

public sealed record EntreeHistorique(DateTime Date, string Origine, long Octets, int Elements);

/// <summary>Place libérée pendant une semaine ou un mois, qui commence à cette date.</summary>
public sealed record PeriodeHistorique(DateTime Debut, long Octets, int Passages);

/// <summary>
/// Place libérée à chaque nettoyage, manuel ou planifié : une ligne par passage dans
/// %LocalAppData%\Hygie\historique.tsv (date ISO, origine, octets, éléments).
/// </summary>
public static class Historique
{
    public static string Fichier { get; set; } = Path.Combine(Systeme.Produit.Donnees, "historique.tsv");

    public static void Ajouter(string origine, long octets, int elements)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Fichier)!);
            Hygie.Coeur.Systeme.DossierDonnees.Ajouter(Fichier,
                $"{DateTime.Now.ToString("s", CultureInfo.InvariantCulture)}\t{origine.Replace('\t', ' ')}\t{octets}\t{elements}\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // L'historique est un confort : il ne doit jamais faire échouer un nettoyage.
        }
    }

    /// <summary>Les dernières semaines, du lundi au dimanche, vides comprises : un trou dit qu'aucun passage n'a eu lieu.</summary>
    public static IReadOnlyList<PeriodeHistorique> ParSemaine(IReadOnlyList<EntreeHistorique> entrees, int nombre, DateTime maintenant)
    {
        var lundi = maintenant.Date.AddDays(-(((int)maintenant.DayOfWeek + 6) % 7));
        return Regrouper(entrees, Enumerable.Range(0, nombre).Select(i => lundi.AddDays(7 * (i - nombre + 1))).ToList(), lundi.AddDays(7));
    }

    /// <summary>Les derniers mois, vides compris.</summary>
    public static IReadOnlyList<PeriodeHistorique> ParMois(IReadOnlyList<EntreeHistorique> entrees, int nombre, DateTime maintenant)
    {
        var premier = new DateTime(maintenant.Year, maintenant.Month, 1);
        return Regrouper(entrees, Enumerable.Range(0, nombre).Select(i => premier.AddMonths(i - nombre + 1)).ToList(), premier.AddMonths(1));
    }

    private static IReadOnlyList<PeriodeHistorique> Regrouper(IReadOnlyList<EntreeHistorique> entrees, IReadOnlyList<DateTime> debuts, DateTime fin) =>
        debuts.Select((debut, i) =>
        {
            var suivante = i + 1 < debuts.Count ? debuts[i + 1] : fin;
            var dedans = entrees.Where(e => e.Date >= debut && e.Date < suivante).ToList();
            return new PeriodeHistorique(debut, dedans.Sum(e => e.Octets), dedans.Count);
        }).ToList();

    public static IReadOnlyList<EntreeHistorique> Lire()
    {
        if (!File.Exists(Fichier))
            return [];
        var entrees = new List<EntreeHistorique>();
        string[] lignes;
        try { lignes = File.ReadAllLines(Fichier); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
        foreach (var ligne in lignes)
        {
            var champs = ligne.Split('\t');
            if (champs.Length == 4
                && DateTime.TryParse(champs[0], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                && long.TryParse(champs[2], out var octets)
                && int.TryParse(champs[3], out var elements))
                entrees.Add(new EntreeHistorique(date, champs[1], octets, elements));
        }
        return entrees;
    }
}
