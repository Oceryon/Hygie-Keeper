using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Sauvegarde;

/// <param name="Texte">Ce qui a changé et où, en une ou deux phrases.</param>
/// <param name="Otage">Des fichiers ont tous reçu une fin de nom de plus : la trace d'un logiciel qui les chiffre pour réclamer une rançon.</param>
/// <param name="Retenues">Ce que la copie ne fera pas sans accord.</param>
public sealed record Doute(string Texte, bool Otage, IReadOnlySet<OperationCopie> Retenues);

/// <summary>
/// La sauvegarde suit le PC, en bien comme en mal : un dossier vidé par erreur, ou chiffré, sort de la copie au passage
/// suivant, et des anciennes versions au bout du délai. Un grand changement attend donc qu'on dise s'il est voulu. Ce qui
/// est neuf se copie quand même, et rien n'est retiré des anciennes versions tant que la réponse manque.
/// </summary>
internal static class GrandChangement
{
    /// <summary>En dessous, c'est la vie ordinaire d'un dossier.</summary>
    internal const int Nombre = 200;

    /// <summary>Part des fichiers connus d'un dossier copié.</summary>
    internal const double Part = 0.25;

    /// <summary>Une fin de nom ajoutée ne se fait pas à la main sur tant de fichiers.</summary>
    internal const int RenommesEnMasse = 20;

    private const int EndroitsCites = 3;

    /// <param name="connus">Combien de fichiers la sauvegarde connaît, par dossier copié.</param>
    /// <param name="presents">Nom et taille de chaque fichier du PC : un fichier rangé ailleurs n'est pas perdu.</param>
    public static Doute? Juger(IReadOnlyList<OperationCopie> operations, IReadOnlyDictionary<string, int> connus, IReadOnlySet<(string Nom, long Taille)> presents)
    {
        var otages = Otages(operations);
        var perdus = operations.Where(o => o.Nature == NatureCopie.Disparu && !presents.Contains(Cle(o.Relatif, o.Taille))).ToList();
        var changes = operations.Where(o => o.Nature == NatureCopie.Modifie).ToList();
        var suspects = perdus.Concat(changes).GroupBy(o => Racine(o.Relatif), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() >= Nombre && g.Count() >= Part * connus.GetValueOrDefault(g.Key)).SelectMany(g => g).ToList();
        bool otage = otages.Count >= RenommesEnMasse;
        if (!otage && suspects.Count == 0)
            return null;
        var retenues = operations.Where(o => o.Nature != NatureCopie.Nouveau || otage && otages.Contains(o)).ToHashSet();
        return new(otage ? $"{Mots.Nombre(otages.Count, "fichier a reçu une seconde fin de nom", "fichiers ont reçu une seconde fin de nom")}, par exemple {Path.GetFileName(otages.First().Relatif)} : c'est la trace d'un logiciel qui prend les fichiers en otage."
            : $"{Dire(perdus.Intersect(suspects).Count(), changes.Intersect(suspects).Count())} depuis la dernière copie, surtout dans {Endroits(suspects)}.", otage, retenues);
    }

    internal static (string Nom, long Taille) Cle(string chemin, long taille) => (Path.GetFileName(chemin).ToUpperInvariant(), taille);

    private static string Racine(string relatif) => relatif.Split('\\')[0];

    /// <summary>« facture.pdf » disparu, « facture.pdf.locked » apparu à côté.</summary>
    private static HashSet<OperationCopie> Otages(IReadOnlyList<OperationCopie> operations)
    {
        var disparus = operations.Where(o => o.Nature == NatureCopie.Disparu).Select(o => o.Relatif).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return disparus.Count < RenommesEnMasse ? [] : operations.Where(o => o.Nature == NatureCopie.Nouveau && Debuts(o.Relatif).Any(disparus.Contains)).ToHashSet();
    }

    /// <summary>« a.pdf.id-7.locked » vient de « a.pdf.id-7 », ou de « a.pdf ». Un nom sans fin de nom ne compte pas : « notes » et « notes.txt » se croisent tous les jours.</summary>
    private static IEnumerable<string> Debuts(string relatif)
    {
        for (var debut = Path.ChangeExtension(relatif, null); Path.HasExtension(debut); debut = Path.ChangeExtension(debut, null))
            yield return debut!;
    }

    private static string Dire(int perdus, int changes) => perdus == 0 ? Mots.Nombre(changes, "fichier a changé", "fichiers ont changé")
        : Mots.Nombre(perdus, "fichier a disparu", "fichiers ont disparu") + (changes == 0 ? "" : $" et {Mots.Nombre(changes, "a changé", "ont changé")}");

    private static string Endroits(IReadOnlyList<OperationCopie> operations) => string.Join(", ", operations
        .GroupBy(o => Path.GetDirectoryName(o.Relatif) is { } d ? string.Join('\\', d.Split('\\').Take(2)) : o.Relatif, StringComparer.OrdinalIgnoreCase)
        .OrderByDescending(g => g.Count()).Take(EndroitsCites).Select(g => $"{g.Key} ({g.Count():N0})"));
}
