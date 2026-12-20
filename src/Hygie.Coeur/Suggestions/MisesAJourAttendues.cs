using Hygie.Coeur.Programmes;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Suggestions;

/// <summary>
/// Les mises à jour qui attendent, dites comme des suggestions. Elles ne viennent pas de l'examen quotidien : une fois la
/// mise à jour faite, la suggestion doit partir aussitôt.
/// </summary>
public static class MisesAJourAttendues
{
    internal const string Logiciels = "logiciels-a-jour";

    /// <param name="hygie">La nouvelle version d'Hygie ; nulle, il n'y en a pas.</param>
    public static IReadOnlyList<Suggestion> Donner(string? hygie, string actuelle, IReadOnlyList<MiseAJour> logiciels)
    {
        var suggestions = new List<Suggestion>();
        // L'identifiant porte la version : « Ne plus proposer » ne tait que celle-là.
        if (hygie is not null)
            suggestions.Add(new($"hygie-{hygie}", $"{Produit.Nom} {hygie} est disponible",
                $"Tu as la {actuelle}. La page dit ce qui change et l'installe ; tes réglages et ton historique sont gardés.",
                5, new Suite("Voir la nouvelle version", TypeSuite.Page, VerificationGenerale.PageHygie), []));
        if (logiciels.Count > 0)
            suggestions.Add(new(Logiciels, Mots.Nombre(logiciels.Count, "logiciel à mettre à jour", "logiciels à mettre à jour"),
                "Une version plus récente corrige souvent des défauts, parfois des failles. Tu choisis lesquels sur la page.",
                4, new Suite("Choisir", TypeSuite.Page, "Mises à jour"),
                logiciels.Select(l => new ElementSuggestion(TypeElement.Information, l.Nom, $"{l.Version} → {l.Disponible}{(l.SInstalleALaReouverture ? " · quitte-le puis rouvre-le" : "")}", 0, "")).ToList()));
        return suggestions;
    }
}
