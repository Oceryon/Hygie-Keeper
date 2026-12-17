using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Programmes;

public sealed record BilanMisesAJour(IReadOnlyList<string> Faites, IReadOnlyList<string> Echouees)
{
    public string Texte => (Faites.Count, Echouees.Count) switch
    {
        (0, 0) => "Rien à faire : les logiciels suivis sont à jour.",
        (_, 0) => $"À jour : {string.Join(", ", Faites)}.",
        (0, _) => $"Échec : {string.Join(", ", Echouees)}.",
        _ => $"À jour : {string.Join(", ", Faites)}. Échec : {string.Join(", ", Echouees)}.",
    };
}

/// <summary>Passage hebdomadaire : met à jour par winget les seuls logiciels choisis, et garde une trace.</summary>
public static class MisesAJourPlanifiees
{
    public static string Journal { get; set; } = Path.Combine(Produit.Donnees, "mises-a-jour.log");

    public static async Task<BilanMisesAJour> ExecuterAsync(IReadOnlyCollection<string> suivis,
        Func<Task<IReadOnlyList<MiseAJour>>>? lister = null, Func<string, Task<ResultatMiseAJour>>? mettreAJour = null)
    {
        var disponibles = suivis.Count == 0 ? [] : await (lister ?? (() => MisesAJour.ListerProposeesAsync()))();
        using var passage = PassageMisesAJour.Commencer();
        var faites = new List<string>();
        var echouees = new List<string>();
        foreach (var p in disponibles.Where(p => p.IdComplet && suivis.Contains(p.Id, StringComparer.OrdinalIgnoreCase)))
        {
            var resultat = await (mettreAJour ?? (id => MisesAJour.MettreAJourAsync(id)))(p.Id);
            (resultat.Reussi ? faites : echouees).Add(p.Nom);
            if (resultat.Reussi)
                MisesAJour.Retenir(p);
            Noter($"{p.Id}\t{p.Version} -> {p.Disponible}\t{(resultat.Reussi ? "fait" : $"échec 0x{resultat.Code:X8} {resultat.Message}")}");
        }
        var bilan = new BilanMisesAJour(faites, echouees);
        Noter(bilan.Texte);
        return bilan;
    }

    public static string? DernierPassage()
    {
        try { return File.Exists(Journal) ? File.ReadLines(Journal).LastOrDefault(l => l.Length > 0)?.Replace("\t", " : ") : null; }
        catch (IOException) { return null; }
    }

    internal const long TailleMaximale = 512 * 1024;

    /// <summary>Trop long, le journal perd sa moitié la plus ancienne.</summary>
    private static void Raccourcir()
    {
        if (!File.Exists(Journal) || new FileInfo(Journal).Length <= TailleMaximale)
            return;
        var lignes = File.ReadAllLines(Journal);
        Hygie.Coeur.Systeme.DossierDonnees.EcrireLignes(Journal, lignes.Skip(lignes.Length / 2));
    }

    private static void Noter(string ligne)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Journal)!);
        Raccourcir();
        Hygie.Coeur.Systeme.DossierDonnees.Ajouter(Journal, $"{DateTime.Now:dd/MM/yyyy HH:mm}\t{ligne}\n");
    }
}
