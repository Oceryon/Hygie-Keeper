namespace Hygie.Coeur.Nettoyage;

/// <summary>
/// Un dossier à vider. <paramref name="AgeMinimal"/> protège les fichiers récents, que le logiciel
/// qui les a créés est peut-être encore en train d'utiliser (installation en cours, par exemple).
/// </summary>
public sealed record CibleDossier(string Racine, string Motif = "*", bool Recursif = true, TimeSpan? AgeMinimal = null);

/// <summary>
/// Catégorie de nettoyage définie par une liste de dossiers. Les cibles sont calculées à chaque
/// analyse (et non une fois pour toutes) pour suivre les profils de navigateur créés entre-temps.
/// </summary>
public sealed class CategorieDossiers(
    string id,
    string nom,
    string description,
    string groupe,
    Func<IEnumerable<CibleDossier>> cibles,
    bool cocheeParDefaut = true,
    bool necessiteAdmin = false,
    IReadOnlyList<string>? processusBloquants = null,
    bool exigeFermeture = false) : ICategorieNettoyage
{
    public string Id => id;
    public string Nom => nom;
    public string Description => description;
    public string Groupe => groupe;
    public bool CocheeParDefaut => cocheeParDefaut;
    public bool NecessiteAdmin => necessiteAdmin;
    public IReadOnlyList<string> ProcessusBloquants => processusBloquants ?? [];
    public bool ExigeFermeture => exigeFermeture;

    public bool EstPresente => Cibles().Any(c => Directory.Exists(c.Racine));

    internal List<CibleDossier> Cibles()
    {
        try { return cibles().ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    public ResultatAnalyse Analyser(CancellationToken jeton)
    {
        var vus = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var elements = new List<ElementNettoyable>();
        var maintenant = DateTime.UtcNow;

        foreach (var cible in Cibles())
        {
            foreach (var fichier in ExplorateurFichiers.Fichiers(new DirectoryInfo(cible.Racine), cible.Motif, cible.Recursif, jeton))
            {
                if (!vus.Add(fichier.FullName) || Exclusions.Contient(fichier.FullName))
                    continue;
                try
                {
                    // Un fichier extrait d'une archive ou copié garde sa vieille date de modification : sa création,
                    // elle, dit qu'il vient d'arriver.
                    var recent = fichier.CreationTimeUtc > fichier.LastWriteTimeUtc ? fichier.CreationTimeUtc : fichier.LastWriteTimeUtc;
                    if (cible.AgeMinimal is { } age && maintenant - recent < age)
                        continue;
                    elements.Add(new ElementNettoyable(fichier.FullName, fichier.Length));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        return ResultatAnalyse.Depuis(elements);
    }

    public ResultatNettoyage Nettoyer(ResultatAnalyse analyse, JournalNettoyage? journal, CancellationToken jeton)
    {
        int supprimes = 0, ignores = 0;
        long octets = 0;

        foreach (var element in analyse.Elements)
        {
            // Pas d'exception : ce qui est déjà supprimé doit rester compté.
            if (jeton.IsCancellationRequested)
                return new ResultatNettoyage(supprimes, ignores, octets, Interrompu: true);
            // Une exclusion ajoutée entre l'analyse et le nettoyage compte aussi.
            if (!Exclusions.Contient(element.Chemin) && ExplorateurFichiers.SupprimerFichier(element.Chemin))
            {
                supprimes++;
                octets += element.Taille;
                journal?.Ecrire($"supprimé\t{element.Taille}\t{element.Chemin}");
            }
            else
            {
                ignores++;
                journal?.Ecrire($"ignoré\t{element.Taille}\t{element.Chemin}");
            }
        }

        foreach (var cible in Cibles().Where(c => c.Recursif))
            ExplorateurFichiers.SupprimerSousDossiersVides(new DirectoryInfo(cible.Racine), cible.AgeMinimal);

        return new ResultatNettoyage(supprimes, ignores, octets);
    }
}
