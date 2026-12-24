using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Sauvegarde;

/// <summary>Un fichier dont le PC n'a que le nom ; son contenu est chez OneDrive ou un semblable.</summary>
/// <param name="Groupe">Où il est, en deux noms au plus : « Documents › Impôts ».</param>
public sealed record FichierEnLigne(string Chemin, long Taille, string Groupe);

public sealed record AvanceEnLigne(int Faits, int Total, long Octets, long OctetsTotal);

/// <param name="Laisses">Ceux qui sont toujours en ligne.</param>
/// <param name="Arret">Pourquoi on s'est arrêté en route ; vide si on est allé au bout.</param>
public sealed record BilanEnLigne(int Revenus, int Laisses, long Octets, string Arret = "");

/// <summary>
/// Les fichiers des dossiers sauvegardés que la sauvegarde ne peut pas copier. Si le compte en ligne est perdu, piraté ou
/// vidé par erreur, il n'en reste rien : les faire revenir suffit pour que la copie suivante les prenne.
/// </summary>
public static class EnLigne
{
    /// <summary>Remplir le disque pour une copie de sûreté ferait plus de mal que de bien.</summary>
    internal const long Marge = 5L << 30;

    public static IReadOnlyList<FichierEnLigne> Lister(IReadOnlyList<string> dossiers, CancellationToken jeton) =>
        dossiers.SelectMany(d => CopieSauvegarde.GardesEnLigne([d], jeton).Select(f => new FichierEnLigne(f.FullName, f.Length, Groupe(d, f.FullName))))
            .DistinctBy(f => f.Chemin, StringComparer.OrdinalIgnoreCase).ToList();

    internal static string Groupe(string dossier, string fichier)
    {
        var racine = Path.TrimEndingDirectorySeparator(dossier);
        var nom = Path.GetFileName(racine) is { Length: > 0 } n ? n : racine;
        var parties = Path.GetRelativePath(racine, fichier).Split(Path.DirectorySeparatorChar);
        return parties.Length > 1 ? $"{nom} › {parties[0]}" : nom;
    }

    /// <summary>Ce qui manque de place pour tout faire revenir ; nul si ça tient.</summary>
    internal static string? Refus(long octets, long? libre) => libre is { } l && octets + Marge > l
        ? $"Il faudrait {FormatTaille.Texte(octets)}, et le disque n'a que {FormatTaille.Texte(l)} de libres. Fais-en revenir moins à la fois : une fois copiés, tu peux les libérer de nouveau." : null;

    /// <summary>
    /// Lire un de ces fichiers jusqu'au bout suffit : Windows demande alors son contenu au programme qui le garde. Rien n'est
    /// modifié ni déplacé, et un fichier que l'on n'a pas pu lire reste comme il était.
    /// </summary>
    public static BilanEnLigne FaireRevenir(IReadOnlyList<FichierEnLigne> choisis, IProgress<AvanceEnLigne>? avance, CancellationToken jeton)
    {
        long total = choisis.Sum(f => f.Taille), octets = 0;
        foreach (var disque in choisis.GroupBy(f => Path.GetPathRoot(f.Chemin)!, StringComparer.OrdinalIgnoreCase))
            if (Refus(disque.Sum(f => f.Taille), Volumes.Libre(disque.Key)) is { } refus)
                return new(0, choisis.Count, 0, refus);
        int revenus = 0, faits = 0;
        var tampon = new byte[1 << 20];
        foreach (var f in choisis)
        {
            if (jeton.IsCancellationRequested)
                return new(revenus, choisis.Count - revenus, octets, "Arrêté à ta demande.");
            try
            {
                using (var flux = new FileStream(f.Chemin, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan))
                {
                    int lus;
                    while (!jeton.IsCancellationRequested && (lus = flux.Read(tampon)) > 0)
                    {
                        octets += lus;
                        avance?.Report(new(faits, choisis.Count, octets, total));
                    }
                }
                if (!CopieSauvegarde.EstEnLigne(new FileInfo(f.Chemin)))
                    revenus++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Suivi.NoterErreur("en ligne", e);
                if (Panne(e.HResult) is { } panne)
                    return new(revenus, choisis.Count - revenus, octets, panne);
            }
            faits++;
            avance?.Report(new(faits, choisis.Count, octets, total));
        }
        return new(revenus, choisis.Count - revenus, octets);
    }

    /// <summary>Ces erreurs-là se répéteraient à chaque fichier : autant le dire tout de suite.</summary>
    internal static string? Panne(int code) => unchecked((uint)code) switch
    {
        0x8007016A => "Le programme qui garde ces fichiers en ligne n'est pas lancé. Ouvre OneDrive (ou celui que tu emploies), connecte-toi, puis recommence.",  // ERROR_CLOUD_FILE_PROVIDER_NOT_RUNNING
        0x80070184 => "Pas d'Internet, ou le service en ligne ne répond pas. Recommence plus tard.",  // ERROR_CLOUD_FILE_NETWORK_UNAVAILABLE
        0x80070070 => "Le disque est plein.",  // ERROR_DISK_FULL
        _ => null,
    };
}
