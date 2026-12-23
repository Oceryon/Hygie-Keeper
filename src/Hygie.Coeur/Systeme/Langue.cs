using System.Globalization;

namespace Hygie.Coeur.Systeme;

/// <summary>
/// Les textes d'Hygie dans une autre langue. Le texte français sert de clé : les pages restent lisibles là où elles
/// s'écrivent, et ce qui n'est pas encore traduit s'affiche en français plutôt que de manquer.
/// </summary>
public static class Langue
{
    private static IReadOnlyDictionary<string, string>? _textes;

    /// <summary>Du français vers la langue choisie ; nul, Hygie parle français.</summary>
    public static void Choisir(IReadOnlyDictionary<string, string>? textes) => (_textes, Essai) = (textes, false);

    /// <summary>Encadre chaque texte passé par ici : ce qui reste nu à l'écran est encore écrit en dur.</summary>
    public static bool Essai { get; set; }

    public static string T(string francais) => Essai ? $"[{francais}]"
        : _textes is not null && _textes.TryGetValue(francais, out var traduit) && traduit.Length > 0 ? traduit : francais;

    /// <summary>
    /// Une phrase à trous : <c>Phrase($"{nombre} fichiers dans {dossier}")</c> se cherche sous « {0} fichiers dans {1} », et la
    /// traduction place les valeurs dans l'ordre qui lui convient.
    /// </summary>
    public static string Phrase(FormattableString francais)
    {
        var modele = T(francais.Format);
        // Une traduction aux trous mal écrits ne doit pas faire tomber la page.
        try { return string.Format(CultureInfo.CurrentCulture, modele, francais.GetArguments()); }
        catch (FormatException) { return francais.ToString(CultureInfo.CurrentCulture); }
    }
}
