using Hygie.Coeur.Supervision;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Entretien;

/// <summary>
/// Ce qui a changé sur le PC juste avant une série de plantages, d'après le journal de supervision. Une coïncidence n'est
/// pas une preuve : la phrase le dit, et ne propose rien d'office.
/// </summary>
public static class AvantPlantages
{
    private static readonly TimeSpan Fenetre = TimeSpan.FromDays(3), Recul = TimeSpan.FromDays(7);
    private static readonly HashSet<string> Changements = ["programmes", "versions", "misesajour", "services"];

    /// <param name="depuis">Début de la période lue : un plantage déjà là dans la première semaine a pu commencer bien avant.</param>
    /// <param name="journal">Le journal de supervision, du plus récent au plus ancien.</param>
    /// <returns>Vide s'il n'y a rien à rapprocher.</returns>
    public static string Dire(GroupePlantages groupe, DateTime depuis, IReadOnlyList<Evenement> journal)
    {
        var debut = groupe.Premier;
        if (groupe.Nombre < 2 || debut - depuis < Recul || journal.Count == 0 || journal[^1].Date > debut - Fenetre)
            return "";
        var nom = Path.GetFileNameWithoutExtension(groupe.Programme);
        var changes = journal.Where(e => Changements.Contains(e.Veilleur) && e.Date <= debut && debut - e.Date <= Fenetre && !e.Titre.Contains(Produit.Nom, StringComparison.OrdinalIgnoreCase))
            .DistinctBy(e => e.Titre)
            // Celui qui nomme le programme d'abord, puis les pilotes et Windows quand c'est eux que le plantage accuse.
            .OrderByDescending(e => !groupe.EstWindows && nom.Length >= 4 && RechercheTexte.Contient(e.Titre, nom))
            .ThenByDescending(e => e.Veilleur == "versions" && (groupe.EstWindows || groupe.Piste == PistePlantage.Pilotes))
            .ThenByDescending(e => e.Date).ToList();
        if (changes.Count == 0)
            return "";
        var cites = string.Join(" ; ", changes.Take(3).Select(e => $"{e.Titre} (le {e.Date:dd/MM})"));
        return $"Commence le {debut:dd/MM}. Dans les trois jours d'avant : {cites}{(changes.Count > 3 ? $", et {Mots.Nombre(changes.Count - 3, "autre changement")}" : "")}. "
            + "Peut-être une coïncidence, mais c'est la première piste.";
    }
}
