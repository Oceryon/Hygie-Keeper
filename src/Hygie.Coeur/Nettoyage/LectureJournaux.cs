using System.Globalization;

namespace Hygie.Coeur.Nettoyage;

public sealed record ResumeJournal(string Chemin, DateTime Date, string Origine, int Supprimes, int Ignores, long Octets);

public sealed record LigneJournal(string Etat, long Octets, string Chemin, DateTime Passage);

/// <summary>Relecture des journaux de nettoyage, pour répondre à « où est passé mon fichier ? » sans ouvrir de fichier.</summary>
public static class LectureJournaux
{
    public static IReadOnlyList<ResumeJournal> Lister(string? dossier = null) =>
        Fichiers(dossier).Select(Resumer).OfType<ResumeJournal>().OrderByDescending(j => j.Date).ToList();

    public static IReadOnlyList<LigneJournal> Lire(ResumeJournal journal, int limite = 5000) =>
        Lignes(journal.Chemin, journal.Date).Take(limite).ToList();

    /// <summary>Cherche un morceau de chemin dans tous les journaux, du plus récent au plus ancien.</summary>
    public static IReadOnlyList<LigneJournal> Chercher(string texte, string? dossier = null, int limite = 500) =>
        Fichiers(dossier)
            .Select(f => (Fichier: f, Date: DateDe(f)))
            .OrderByDescending(f => f.Date)
            .SelectMany(f => Lignes(f.Fichier, f.Date))
            .Where(l => l.Chemin.Contains(texte, StringComparison.CurrentCultureIgnoreCase))
            .Take(limite)
            .ToList();

    private static IEnumerable<string> Fichiers(string? dossier)
    {
        dossier ??= JournalNettoyage.Dossier;
        return Directory.Exists(dossier) ? Directory.EnumerateFiles(dossier, "nettoyage-*.log") : [];
    }

    internal static DateTime DateDe(string fichier) =>
        DateTime.TryParseExact(Path.GetFileNameWithoutExtension(fichier).Replace("nettoyage-", ""), "yyyyMMdd-HHmmss",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : File.GetLastWriteTime(fichier);

    private static ResumeJournal? Resumer(string fichier)
    {
        var date = DateDe(fichier);
        int supprimes = 0, ignores = 0;
        long octets = 0;
        foreach (var l in Lignes(fichier, date))
        {
            // « vidée » : la Corbeille ; « effacé » : une valeur d'historique du registre.
            if (l.Etat is "supprimé" or "vidée" or "effacé") { supprimes++; octets += l.Octets; }
            // Parti, mais récupérable : la place n'est rendue qu'une fois la Corbeille vidée.
            else if (l.Etat == JournalNettoyage.VersCorbeille) supprimes++;
            else ignores++;
        }
        return new ResumeJournal(fichier, date, Origine(fichier), supprimes, ignores, octets);
    }

    private static string Origine(string fichier)
    {
        foreach (var ligne in LireLignes(fichier).Take(4))
        {
            if (ligne.StartsWith("# nettoyage planifié", StringComparison.Ordinal)) return "Nettoyage planifié";
            if (ligne.StartsWith("# origine : ", StringComparison.Ordinal)) return ligne["# origine : ".Length..];
            if (ligne.StartsWith("# reprise", StringComparison.Ordinal)) return "Reprise de NettoyeurPC";
        }
        return "Nettoyage manuel";
    }

    private static IEnumerable<LigneJournal> Lignes(string fichier, DateTime passage)
    {
        foreach (var ligne in LireLignes(fichier))
        {
            var champs = ligne.Split('\t', 3);
            if (champs.Length == 3 && !ligne.StartsWith('#') && long.TryParse(champs[1], out var octets))
                yield return new LigneJournal(champs[0], octets, champs[2], passage);
        }
    }

    private static string[] LireLignes(string fichier)
    {
        try
        {
            using var flux = new FileStream(fichier, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var lecteur = new StreamReader(flux);
            return lecteur.ReadToEnd().ReplaceLineEndings("\n").Split('\n');
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }
}
