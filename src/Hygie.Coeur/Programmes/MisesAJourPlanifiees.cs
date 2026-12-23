using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Programmes;

/// <summary>Une version que l'installateur a refusée, et quand.</summary>
public sealed record EchecMiseAJour(string Version, DateTime Date)
{
    /// <summary>Un passage quotidien relancerait sinon le même installateur, et la même notification, tous les jours.</summary>
    public bool TropTot(MiseAJour p, DateTime maintenant) => Version == p.Disponible && maintenant - Date < TimeSpan.FromDays(6.5);
}

/// <param name="Ouvertes">Laissées pour plus tard : le logiciel était ouvert.</param>
public sealed record BilanMisesAJour(IReadOnlyList<string> Faites, IReadOnlyList<string> Echouees, IReadOnlyList<string> Ouvertes)
{
    public string Texte => Ouvertes.Count == 0 ? Installees
        : $"{(Faites.Count + Echouees.Count == 0 ? "" : Installees + " ")}Laissés parce qu'ils étaient ouverts : {string.Join(", ", Ouvertes)}.";

    private string Installees => (Faites.Count, Echouees.Count) switch
    {
        (0, 0) => "Rien à faire : les logiciels suivis sont à jour.",
        (_, 0) => $"À jour : {string.Join(", ", Faites)}.",
        (0, _) => $"Échec : {string.Join(", ", Echouees)}.",
        _ => $"À jour : {string.Join(", ", Faites)}. Échec : {string.Join(", ", Echouees)}.",
    };
}

/// <summary>Ce que le passage planifié a le droit de mettre à jour.</summary>
/// <param name="Suivis">Les seuls concernés, sauf si tout est suivi.</param>
/// <param name="Laisses">Ceux qu'on laisse de côté quand tout est suivi.</param>
public sealed partial record ChoixSuivi(IReadOnlyCollection<string> Suivis, bool Tout = false, IReadOnlyCollection<string>? Laisses = null)
{
    public static ChoixSuivi Lire(Preferences p) => new(p.PaquetsPlanifies, p.SuivreTout, p.PaquetsLaisses);

    public bool Vide => !Tout && Suivis.Count == 0;

    public bool Concerne(MiseAJour p) => p.ADemander
        && !(Tout && Laisses?.Contains(p.Id, StringComparer.OrdinalIgnoreCase) == true)
        && (Suivis.Contains(p.Id, StringComparer.OrdinalIgnoreCase) || Tout && !ToucheLaCarteMere(p));

    /// <summary>Un BIOS ou un microprogramme posé sans personne devant l'écran peut rendre le PC inutilisable : à choisir un par un.</summary>
    internal static bool ToucheLaCarteMere(MiseAJour p) => CarteMere().IsMatch(p.Id) || CarteMere().IsMatch(p.Nom);

    [System.Text.RegularExpressions.GeneratedRegex(@"BIOS|UEFI|Firmware|Microprogramme", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex CarteMere();
}

/// <summary>Passage planifié : met à jour par winget les seuls logiciels choisis, et garde une trace.</summary>
public static class MisesAJourPlanifiees
{
    public static string Journal { get; set; } = Path.Combine(Produit.Donnees, "mises-a-jour.log");

    public static async Task<BilanMisesAJour> ExecuterAsync(ChoixSuivi choix,
        Func<Task<IReadOnlyList<MiseAJour>>>? lister = null, Func<string, Task<ResultatMiseAJour>>? mettreAJour = null, Func<MiseAJour, bool>? ouvert = null,
        Dictionary<string, EchecMiseAJour>? echecs = null)
    {
        var disponibles = choix.Vide ? [] : await (lister ?? (() => MisesAJour.ListerProposeesAsync()))();
        using var passage = PassageMisesAJour.Commencer();
        var faites = new List<string>();
        var echouees = new List<string>();
        var ouvertes = new List<string>();
        foreach (var p in disponibles.Where(choix.Concerne))
        {
            // Demandé juste avant chacun : les précédents ont pu prendre une heure.
            if (ouvert?.Invoke(p) == true)
            {
                ouvertes.Add(p.Nom);
                continue;
            }
            if (echecs?.GetValueOrDefault(p.Id)?.TropTot(p, DateTime.Now) == true)
                continue;
            var resultat = await (mettreAJour ?? (id => MisesAJour.MettreAJourAsync(id)))(p.Id);
            (resultat.Reussi ? faites : echouees).Add(p.Nom);
            if (resultat.Reussi)
                MisesAJour.Retenir(p);
            echecs?.Remove(p.Id);
            if (!resultat.Reussi)
                echecs?.Add(p.Id, new(p.Disponible, DateTime.Now));
            Noter($"{p.Id}\t{p.Version} -> {p.Disponible}\t{(resultat.Reussi ? "fait" : $"échec 0x{resultat.Code:X8} {resultat.Message}")}");
        }
        var bilan = new BilanMisesAJour(faites, echouees, ouvertes);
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
