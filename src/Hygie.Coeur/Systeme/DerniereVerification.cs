using System.Text.Json;
using Hygie.Coeur.Optimisation;

namespace Hygie.Coeur.Systeme;

/// <summary>Le dernier « Tout vérifier », gardé pour que l'Accueil ne soit pas muet à chaque ouverture.</summary>
public sealed record DerniereVerification(DateTime Date, IReadOnlyList<PointVerifie> Points)
{
    /// <summary>Passé ce délai, un « rien à faire » ne veut plus rien dire : l'Accueil propose de recommencer.</summary>
    public static readonly TimeSpan Validite = TimeSpan.FromDays(7);

    public static string Fichier { get; set; } = Path.Combine(Produit.Donnees, "verification.json");

    public bool EstAncienne(DateTime maintenant) => maintenant - Date > Validite;

    /// <summary>Au-delà, l'Accueil refait tout en silence : une fois qu'on a vérifié, on n'a plus à y penser.</summary>
    public static readonly TimeSpan Chaque = TimeSpan.FromHours(20);

    /// <summary>Datée du futur, l'horloge a reculé : elle se refait aussi.</summary>
    public bool EstARefaire(DateTime maintenant) => maintenant - Date > Chaque || Date > maintenant;

    public static DerniereVerification? Lire()
    {
        try
        {
            return File.Exists(Fichier) && JsonSerializer.Deserialize<DerniereVerification>(File.ReadAllText(Fichier)) is { Points: not null } lue
                && lue.Points.All(p => p is { Sujet: not null, Detail: not null, Page: not null }) ? lue : null;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or NotSupportedException) { return null; }
    }

    /// <summary>
    /// Ce qu'il faut regarder de nouveau après la visite de ces pages : seulement les points qui y demandaient quelque
    /// chose. Sans cela, l'Accueil réclame encore ce qui vient d'être fait.
    /// </summary>
    public IReadOnlyList<Verification> ARefaire(IEnumerable<Verification> toutes, IReadOnlyCollection<string> pagesVues) =>
        toutes.Where(v => pagesVues.Contains(v.Page.Split(" › ")[0]) && Points.Any(p => p.Page == v.Page && p.Niveau != Niveau.Bon)).ToList();

    /// <summary>La même vérification, avec ces points relus à la place des anciens.</summary>
    public DerniereVerification Avec(IEnumerable<Verification> refaites, IEnumerable<PointVerifie> points)
    {
        var pages = refaites.Select(v => v.Page).ToHashSet();
        return this with { Points = [.. Points.Where(p => !pages.Contains(p.Page)), .. points] };
    }

    /// <summary>Un confort : s'il ne peut pas s'écrire, la vérification reste affichée et rien d'autre n'est perdu.</summary>
    public void Enregistrer()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Fichier)!);
            DossierDonnees.Ecrire(Fichier, JsonSerializer.Serialize(this));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Suivi.NoterErreur("vérification", e); }
    }
}
