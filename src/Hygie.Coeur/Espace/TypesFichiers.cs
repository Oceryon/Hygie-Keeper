namespace Hygie.Coeur.Espace;

public sealed record PoidsType(string Nom, long Taille, int Fichiers, IReadOnlyList<string> Extensions);

/// <summary>Répartition de la place par genre de fichiers, d'après leur extension.</summary>
public static class TypesFichiers
{
    public const string Autres = "Autres";

    private static readonly Dictionary<string, string[]> Genres = new()
    {
        ["Vidéos"] = [".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".m4v", ".mpg", ".mpeg", ".flv", ".m2ts", ".vob"],
        ["Images et photos"] = [".jpg", ".jpeg", ".png", ".gif", ".bmp", ".tif", ".tiff", ".webp", ".heic", ".avif", ".svg", ".psd", ".cr2", ".cr3", ".nef", ".arw", ".dng", ".raf"],
        ["Musique et sons"] = [".mp3", ".flac", ".wav", ".m4a", ".aac", ".ogg", ".opus", ".wma", ".aiff"],
        ["Documents"] = [".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".odt", ".ods", ".odp", ".txt", ".md", ".rtf", ".epub", ".csv"],
        ["Archives et images de disque"] = [".zip", ".7z", ".rar", ".tar", ".gz", ".bz2", ".xz", ".zst", ".cab", ".iso", ".img", ".vhd", ".vhdx", ".vmdk", ".vdi", ".wim"],
        ["Programmes et installateurs"] = [".exe", ".dll", ".msi", ".msix", ".appx", ".sys", ".so", ".node", ".jar", ".apk", ".pyd", ".lib", ".pdb"],
        ["Données de jeux"] = [".pak", ".ucas", ".utoc", ".pck", ".bsa", ".ba2", ".vpk", ".assets", ".ress", ".resource", ".bundle", ".rpf", ".forge", ".wem", ".bnk", ".paz", ".pamt", ".uasset", ".ubulk", ".cas"],
        ["Code et pages web"] = [".cs", ".js", ".ts", ".py", ".java", ".c", ".cpp", ".h", ".html", ".css", ".json", ".xml", ".yml", ".yaml", ".map", ".sql"],
        ["Journaux et bases"] = [".log", ".db", ".sqlite", ".sqlite3", ".mdf", ".ldf", ".ldb", ".etl", ".dmp", ".bak", ".tmp", ".edb"],
    };

    private static readonly Dictionary<string, string> ParExtension =
        Genres.SelectMany(g => g.Value.Select(e => (Extension: e, Genre: g.Key))).ToDictionary(x => x.Extension, x => x.Genre, StringComparer.OrdinalIgnoreCase);

    public static string Genre(string extension) => ParExtension.GetValueOrDefault(extension, Autres);

    /// <summary>Les genres du plus lourd au plus léger, chacun avec ses trois extensions les plus lourdes.</summary>
    public static IReadOnlyList<PoidsType> Regrouper(IReadOnlyDictionary<string, (long Taille, int Fichiers)> parExtension) =>
        parExtension.GroupBy(e => Genre(e.Key))
            .Select(g => new PoidsType(g.Key, g.Sum(e => e.Value.Taille), g.Sum(e => e.Value.Fichiers),
                g.OrderByDescending(e => e.Value.Taille).Take(3).Select(e => e.Key.Length == 0 ? "sans extension" : e.Key.ToLowerInvariant()).ToList()))
            .OrderByDescending(t => t.Taille)
            .ToList();
}
