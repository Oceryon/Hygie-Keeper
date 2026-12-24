namespace Hygie.Coeur.Nettoyage;

/// <summary>
/// Parcours et suppression prudents. Trois règles, parce qu'un nettoyeur qui se trompe détruit
/// des données :
/// 1. ne jamais traverser une jonction ni un lien symbolique (un lien dans %TEMP% vers Documents
///    ferait vider Documents) ;
/// 2. ne jamais toucher un fichier « en nuage » (OneDrive) : ce sont aussi des points d'analyse,
///    et supprimer l'espace réservé supprime le fichier sur tous les appareils ;
/// 3. ne jamais forcer : un fichier verrouillé ou refusé est laissé en place et compté à part.
/// </summary>
public static class ExplorateurFichiers
{
    private static readonly EnumerationOptions Options = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
        MatchType = MatchType.Win32,
    };

    internal static bool EstPointAnalyse(FileAttributes attributs) =>
        (attributs & FileAttributes.ReparsePoint) != 0;

    /// <param name="ecarte">Sous-dossiers à ne pas ouvrir.</param>
    public static IEnumerable<FileInfo> Fichiers(DirectoryInfo racine, string motif, bool recursif, CancellationToken jeton, Func<DirectoryInfo, bool>? ecarte = null)
    {
        if (!racine.Exists || EstPointAnalyse(racine.Attributes))
            yield break;

        var aVisiter = new Stack<DirectoryInfo>();
        aVisiter.Push(racine);
        while (aVisiter.Count > 0)
        {
            jeton.ThrowIfCancellationRequested();
            var dossier = aVisiter.Pop();

            FileInfo[] fichiers;
            DirectoryInfo[] sousDossiers;
            try
            {
                fichiers = dossier.GetFiles(motif, Options);
                sousDossiers = recursif ? dossier.GetDirectories("*", Options) : [];
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var fichier in fichiers)
                if (!EstPointAnalyse(fichier.Attributes))
                    yield return fichier;

            foreach (var sousDossier in sousDossiers)
                if (!EstPointAnalyse(sousDossier.Attributes) && ecarte?.Invoke(sousDossier) != true)
                    aVisiter.Push(sousDossier);
        }
    }

    /// <summary>Supprime un fichier s'il le peut ; rend faux sans lever d'exception sinon.</summary>
    public static bool SupprimerFichier(string chemin)
    {
        try { return Systeme.CheminReel.Supprimer(chemin); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    /// <summary>
    /// Efface un dossier de travail d'Hygie avec ce qu'il contient, chaque élément par sa poignée. Un lien posé dedans, ou un
    /// dossier échangé entre-temps, est laissé : l'effacement de .NET, lui, irait vider l'endroit où il mène. Rend faux s'il
    /// reste quelque chose.
    /// </summary>
    public static bool SupprimerDossier(string dossier)
    {
        try
        {
            var racine = new DirectoryInfo(dossier);
            if (!racine.Exists)
                return true;
            if (EstPointAnalyse(racine.Attributes))
                return false;
            foreach (var element in racine.GetFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0 }))
                _ = element is DirectoryInfo ? SupprimerDossier(element.FullName) : SupprimerFichier(element.FullName);
            return Systeme.CheminReel.Supprimer(dossier, dossier: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    /// <summary>
    /// Retire les sous-dossiers devenus vides, du plus profond au moins profond. La racine elle-même
    /// est toujours conservée : des logiciels comptent sur l'existence de leur dossier de cache. Un dossier
    /// exclu, ou créé depuis moins que l'âge minimal (une installation vient de le préparer), reste aussi.
    /// L'âge se lit à la création : en vider un change sa date de modification.
    /// </summary>
    public static int SupprimerSousDossiersVides(DirectoryInfo racine, TimeSpan? ageMinimal = null)
    {
        if (!racine.Exists || EstPointAnalyse(racine.Attributes))
            return 0;

        int retires = 0;
        DirectoryInfo[] sousDossiers;
        try { sousDossiers = racine.GetDirectories("*", Options); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }

        foreach (var sousDossier in sousDossiers)
        {
            if (EstPointAnalyse(sousDossier.Attributes) || Exclusions.Contient(sousDossier.FullName))
                continue;
            retires += SupprimerSousDossiersVides(sousDossier, ageMinimal);
            try
            {
                if (ageMinimal is { } age && DateTime.UtcNow - sousDossier.CreationTimeUtc < age)
                    continue;
                if (!sousDossier.EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0 }).Any()
                    && Systeme.CheminReel.Supprimer(sousDossier.FullName, dossier: true))
                    retires++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
        return retires;
    }
}
