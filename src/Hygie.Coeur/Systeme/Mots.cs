namespace Hygie.Coeur.Systeme;

/// <summary>Accorde un nom avec son nombre, plutôt que d'écrire « fichier(s) ».</summary>
public static class Mots
{
    /// <summary>« 1 fichier », « 1 200 fichiers ». Zéro se met au singulier, comme l'usage français le veut.</summary>
    /// <param name="pluriel">À donner quand ajouter un « s » à chaque mot ne suffit pas.</param>
    public static string Nombre(long nombre, string singulier, string? pluriel = null) =>
        $"{nombre:N0} {Accorder(nombre, singulier, pluriel)}";

    /// <summary>Le mot seul, accordé.</summary>
    public static string Accorder(long nombre, string singulier, string? pluriel = null) =>
        Math.Abs(nombre) < 2 ? singulier : pluriel ?? string.Join(' ', singulier.Split(' ').Select(m => m[^1] is 's' or 'x' or 'z' ? m : m + "s"));
}
