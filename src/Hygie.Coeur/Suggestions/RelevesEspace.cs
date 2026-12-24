using System.Collections.Concurrent;
using System.IO.Enumeration;
using System.Text.Json;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Suggestions;

/// <param name="Tailles">Négative pour un dossier que Windows a refusé de montrer : son poids est inconnu, pas nul.</param>
/// <param name="Administrateur">Avec ces droits, Windows montre davantage : deux relevés ne se comparent qu'à droits égaux.</param>
/// <param name="Libres">Place libre de chaque disque du PC, par lettre ; nulle avant la version 1.38.</param>
public sealed record Releve(DateTime Date, Dictionary<string, long> Tailles, bool? Administrateur = null, Dictionary<string, long>? Libres = null)
{
    // Avant la version 1.20, rien ne le disait ; ce dossier-là, lui, ne se lit qu'en administrateur.
    internal bool Eleve => Administrateur ?? Tailles.Keys.Any(d => d.EndsWith(@"\WindowsApps", StringComparison.OrdinalIgnoreCase) && !d.Contains(@"\AppData\", StringComparison.OrdinalIgnoreCase));
}

public sealed record Croissance(string Dossier, long Avant, long Maintenant)
{
    public long Gain => Maintenant - Avant;
}

/// <summary>
/// Poids des dossiers du disque système, relevé une fois par jour : un dossier qui gonfle ne se voit
/// qu'en comparant deux dates. Les relevés restent sur le PC, dans releves.json.
/// </summary>
public static class RelevesEspace
{
    public static string Fichier { get; set; } = Path.Combine(Produit.Donnees, "releves.json");

    private static readonly Lock Verrou = new();

    /// <summary>Un relevé par jour, gardés tous pendant deux semaines, puis un par semaine.</summary>
    internal static readonly TimeSpan Quotidien = TimeSpan.FromHours(20), EnDetail = TimeSpan.FromDays(14);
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
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        var dossiers = racines.Where(Directory.Exists).SelectMany(racine => Directory.EnumerateDirectories(racine, "*", options))
            .Where(d => !racines.Any(r => Chemins.EstDans(r, d))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var pesees = new ConcurrentDictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        // Un dossier à la fois par fil, pris dès qu'un fil est libre : leurs poids n'ont rien de comparable.
        Parallel.ForEach(Partitioner.Create(dossiers, EnumerablePartitionerOptions.NoBuffering), new() { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 2, 8), CancellationToken = jeton }, dossier =>
        {
            long total = Peser(dossier, jeton);
            if (total > 0)
                pesees[dossier] = total;
            else if (!Lisible(dossier))
                pesees[dossier] = Refuse;
        });
        return new(pesees, StringComparer.OrdinalIgnoreCase);
    }

    private const long Refuse = -1;

    private static bool Lisible(string dossier)
    {
        try { return Directory.EnumerateFileSystemEntries(dossier).Any() || true; }
        catch (UnauthorizedAccessException) { return false; }
        catch (IOException) { return true; }
    }

    private static readonly EnumerationOptions UnNiveau = new() { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };

    /// <summary>
    /// La taille vient avec le nom, dans la même réponse de Windows : aucun fichier n'est ouvert ni interrogé. Un dossier à
    /// la fois : le parcours récursif de .NET garde ouvert chaque sous-dossier qui attend son tour, vingt mille pour un profil.
    /// </summary>
    private static long Peser(string dossier, CancellationToken jeton)
    {
        long total = 0;
        var aVoir = new Stack<string>([dossier]);
        while (aVoir.TryPop(out var courant))
            try
            {
                foreach (var (taille, sousDossier) in new FileSystemEnumerable<(long, string?)>(courant,
                    (ref FileSystemEntry e) => e.IsDirectory ? (0, e.ToFullPath()) : (e.Length, null), UnNiveau))
                {
                    total += taille;
                    if (sousDossier is not null)
                        aVoir.Push(sousDossier);
                    jeton.ThrowIfCancellationRequested();
                }
            }
            // Un dossier qui s'efface pendant qu'on le lit : ce qui a été compté l'a été.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return total;
    }

    public static IReadOnlyList<Releve> Lire()
    {
        try { return File.Exists(Fichier) ? JsonSerializer.Deserialize<List<Releve>>(File.ReadAllText(Fichier)) ?? [] : []; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>Vrai si un relevé du jour existe déjà à ces droits : le suivant ne serait pas gardé, et le peser prend des minutes.</summary>
    public static bool DejaPris(DateTime maintenant) => DejaPris(Lire(), maintenant, Privileges.EstAdministrateur());

    internal static bool DejaPris(IReadOnlyList<Releve> releves, DateTime maintenant, bool eleve) =>
        releves.Any(r => r.Eleve == eleve && r.Date <= maintenant && maintenant - r.Date < Quotidien);

    /// <summary>Pèse les dossiers et garde le relevé ; rend ceux d'avant, à droits égaux, et les tailles du moment.</summary>
    public static (IReadOnlyList<Releve> Avant, Dictionary<string, long> Tailles) Relever(DateTime maintenant, CancellationToken jeton)
    {
        var tailles = Mesurer(Racines(), jeton);
        var protege = Supervision.SondeDossiers.Protege();
        foreach (var d in tailles.Keys.Where(protege).ToList())
            tailles.Remove(d);
        lock (Verrou)
        {
            var tous = Lire();
            var nouveau = new Releve(maintenant, tailles, Privileges.EstAdministrateur(), DisquesPleins.Lister().ToDictionary(d => d.Nom, d => d.Libre));
            var (avant, autres) = (tous.Where(r => r.Eleve == nouveau.Eleve).ToList(), tous.Where(r => r.Eleve != nouveau.Eleve && maintenant - r.Date <= Conservation));
            Enregistrer([.. Ajouter(avant, nouveau).Concat(autres).OrderBy(r => r.Date)]);
            return (avant, tailles);
        }
    }

    /// <summary>Garde le relevé s'il s'éloigne assez du dernier, et oublie ceux de plus de deux mois.</summary>
    internal static List<Releve> Ajouter(IReadOnlyList<Releve> releves, Releve nouveau)
    {
        var gardes = new List<Releve>();
        foreach (var r in releves.Where(r => nouveau.Date - r.Date <= Conservation && r.Date <= nouveau.Date).OrderBy(r => r.Date).Append(nouveau))
            if (gardes.Count == 0 || r.Date - gardes[^1].Date >= (nouveau.Date - r.Date > EnDetail ? EcartMinimal : Quotidien))
                gardes.Add(r);
        return gardes;
    }

    /// <summary>Oublie ces dossiers et ce qu'ils contiennent : ils viennent d'être broyés ou protégés.</summary>
    public static void Retirer(IReadOnlyList<string> chemins)
    {
        lock (Verrou)
        {
            var releves = Lire();
            int retires = 0;
            foreach (var r in releves)
                foreach (var d in r.Tailles.Keys.Where(d => chemins.Any(c => Chemins.Egaux(d, c) || Chemins.EstDans(d, c))).ToList())
                    retires += r.Tailles.Remove(d) ? 1 : 0;
            if (retires > 0)
                Enregistrer(releves);
        }
    }

    public static void Enregistrer(IReadOnlyList<Releve> releves)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Fichier)!);
        Hygie.Coeur.Systeme.DossierDonnees.Ecrire(Fichier + ".tmp", JsonSerializer.Serialize(releves));
        File.Move(Fichier + ".tmp", Fichier, overwrite: true);
    }

