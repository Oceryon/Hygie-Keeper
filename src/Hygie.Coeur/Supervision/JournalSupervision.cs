using System.Text.Json;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Supervision;

/// <summary>Ce que les veilleurs ont vu : un fichier par mois, une ligne JSON par événement, sur ce PC seulement.</summary>
public sealed class JournalSupervision(string dossier)
{
    private static readonly Lock Verrou = new();

    public static string DossierParDefaut { get; } = Path.Combine(Produit.Donnees, "supervision");

    public string Dossier => dossier;

    private string Fichier(DateTime date) => Path.Combine(dossier, $"journal-{date:yyyyMM}.jsonl");

    private IEnumerable<string> Fichiers() => Directory.Exists(dossier) ? Directory.GetFiles(dossier, "journal-*.jsonl").Order(StringComparer.Ordinal) : [];

    public void Ajouter(IReadOnlyList<Evenement> evenements)
    {
        if (evenements.Count == 0)
            return;
        lock (Verrou)
        {
            Directory.CreateDirectory(dossier);
            foreach (var mois in evenements.GroupBy(e => Fichier(e.Date)))
                Hygie.Coeur.Systeme.DossierDonnees.Ajouter(mois.Key, string.Concat(mois.Select(e => JsonSerializer.Serialize(e, EnClair) + Environment.NewLine)));
        }
    }

    /// <summary>Du plus récent au plus ancien. Une ligne abîmée par une coupure de courant est sautée.</summary>
    public IReadOnlyList<Evenement> Lire(DateTime depuis)
    {
        lock (Verrou)
            return Fichiers().Where(f => string.CompareOrdinal(Path.GetFileName(f), Path.GetFileName(Fichier(depuis))) >= 0)
                .SelectMany(File.ReadAllLines).Select(Interpreter).OfType<Evenement>()
                .Where(e => e.Date >= depuis).OrderByDescending(e => e.Date).ToList();
    }

    private static Evenement? Interpreter(string ligne)
    {
        try { return JsonSerializer.Deserialize<Evenement>(ligne); }
        catch (JsonException) { return null; }
    }

    public void Oublier(DateTime avant) => Garder(e => e.Date >= avant);

    public void Effacer() => Garder(_ => false);

    /// <summary>Retire toute ligne qui nomme l'un de ces fichiers ou le contenu d'un de ces dossiers : ils viennent d'être broyés.</summary>
    public void Retirer(IReadOnlyList<string> chemins) => Garder(e => !Nomme(e, chemins));

    /// <summary>Vrai si l'événement désigne un de ces chemins ou ce qu'il contient.</summary>
    internal static bool Nomme(Evenement e, IReadOnlyList<string> chemins) => chemins.Any(c =>
        e.Chemin is { } v && (Chemins.Egaux(v, c) || Chemins.EstDans(v, c))
        || $"{e.Titre}\n{e.Detail}".Contains(c, StringComparison.OrdinalIgnoreCase));

    // Les accents en clair : ce journal se lit aussi au bloc-notes.
    private static readonly JsonSerializerOptions EnClair = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private void Garder(Func<Evenement, bool> garder)
    {
        lock (Verrou)
            foreach (var fichier in Fichiers())
            {
                var lignes = File.ReadAllLines(fichier);
                var restantes = lignes.Where(l => Interpreter(l) is { } e && garder(e)).ToList();
                if (restantes.Count == 0)
                    File.Delete(fichier);
                else if (restantes.Count < lignes.Length)
                    Hygie.Coeur.Systeme.DossierDonnees.EcrireLignes(fichier, restantes);
            }
    }
}
