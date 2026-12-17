namespace Hygie.Coeur.Nettoyage;

/// <summary>
/// Trace de chaque suppression, dans %LocalAppData%\Hygie\journaux (jamais dans un dossier
/// que l'outil nettoie lui-même). Sert à répondre à « où est passé mon fichier ? ».
/// </summary>
public sealed class JournalNettoyage : IDisposable
{
    private readonly StreamWriter _ecrivain;
    private readonly Lock _verrou = new();

    public string Chemin { get; }

    public static string Dossier { get; } = Path.Combine(Systeme.Produit.Donnees, "journaux");

    private JournalNettoyage(string chemin)
    {
        Chemin = chemin;
        // À la suite : deux passages dans la même seconde partagent leur fichier au lieu de s'effacer.
        _ecrivain = new StreamWriter(Systeme.DossierDonnees.Ouvrir(chemin), System.Text.Encoding.UTF8);
        _ecrivain.BaseStream.Seek(0, SeekOrigin.End);
        _ecrivain.WriteLine($"# Nettoyage du {DateTime.Now:dd/MM/yyyy HH:mm:ss}");
        _ecrivain.WriteLine("# état\toctets\tchemin");
        Systeme.Suivi.Noter("journal", chemin);
    }

    public static JournalNettoyage Ouvrir(string? dossier = null)
    {
        dossier ??= Dossier;
        Directory.CreateDirectory(dossier);
        Oublier(dossier, DateTime.Now);
        return new JournalNettoyage(Path.Combine(dossier, $"nettoyage-{DateTime.Now:yyyyMMdd-HHmmss}.log"));
    }

    /// <summary>Un an suffit pour demander « où est passé mon fichier ? ».</summary>
    internal static readonly TimeSpan Conservation = TimeSpan.FromDays(365);

    internal static void Oublier(string dossier, DateTime maintenant)
    {
        foreach (var fichier in Directory.EnumerateFiles(dossier, "nettoyage-*.log"))
            if (maintenant - LectureJournaux.DateDe(fichier) > Conservation)
                ExplorateurFichiers.SupprimerFichier(fichier);
    }

    /// <summary>Note ce qui est parti à la Corbeille ; un journal impossible à écrire ne gêne pas l'envoi, déjà fait.</summary>
    public static void NoterCorbeille(string origine, IEnumerable<(string Chemin, long Taille)> partis, string? dossier = null)
    {
        var liste = partis.ToList();
        if (liste.Count == 0)
            return;
        try
        {
            using var journal = Ouvrir(dossier);
            journal.Ecrire($"# origine : {origine}, vers la Corbeille");
            foreach (var (chemin, taille) in liste)
                journal.Ecrire($"{VersCorbeille}\t{taille}\t{chemin}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    internal const string VersCorbeille = "corbeille";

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
