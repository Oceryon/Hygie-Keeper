using System.Globalization;

namespace Hygie.Coeur.Nettoyage;

public sealed record EntreeHistorique(DateTime Date, string Origine, long Octets, int Elements);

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
            File.AppendAllText(Fichier,
                $"{DateTime.Now.ToString("s", CultureInfo.InvariantCulture)}\t{origine.Replace('\t', ' ')}\t{octets}\t{elements}\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // L'historique est un confort : il ne doit jamais faire échouer un nettoyage.
        }
    }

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
