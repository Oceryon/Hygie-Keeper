using System.Text;

namespace Hygie.Coeur.Systeme;

/// <summary>Écrit un tableau que LibreOffice et Excel ouvrent tel quel en français : points-virgules, UTF-8 annoncé.</summary>
public static class ExportCsv
{
    public static void Ecrire(string fichier, IReadOnlyList<string> entetes, IEnumerable<IReadOnlyList<string>> lignes) =>
        DossierDonnees.Ecrire(fichier, Texte(entetes, lignes), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

    internal static string Texte(IReadOnlyList<string> entetes, IEnumerable<IReadOnlyList<string>> lignes)
    {
        var texte = new StringBuilder();
        foreach (var ligne in lignes.Prepend(entetes))
            texte.Append(string.Join(';', ligne.Select(Champ))).Append("\r\n");
        return texte.ToString();
    }

    /// <summary>
    /// Un champ qui commence par = + - ou @ serait exécuté comme une formule par le tableur : une apostrophe
    /// l'en empêche. Le nom d'un programme vient de son installateur, pas de l'utilisateur.
    /// </summary>
    private static string Champ(string valeur)
    {
        if (valeur.Length > 0 && "=+-@\t".Contains(valeur[0]))
            valeur = "'" + valeur;
        return valeur.AsSpan().IndexOfAny(";\"\r\n") >= 0 ? $"\"{valeur.Replace("\"", "\"\"")}\"" : valeur;
    }
}
