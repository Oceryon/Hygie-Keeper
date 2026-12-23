namespace Hygie.Coeur.Systeme;

/// <summary>
/// Un dossier tenu par un fichier ouvert dedans, le temps d'y écrire. Tant qu'il l'est, Windows refuse de renommer ce
/// dossier, ceux qui y mènent, et d'en faire une jonction (il faudrait qu'il soit vide). Hygie administrateur copie dans
/// des dossiers que n'importe quel programme peut échanger : sans cela, elle écrirait dans C:\Windows à sa place.
/// </summary>
public sealed class DossierTenu : IDisposable
{
    /// <summary>Fin du nom des fichiers provisoires d'Hygie : une sauvegarde les reconnaît et ne les prend jamais pour une copie.</summary>
    public const string Partiel = ".hygie-partiel";

    private readonly FileStream? _ancre;

    private DossierTenu(FileStream? ancre) => _ancre = ancre;

    /// <summary>
    /// Crée au besoin ce dossier et ceux qui y mènent, chacun dans un parent déjà vérifié, puis le tient. Sans droits
    /// d'administrateur, le crée seulement : le programme qui tricherait n'y gagnerait rien.
    /// </summary>
    /// <exception cref="IOException">Il mène ailleurs, ou Windows refuse d'y écrire.</exception>
    public static DossierTenu Creer(string dossier)
    {
        if (!CheminReel.Exige)
        {
            Directory.CreateDirectory(dossier);
            return new(null);
        }
        if (Directory.Exists(dossier) || Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(dossier)) is not { } parent)
            return Ancrer(dossier);
        using (Creer(parent))
        {
            Directory.CreateDirectory(dossier);
            return Ancrer(dossier);
        }
    }

    private static DossierTenu Ancrer(string dossier)
    {
        var fichier = Path.Combine(dossier, $".{Guid.NewGuid():N}{Partiel}");
        var ancre = new FileStream(fichier, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 1, FileOptions.DeleteOnClose);
        if (CheminReel.EstDirect(ancre.SafeFileHandle, fichier))
            return new(ancre);
        ancre.Dispose();
        throw new IOException($"{dossier} mène ailleurs (jonction ou lien) : Hygie n'y écrit pas en administrateur.");
    }

    /// <summary>Tient un fichier à lire, pour que son chemin mène au même jusqu'à la fin de la lecture ; nul sans droits d'administrateur.</summary>
    /// <exception cref="IOException">Il mène ailleurs, ou un autre programme le garde pour lui.</exception>
    public static IDisposable? Lire(string fichier)
    {
        if (!CheminReel.Exige)
            return null;
        var flux = new FileStream(fichier, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (CheminReel.EstDirect(flux.SafeFileHandle, fichier))
            return flux;
        flux.Dispose();
        throw new IOException($"{fichier} mène ailleurs : Hygie ne le lit pas en administrateur.");
    }

    public void Dispose() => _ancre?.Dispose();
}

/// <summary>Garde quelques dossiers tenus d'un fichier à l'autre : les refaire à chaque copie doublerait les écritures.</summary>
public sealed class DossiersTenus : IDisposable
{
    private const int Maximum = 32;

    private readonly Dictionary<string, DossierTenu> _tenus = new(StringComparer.OrdinalIgnoreCase);

    public void Tenir(string dossier)
    {
        if (_tenus.ContainsKey(dossier))
            return;
        if (_tenus.Count >= Maximum)
            Dispose();
        _tenus[dossier] = DossierTenu.Creer(dossier);
    }

    public void Dispose()
    {
        foreach (var d in _tenus.Values)
            d.Dispose();
        _tenus.Clear();
    }
}
