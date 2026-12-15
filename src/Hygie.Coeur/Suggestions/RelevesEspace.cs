using System.Text.Json;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Suggestions;

public sealed record Releve(DateTime Date, Dictionary<string, long> Tailles);

public sealed record Croissance(string Dossier, long Avant, long Maintenant)
{
    public long Gain => Maintenant - Avant;
}

/// <summary>
/// Poids des dossiers du disque système, relevé au fil des examens : un dossier qui gonfle ne se voit
/// qu'en comparant deux dates. Les relevés restent sur le PC, dans releves.json.
/// </summary>
public static class RelevesEspace
{
    public static string Fichier { get; set; } = Path.Combine(Produit.Donnees, "releves.json");

    internal static readonly TimeSpan EcartMinimal = TimeSpan.FromDays(6);
    internal static readonly TimeSpan Conservation = TimeSpan.FromDays(60);
    internal const long GainMinimal = 1L << 30;

    /// <summary>Dossiers dont chaque enfant est pesé : là où les programmes et l'utilisateur écrivent.</summary>
    public static IReadOnlyList<string> Racines() => new[]
        {
            Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData,
            Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
        }
        .Select(Environment.GetFolderPath).Where(Path.IsPathFullyQualified).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Un dossier qui contient une autre racine n'est pas pesé : les enfants de celle-ci le sont déjà.</summary>
    public static Dictionary<string, long> Mesurer(IReadOnlyList<string> racines, CancellationToken jeton)
    {
        var tailles = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var racine in racines.Where(Directory.Exists))
            foreach (var dossier in Directory.EnumerateDirectories(racine, "*", options))
            {
                if (racines.Any(r => Chemins.EstDans(r, dossier)))
                    continue;
                long total = 0;
                foreach (var f in ExplorateurFichiers.Fichiers(new DirectoryInfo(dossier), "*", true, jeton))
                    try { total += f.Length; }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                if (total > 0)
                    tailles[dossier] = total;
            }
        return tailles;
    }

    public static IReadOnlyList<Releve> Lire()
    {
        try { return File.Exists(Fichier) ? JsonSerializer.Deserialize<List<Releve>>(File.ReadAllText(Fichier)) ?? [] : []; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>Pèse les dossiers et garde le relevé ; rend ceux d'avant et les tailles du moment.</summary>
    public static (IReadOnlyList<Releve> Avant, Dictionary<string, long> Tailles) Relever(DateTime maintenant, CancellationToken jeton)
    {
        var avant = Lire();
        var tailles = Mesurer(Racines(), jeton);
        Enregistrer(Ajouter(avant, new Releve(maintenant, tailles)));
        return (avant, tailles);
    }

    /// <summary>Garde le relevé s'il s'éloigne assez du dernier, et oublie ceux de plus de deux mois.</summary>
    internal static List<Releve> Ajouter(IReadOnlyList<Releve> releves, Releve nouveau)
    {
        var gardes = releves.Where(r => nouveau.Date - r.Date <= Conservation && r.Date <= nouveau.Date).OrderBy(r => r.Date).ToList();
        if (gardes.Count == 0 || nouveau.Date - gardes[^1].Date >= EcartMinimal)
            gardes.Add(nouveau);
        return gardes;
    }

    public static void Enregistrer(IReadOnlyList<Releve> releves)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Fichier)!);
        File.WriteAllText(Fichier + ".tmp", JsonSerializer.Serialize(releves));
        File.Move(Fichier + ".tmp", Fichier, overwrite: true);
    }

    /// <summary>Le relevé de comparaison : le plus ancien qui date d'au moins six jours et d'au plus deux mois.</summary>
    internal static Releve? Reference(IReadOnlyList<Releve> releves, DateTime maintenant) =>
        releves.Where(r => maintenant - r.Date >= EcartMinimal && maintenant - r.Date <= Conservation).MinBy(r => r.Date);

    /// <summary>Dossiers qui ont pris au moins 1 Go et un cinquième de leur poids, les plus gros gains d'abord.</summary>
    internal static IReadOnlyList<Croissance> Comparer(Releve reference, IReadOnlyDictionary<string, long> maintenant)
    {
        // Relu du JSON, le dictionnaire a perdu sa comparaison sans casse.
        var avant = new Dictionary<string, long>(reference.Tailles, StringComparer.OrdinalIgnoreCase);
        return maintenant.Select(m => new Croissance(m.Key, avant.GetValueOrDefault(m.Key), m.Value))
            .Where(c => c.Gain >= GainMinimal && c.Gain >= c.Avant / 5)
            .OrderByDescending(c => c.Gain)
            .ToList();
    }
}
