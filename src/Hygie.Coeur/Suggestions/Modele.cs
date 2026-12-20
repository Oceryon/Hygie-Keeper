using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Suggestions;

public enum TypeElement { Fichier, Dossier, Programme, Information, Pilote }

/// <param name="Cible">Chemin du fichier ou du dossier, nom du programme, nom du paquet de pilote (oem12.inf).</param>
/// <param name="Id">Vide, ou ce qui permet d'écarter cet élément sans écarter toute la suggestion.</param>
public sealed record ElementSuggestion(TypeElement Type, string Nom, string Detail, long Taille, string Cible, string Id = "");

public enum TypeSuite { Page, Dossier, Parametres, SauvegardeWindows }

/// <summary>Ce que fait le bouton : une page d'Hygie, un dossier dans l'Explorateur ou un écran de Windows.</summary>
public sealed record Suite(string Libelle, TypeSuite Type, string Cible = "");

/// <summary>
/// Une chose à trancher, tirée d'un constat fait sur ce PC. Ce n'est pas une panne : les pannes sont
/// l'affaire de « Tout vérifier ».
/// </summary>
public sealed record Suggestion(string Id, string Titre, string Raison, int Importance, Suite? Suite, IReadOnlyList<ElementSuggestion> Elements)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public long Taille => Elements.Sum(e => e.Taille);

    /// <summary>Vrai quand les éléments peuvent partir à la Corbeille depuis la page.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Jetable => Id is Examen.Installateurs or Examen.VieuxTelechargements or Examen.RaccourcisCasses;

    /// <summary>La place que ça peut rendre. Un dossier qui a grossi n'est pas forcément à jeter : il ne compte pas.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public long Gain => Jetable || Id is Examen.ProgrammesOublies or Examen.AnciensPilotes ? Taille : 0;

    /// <summary>En dessous de 100 Mo, la place à gagner ne mérite pas d'être annoncée.</summary>
    public static string GainTexte(IEnumerable<Suggestion> suggestions) =>
        suggestions.Sum(s => s.Gain) is var gain && gain < 100L << 20 ? "" : $"jusqu'à {FormatTaille.Texte(gain)} à gagner";

    /// <summary>Le plus pressé, puis ce qui pèse le plus.</summary>
    public static IEnumerable<Suggestion> Ordonner(IEnumerable<Suggestion> suggestions) =>
        suggestions.OrderByDescending(s => s.Importance).ThenByDescending(s => s.Taille);

    /// <summary>Une place à gagner compte selon son poids : 5 Go valent un vrai rappel, 200 Mo non.</summary>
    internal static int ImportanceDe(long taille) => taille switch
    {
        >= 5L << 30 => 3,
        >= 500L << 20 => 2,
        _ => 1,
    };
}

/// <summary>Ce que l'utilisateur a répondu. La date est celle jusqu'à laquelle se taire ; nulle, c'est pour toujours.</summary>
public static class Reponses
{
    public static void PlusTard(string id, DateTime maintenant) => Preferences.Modifier(p => p.SuggestionsEcartees[id] = maintenant.AddMonths(1));

    public static void Jamais(string id) => Preferences.Modifier(p => p.SuggestionsEcartees[id] = null);

    public static void ToutReproposer() => Preferences.Modifier(p => p.SuggestionsEcartees.Clear());

    public static bool EstEcartee(IReadOnlyDictionary<string, DateTime?> ecartees, string id, DateTime maintenant) =>
        id.Length > 0 && ecartees.TryGetValue(id, out var jusque) && (jusque is null || jusque > maintenant);

    /// <summary>Retire les suggestions et les éléments écartés ; une liste vidée emporte sa suggestion.</summary>
    public static IReadOnlyList<Suggestion> Filtrer(IEnumerable<Suggestion> suggestions, IReadOnlyDictionary<string, DateTime?> ecartees, DateTime maintenant)
    {
        var restantes = new List<Suggestion>();
        foreach (var s in suggestions)
        {
            if (EstEcartee(ecartees, s.Id, maintenant))
                continue;
            var elements = s.Elements.Where(e => !EstEcartee(ecartees, e.Id, maintenant)).ToList();
            if (elements.Count > 0 || s.Elements.Count == 0)
                restantes.Add(s with { Elements = elements });
        }
        return Suggestion.Ordonner(restantes).ToList();
    }
}
