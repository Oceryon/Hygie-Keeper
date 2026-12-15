using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Nettoyage;

public sealed record BilanAutomatique(long Octets, int Elements, int Ignores, IReadOnlyList<string> Sautees);

/// <summary>
/// Nettoyage sans personne devant l'écran (tâche planifiée). Plus prudent que le mode manuel :
/// seulement les catégories cochées par défaut, jamais celles qui demandent des droits qu'on n'a pas,
/// et toute catégorie dont un logiciel concerné est ouvert est sautée en entier. Une case décochée dans la
/// page Nettoyage vaut ici aussi ; une case ajoutée n'y vaut pas, car elle a pu ne servir qu'une fois.
/// </summary>
public static class NettoyageAutomatique
{
    public static BilanAutomatique Executer(IEnumerable<ICategorieNettoyage> categories, bool estAdmin,
        JournalNettoyage? journal, CancellationToken jeton, IReadOnlyDictionary<string, bool>? cases = null)
    {
        long octets = 0;
        int elements = 0, ignores = 0;
        var sautees = new List<string>();
        foreach (var c in categories.Where(c => c.CocheeParDefaut && cases?.GetValueOrDefault(c.Id, true) != false && c.EstPresente))
        {
            jeton.ThrowIfCancellationRequested();
            if (c.NecessiteAdmin && !estAdmin)
                continue;
            var ouverts = Processus.EnCours(c.ProcessusBloquants);
            if (ouverts.Count > 0)
            {
                sautees.Add($"{c.Nom} ({string.Join(", ", ouverts)} ouvert)");
                journal?.Ecrire($"# sauté : {c.Nom}, {string.Join(", ", ouverts)} ouvert");
                continue;
            }
            var analyse = c.Analyser(jeton);
            if (analyse.Nombre == 0)
                continue;
            var bilan = c.Nettoyer(analyse, journal, jeton);
            octets += bilan.OctetsLiberes;
            elements += bilan.Supprimes;
            ignores += bilan.Ignores;
        }
        return new BilanAutomatique(octets, elements, ignores, sautees);
    }
}
