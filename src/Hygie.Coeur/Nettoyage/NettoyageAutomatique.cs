using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Nettoyage;

/// <summary>Ce qu'un passage retirerait, sans rien toucher.</summary>
public sealed record ApercuAutomatique(long Octets, int Elements, IReadOnlyList<ICategorieNettoyage> Categories, IReadOnlyList<string> Sautees);

public sealed record BilanAutomatique(long Octets, int Elements, int Ignores, IReadOnlyList<string> Sautees);

/// <summary>
/// Nettoyage sans personne devant l'écran (tâche planifiée). Plus prudent que le mode manuel :
/// seulement les catégories cochées par défaut, jamais celles qui demandent des droits qu'on n'a pas,
/// et toute catégorie dont un logiciel concerné est ouvert est sautée en entier. Une case décochée dans la
/// page Nettoyage vaut ici aussi ; une case ajoutée n'y vaut pas, car elle a pu ne servir qu'une fois.
/// </summary>
public static class NettoyageAutomatique
{
    /// <summary>Analyse une catégorie, en gardant sa durée et son résultat dans le suivi.</summary>
    public static ResultatAnalyse Analyser(ICategorieNettoyage c, CancellationToken jeton) =>
        Suivi.Mesurer("analyse", c.Id, () => c.Analyser(jeton), a => $"{a.Nombre} éléments, {a.Taille} octets");

    /// <summary>Nettoie une catégorie, de même.</summary>
    public static ResultatNettoyage Nettoyer(ICategorieNettoyage c, ResultatAnalyse analyse, JournalNettoyage? journal, CancellationToken jeton) =>
        Suivi.Mesurer("nettoyage", c.Id, () => c.Nettoyer(analyse, journal, jeton),
            b => $"{b.Supprimes} supprimés, {b.OctetsLiberes} octets libérés, {b.Ignores} laissés{(b.Interrompu ? ", interrompu" : "")}", 30);

    private static IEnumerable<ICategorieNettoyage> Retenues(IEnumerable<ICategorieNettoyage> categories, bool estAdmin, IReadOnlyDictionary<string, bool>? cases) =>
        categories.Where(c => c.CocheeParDefaut && cases?.GetValueOrDefault(c.Id, true) != false && c.EstPresente && (estAdmin || !c.NecessiteAdmin));

    private static string Sautee(ICategorieNettoyage c, IReadOnlyList<string> ouverts) => $"{c.Nom} ({string.Join(", ", ouverts)} ouvert)";

    /// <summary>Ce qu'<see cref="Executer"/> ferait maintenant.</summary>
    public static ApercuAutomatique Apercevoir(IEnumerable<ICategorieNettoyage> categories, bool estAdmin, CancellationToken jeton, IReadOnlyDictionary<string, bool>? cases = null)
    {
        long octets = 0;
        int elements = 0;
        var retenues = new List<ICategorieNettoyage>();
        var sautees = new List<string>();
        foreach (var c in Retenues(categories, estAdmin, cases))
        {
            jeton.ThrowIfCancellationRequested();
            var ouverts = Processus.EnCours(c.ProcessusBloquants);
            if (ouverts.Count > 0)
            {
                sautees.Add(Sautee(c, ouverts));
                continue;
            }
            var analyse = Analyser(c, jeton);
            if (analyse.Nombre == 0)
                continue;
            octets += analyse.Taille;
            elements += analyse.Nombre;
            retenues.Add(c);
        }
        return new ApercuAutomatique(octets, elements, retenues, sautees);
    }

    public static BilanAutomatique Executer(IEnumerable<ICategorieNettoyage> categories, bool estAdmin,
        JournalNettoyage? journal, CancellationToken jeton, IReadOnlyDictionary<string, bool>? cases = null)
    {
        long octets = 0;
        int elements = 0, ignores = 0;
        var sautees = new List<string>();
        foreach (var c in Retenues(categories, estAdmin, cases))
        {
            jeton.ThrowIfCancellationRequested();
            var ouverts = Processus.EnCours(c.ProcessusBloquants);
            if (ouverts.Count > 0)
            {
                Suivi.Noter("nettoyage", $"{c.Id} sauté : {string.Join(", ", ouverts)} ouvert");
                sautees.Add(Sautee(c, ouverts));
                journal?.Ecrire($"# sauté : {c.Nom}, {string.Join(", ", ouverts)} ouvert");
                continue;
            }
            var analyse = Analyser(c, jeton);
            if (analyse.Nombre == 0)
                continue;
            var bilan = Nettoyer(c, analyse, journal, jeton);
            octets += bilan.OctetsLiberes;
            elements += bilan.Supprimes;
            ignores += bilan.Ignores;
        }
        return new BilanAutomatique(octets, elements, ignores, sautees);
    }
}
