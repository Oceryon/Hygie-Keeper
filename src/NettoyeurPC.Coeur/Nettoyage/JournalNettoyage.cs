namespace NettoyeurPC.Coeur.Nettoyage;

/// <summary>
/// Trace de chaque suppression, dans %LocalAppData%\NettoyeurPC\journaux (jamais dans un dossier
/// que l'outil nettoie lui-même). Sert à répondre à « où est passé mon fichier ? ».
/// </summary>
public sealed class JournalNettoyage : IDisposable
{
    private readonly StreamWriter _ecrivain;
    private readonly Lock _verrou = new();

    public string Chemin { get; }

    public static string Dossier { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NettoyeurPC", "journaux");

    private JournalNettoyage(string chemin)
    {
        Chemin = chemin;
        _ecrivain = new StreamWriter(chemin, append: false, System.Text.Encoding.UTF8);
        _ecrivain.WriteLine($"# Nettoyage du {DateTime.Now:dd/MM/yyyy HH:mm:ss}");
        _ecrivain.WriteLine("# état\toctets\tchemin");
    }

    public static JournalNettoyage Ouvrir(string? dossier = null)
    {
        dossier ??= Dossier;
        Directory.CreateDirectory(dossier);
        return new JournalNettoyage(Path.Combine(dossier, $"nettoyage-{DateTime.Now:yyyyMMdd-HHmmss}.log"));
    }

    public void Ecrire(string ligne)
    {
        lock (_verrou)
            _ecrivain.WriteLine(ligne);
    }

    public void Dispose()
    {
        lock (_verrou)
            _ecrivain.Dispose();
    }
}
