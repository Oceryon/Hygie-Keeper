using System.Globalization;
using System.Text;

namespace Hygie.Coeur.Systeme;

/// <summary>Recherche tolérante des champs de filtre : ni les accents, ni la casse, ni l'ordre des mots ne comptent.</summary>
public static class RechercheTexte
{
    /// <summary>Vrai si chaque mot cherché se trouve dans le texte ; une recherche vide trouve tout.</summary>
    public static bool Contient(string texte, string cherche)
    {
        var mots = Aplatir(cherche).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (mots.Length == 0)
            return true;
        var plat = Aplatir(texte);
        return mots.All(plat.Contains);
    }

    /// <summary>Le même, sur ce qui s'affiche : une page anglaise se cherche en anglais, et le français marche encore.</summary>
    public static bool ContientLu(string cherche, params string?[] textes) =>
        Contient(string.Join(' ', textes) + (Langue.Active ? " " + string.Join(' ', textes.Select(t => Langue.T(t ?? ""))) : ""), cherche);

    /// <summary>
    /// Rang d'une réponse, 0 étant la meilleure ; nul si elle ne convient pas. Un titre qui commence par la
    /// recherche passe avant un titre dont un mot commence ainsi, puis avant ce qui se trouve au milieu ou à côté.
    /// </summary>
    public static int? Rang(string titre, string alentour, string cherche)
    {
        var voulu = Aplatir(cherche).Trim();
        if (voulu.Length == 0 || !Contient($"{titre} {alentour}", cherche))
            return null;
        var plat = Aplatir(titre);
        return plat.StartsWith(voulu, StringComparison.Ordinal) ? 0
            : plat.Split(' ', '\'', '-', '(').Any(m => m.StartsWith(voulu, StringComparison.Ordinal)) ? 1
            : Contient(titre, cherche) ? 2 : 3;
    }

    /// <summary>En minuscules, sans accents ni ligatures : « Cœur Éteint » devient « coeur eteint ».</summary>
    public static string Aplatir(string texte)
    {
        var resultat = new StringBuilder(texte.Length);
        foreach (var c in texte.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                continue;
            _ = c switch
            {
                'œ' or 'Œ' => resultat.Append("oe"),
                'æ' or 'Æ' => resultat.Append("ae"),
                '’' => resultat.Append('\''),
                _ => resultat.Append(char.ToLowerInvariant(c)),
            };
        }
        return resultat.ToString();
    }
}
