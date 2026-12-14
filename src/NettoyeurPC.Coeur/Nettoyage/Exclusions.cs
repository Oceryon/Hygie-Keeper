namespace NettoyeurPC.Coeur.Nettoyage;

/// <summary>
/// Fichiers et dossiers que le nettoyage ne touche jamais, quelle que soit la catégorie : un par ligne
/// dans %LocalAppData%\NettoyeurPC\exclusions.txt. Un dossier exclut tout son contenu.
/// </summary>
public static class Exclusions
{
    private static readonly Lock Verrou = new();
    private static List<string>? _cache;
    private static string _fichier = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NettoyeurPC", "exclusions.txt");

    public static string Fichier
    {
        get => _fichier;
        set
        {
            lock (Verrou)
            {
                _fichier = value;
                _cache = null;
            }
        }
    }

    public static IReadOnlyList<string> Lister()
    {
        lock (Verrou)
        {
            _cache ??= File.Exists(_fichier)
                ? File.ReadAllLines(_fichier).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#'))
                    .Select(Normaliser).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
                : [];
            return _cache;
        }
    }

    public static void Ajouter(string chemin) => Ecrire(Lister().Append(Normaliser(chemin)));

    public static void Retirer(string chemin) =>
        Ecrire(Lister().Where(e => !string.Equals(e, Normaliser(chemin), StringComparison.OrdinalIgnoreCase)));

    /// <summary>Vrai si le chemin est exclu lui-même ou se trouve sous un dossier exclu.</summary>
    public static bool Contient(string chemin)
    {
        var liste = Lister();
        if (liste.Count == 0)
            return false;
        return liste.Any(e => string.Equals(chemin, e, StringComparison.OrdinalIgnoreCase)
            || chemin.StartsWith(e + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
    }

    private static void Ecrire(IEnumerable<string> liste)
    {
        var lignes = liste.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        lock (Verrou)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_fichier)!);
            File.WriteAllLines(_fichier, ["# Chemins que NettoyeurPC ne supprime jamais (un par ligne)", .. lignes]);
            _cache = null;
        }
    }

    private static string Normaliser(string chemin) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(chemin));
}