    /// <summary>Le relevé de comparaison : le plus ancien qui date d'au moins six jours et d'au plus deux mois.</summary>
    internal static Releve? Reference(IReadOnlyList<Releve> releves, DateTime maintenant) =>
        releves.Where(r => maintenant - r.Date >= EcartMinimal && maintenant - r.Date <= Conservation).MinBy(r => r.Date);

    /// <summary>Dossiers qui ont pris au moins 1 Go et un cinquième de leur poids, les plus gros gains d'abord.</summary>
    internal static IReadOnlyList<Croissance> Comparer(Releve reference, IReadOnlyDictionary<string, long> maintenant) =>
        Ecarts(reference, maintenant, GainMinimal).Where(c => c.Gain > 0 && c.Gain >= c.Avant / 5).ToList();

    /// <summary>Tout ce qui a pris ou rendu au moins cette quantité, dossiers disparus compris, les plus gros écarts d'abord.</summary>
    public static IReadOnlyList<Croissance> Ecarts(Releve reference, IReadOnlyDictionary<string, long> maintenant, long minimal)
    {
        // Relus du JSON, les dictionnaires ont perdu leur comparaison sans casse.
        var avant = new Dictionary<string, long>(reference.Tailles, StringComparer.OrdinalIgnoreCase);
        var apres = new Dictionary<string, long>(maintenant, StringComparer.OrdinalIgnoreCase);
        return apres.Keys.Union(avant.Keys, StringComparer.OrdinalIgnoreCase)
            .Where(d => avant.GetValueOrDefault(d) >= 0 && apres.GetValueOrDefault(d) >= 0)
            .Select(d => new Croissance(d, avant.GetValueOrDefault(d), apres.GetValueOrDefault(d)))
            .Where(c => Math.Abs(c.Gain) >= minimal)
            .OrderByDescending(c => Math.Abs(c.Gain)).ToList();
    }
}
