using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Sauvegarde;

/// <summary>Un exemplaire d'un fichier sur le disque de sauvegarde.</summary>
/// <param name="Modifie">Date du contenu, celle que le fichier portait sur le PC.</param>
/// <param name="Remplacee">Quand elle a été mise de côté ; nulle pour la copie courante.</param>
public sealed record VersionSauvee(string Chemin, DateTime Modifie, long Taille, DateTime? Remplacee);

/// <param name="Relatif">Chemin sous la racine de la sauvegarde, dossier sauvegardé compris.</param>
/// <param name="Cible">Où il était sur le PC ; nul si son dossier n'est plus dans les réglages.</param>
/// <param name="Versions">De la plus récente à la plus ancienne ; jamais vide.</param>
public sealed record FichierSauve(string Relatif, string? Cible, IReadOnlyList<VersionSauvee> Versions, bool SurLePc)
{
    public string Nom => Path.GetFileName(Relatif);

    /// <summary>La dernière fois que la sauvegarde a vu ce fichier bouger.</summary>
    public DateTime Dernier => Versions.Max(v => v.Remplacee ?? v.Modifie);
}

public sealed record TrouvailleSauvegarde(IReadOnlyList<FichierSauve> Fichiers, int Total);

/// <summary>
/// Retrouve un fichier dans la sauvegarde, avec toutes ses versions, et le rend au PC. Rien n'est jamais écrasé : si le
/// fichier est encore là, la version rendue se pose à côté, avec sa date dans son nom.
/// </summary>
public static class RetrouverSauvegarde
{
    public const int Maximum = 200;

    /// <param name="cherche">Mots du nom ou du dossier ; vide, seulement ce qui a été modifié ou effacé du PC.</param>
    public static TrouvailleSauvegarde Chercher(string racine, IReadOnlyList<string> dossiers, string cherche, CancellationToken jeton)
    {
        var trouves = new Dictionary<string, List<VersionSauvee>>(StringComparer.OrdinalIgnoreCase);
        var versions = Path.Combine(racine, CopieSauvegarde.DossierVersions);
        bool tout = cherche.Trim().Length > 0;
        if (Directory.Exists(versions))
            foreach (var d in new DirectoryInfo(versions).GetDirectories())
                if (CopieSauvegarde.Passage(d.Name) is { } date)
                    Ajouter(d, date);
        if (Directory.Exists(racine))
            foreach (var d in new DirectoryInfo(racine).GetDirectories().Where(d => !d.Name.Equals(CopieSauvegarde.DossierVersions, StringComparison.OrdinalIgnoreCase)))
                if (tout)
                    Ajouter(d, null, d.Name);
        // Sans recherche, la copie courante n'est lue que pour les fichiers qui ont déjà une ancienne version.
        if (!tout)
            foreach (var (relatif, liste) in trouves)
                if (new FileInfo(Path.Combine(racine, relatif)) is { Exists: true } f)
                    liste.Add(new(f.FullName, f.LastWriteTime, f.Length, null));

        var fichiers = trouves.Select(t =>
        {
            var cible = Cible(t.Key, dossiers);
            return new FichierSauve(t.Key, cible, t.Value.OrderBy(v => v.Remplacee is null ? 0 : 1).ThenByDescending(v => v.Remplacee).ToList(), cible is not null && File.Exists(cible));
        }).OrderBy(f => f.SurLePc).ThenByDescending(f => f.Dernier).ThenBy(f => f.Relatif, StringComparer.CurrentCultureIgnoreCase).ToList();
        return new(fichiers.Take(Maximum).ToList(), fichiers.Count);

        void Ajouter(DirectoryInfo depart, DateTime? passage, string prefixe = "")
        {
            var debut = Chemins.Prefixe(depart.FullName);
            foreach (var f in ExplorateurFichiers.Fichiers(depart, "*", true, jeton))
            {
                var relatif = Path.Combine(prefixe, f.FullName[debut.Length..]);
                if (f.Name.EndsWith(DossierTenu.Partiel, StringComparison.OrdinalIgnoreCase) || !RechercheTexte.Contient(relatif, cherche))
                    continue;
                if (!trouves.TryGetValue(relatif, out var liste))
                    trouves[relatif] = liste = [];
                liste.Add(new(f.FullName, f.LastWriteTime, f.Length, passage));
            }
        }
    }

    /// <summary>Le chemin que ce fichier avait sur le PC ; nul si son dossier n'est plus sauvegardé.</summary>
    internal static string? Cible(string relatif, IReadOnlyList<string> dossiers)
    {
        int fin = relatif.IndexOf(Path.DirectorySeparatorChar);
        if (fin <= 0)
            return null;
        var (source, _) = CopieSauvegarde.Noms(dossiers).FirstOrDefault(n => n.Nom.Equals(relatif[..fin], StringComparison.OrdinalIgnoreCase));
        return source is null ? null : Path.Combine(source, relatif[(fin + 1)..]);
    }

    /// <summary>Rend cette version au PC et dit où elle a été posée. N'écrase rien.</summary>
    /// <param name="fige">La copie est dans un instantané de Windows, que rien ne peut changer.</param>
    /// <exception cref="IOException">Disque plein, disque de sauvegarde débranché, dossier qui mène ailleurs.</exception>
    public static string Rendre(VersionSauvee version, string cible, bool fige = false)
    {
        var dossier = Path.GetDirectoryName(Path.GetFullPath(cible)) ?? throw new IOException($"{cible} n'est pas un fichier.");
        using var tenu = DossierTenu.Creer(dossier);
        using var lue = fige ? null : DossierTenu.Lire(version.Chemin);
        // Sous un nom provisoire d'abord : une copie coupée au milieu ne doit pas passer pour le fichier retrouvé.
        var provisoire = Path.Combine(dossier, $".{Guid.NewGuid():N}{DossierTenu.Partiel}");
        try
        {
            File.Copy(version.Chemin, provisoire);
            foreach (var libre in Places(cible, version.Modifie))
                try
                {
                    File.Move(provisoire, libre, overwrite: false);
                    Suivi.Noter("sauvegarde", "un fichier rendu au PC");
                    return libre;
                }
                catch (IOException) when (File.Exists(libre) || Directory.Exists(libre)) { }
            throw new IOException($"Aucun nom libre à côté de {cible}.");
        }
        finally
        {
            if (File.Exists(provisoire))
                ExplorateurFichiers.SupprimerFichier(provisoire);
        }
    }

    /// <summary>Sa place d'origine, puis à côté : « photo (version du 21-12-2026 10h00).jpg », puis avec un numéro.</summary>
    private static IEnumerable<string> Places(string cible, DateTime date)
    {
        yield return cible;
        var debut = Path.Combine(Path.GetDirectoryName(cible)!, $"{Path.GetFileNameWithoutExtension(cible)} (version du {date:dd-MM-yyyy HH'h'mm}");
        var fin = ")" + Path.GetExtension(cible);
        yield return debut + fin;
        for (int i = 2; i < 100; i++)
            yield return $"{debut}, {i}{fin}";
    }
}
