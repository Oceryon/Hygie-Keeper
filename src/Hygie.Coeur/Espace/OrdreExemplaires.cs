using System.Text.RegularExpressions;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Espace;

/// <summary>
/// Entre fichiers identiques, celui à garder vient en premier : pas dans Téléchargements, rangé dans les dossiers personnels
/// (Images, Documents, Vidéos, Musique, Bureau) plutôt qu'ailleurs, pas nommé comme une copie, le plus ancien.
/// « Cocher tout sauf le premier » garde celui-là. Le dossier personnel passe avant l'âge : qui range ses photos crée de
/// nouveaux fichiers, et la vieille copie de sauvegarde à la racine d'un disque serait sinon gardée à leur place.
/// </summary>
internal static partial class OrdreExemplaires
{
    private static readonly string Telechargements = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    private static readonly IReadOnlyList<string> Personnels = new[]
        {
            Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyVideos,
            Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.DesktopDirectory,
        }.Select(Environment.GetFolderPath).Where(Path.IsPathFullyQualified).ToList();

    public static IReadOnlyList<string> Ranger(IEnumerable<string> chemins) => Ranger(chemins, Telechargements, Personnels, Date);

    internal static IReadOnlyList<string> Ranger(IEnumerable<string> chemins, string telechargements, IReadOnlyList<string> personnels, Func<string, DateTime> date) =>
        chemins.OrderBy(c => Chemins.EstDans(c, telechargements)).ThenBy(c => !personnels.Any(p => Chemins.EstDans(c, p))).ThenBy(EstUneCopie).ThenBy(date).ThenBy(c => c, StringComparer.CurrentCultureIgnoreCase).ToList();

    internal static bool EstUneCopie(string chemin) => Copie().IsMatch(Path.GetFileNameWithoutExtension(chemin));

    // « photo (1) », « photo - Copie (2) », « copie de photo », « photo - Copy ».
    [GeneratedRegex(@"\(\d{1,2}\)$|[ _-]cop(ie|y)$|^cop(ie|y) (de|of) ", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Copie();

    /// <summary>Une copie garde la date de modification de l'original, mais prend une date de création neuve.</summary>
    private static DateTime Date(string chemin)
    {
        try { return File.GetCreationTimeUtc(chemin); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return DateTime.MaxValue; }
    }
}
