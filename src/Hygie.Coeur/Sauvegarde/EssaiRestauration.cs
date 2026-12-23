using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Sauvegarde;

/// <param name="Dossier">Où ils ont été posés, à ouvrir soi-même.</param>
/// <param name="Fautes">Ceux que le disque n'a pas rendus, ou rendus différents de leur copie.</param>
public sealed record EssaiRendu(string Dossier, IReadOnlyList<string> Fichiers, IReadOnlyList<string> Fautes);

/// <summary>
/// Une fois par an, rendre pour de vrai quelques fichiers et les ouvrir. Le contrôle mensuel dit que les octets sont bons ;
/// seul un humain voit qu'une photo s'affiche, et qu'il saurait s'y prendre le jour où il faudra.
/// </summary>
public static class EssaiRestauration
{
    public const int Nombre = 5;
    private const long Petit = 1 << 10, Gros = 64 << 20;

    /// <summary>Les genres que quelqu'un sait juger en les ouvrant ; un de chaque d'abord.</summary>
    private static readonly string[][] Genres =
    [
        [".jpg", ".jpeg", ".png", ".heic", ".webp"], [".pdf"], [".doc", ".docx", ".odt", ".rtf", ".txt", ".md"],
        [".xls", ".xlsx", ".ods", ".csv"], [".mp4", ".mov", ".mkv", ".avi"], [".mp3", ".flac", ".m4a", ".ogg", ".wav"], [".ppt", ".pptx", ".odp"],
    ];

    public static IReadOnlyList<FileInfo> Choisir(string racine, Random hasard, CancellationToken jeton)
    {
        if (!Directory.Exists(racine))
            return [];
        var parGenre = new DirectoryInfo(racine).GetDirectories().Where(d => !d.Name.Equals(CopieSauvegarde.DossierVersions, StringComparison.OrdinalIgnoreCase))
            .SelectMany(d => ExplorateurFichiers.Fichiers(d, "*", true, jeton)).Where(f => f.Length is >= Petit and <= Gros)
            .Select(f => (Fichier: f, Genre: Array.FindIndex(Genres, g => g.Contains(f.Extension, StringComparer.OrdinalIgnoreCase)))).Where(f => f.Genre >= 0)
            .GroupBy(f => f.Genre).Select(g => new Queue<FileInfo>(g.Select(f => f.Fichier).OrderBy(_ => hasard.Next()))).OrderBy(_ => hasard.Next()).ToList();
        var choisis = new List<FileInfo>();
        while (choisis.Count < Nombre && parGenre.Any(q => q.Count > 0))
            foreach (var genre in parGenre.Where(q => q.Count > 0).Take(Nombre - choisis.Count))
                choisis.Add(genre.Dequeue());
        return choisis;
    }

    /// <summary>Pose ces copies dans un dossier neuf et les relit : la même route qu'une vraie restauration.</summary>
    public static EssaiRendu Rendre(IReadOnlyList<FileInfo> copies, string dossier, CancellationToken jeton)
    {
        List<string> rendus = [], fautes = [];
        foreach (var copie in copies)
        {
            jeton.ThrowIfCancellationRequested();
            try
            {
                var pose = RetrouverSauvegarde.Rendre(new(copie.FullName, copie.LastWriteTime, copie.Length, null), Path.Combine(dossier, copie.Name));
                rendus.Add(pose);
                if (!Pareils(copie.FullName, pose))
                    fautes.Add(copie.Name);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { fautes.Add(copie.Name); }
        }
        Suivi.Noter("sauvegarde", $"essai de restauration : {rendus.Count} rendus, {fautes.Count} fautes");
        return new(dossier, rendus, fautes);
    }

    private static bool Pareils(string a, string b)
    {
        using FileStream x = File.OpenRead(a), y = File.OpenRead(b);
        return System.Security.Cryptography.SHA256.HashData(x).AsSpan().SequenceEqual(System.Security.Cryptography.SHA256.HashData(y));
    }
}
