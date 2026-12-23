using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Sauvegarde;

/// <param name="Compares">Relues octet par octet contre l'original, encore identique sur le PC par sa date et sa taille.</param>
/// <param name="Illisibles">Copies que le disque n'a pas su rendre.</param>
/// <param name="Differents">Même date, même taille, contenu différent.</param>
public sealed record BilanControle(int Lus, int Compares, long Octets, IReadOnlyList<string> Illisibles, IReadOnlyList<string> Differents)
{
    public bool Bon => Illisibles.Count == 0 && Differents.Count == 0;

    public string Texte => Lus == 0 ? "Rien à relire : la sauvegarde est vide."
        : $"{Mots.Nombre(Lus, "copie relue", "copies relues")} au hasard ({FormatTaille.Texte(Octets)}), dont {Compares} {Mots.Accorder(Compares, "comparée", "comparées")} à l'original"
        + (Bon ? " : tout est bon."
            : "."
            + (Illisibles.Count == 0 ? "" : $" Illisibles : {Citer(Illisibles)}. Le disque de sauvegarde fatigue peut-être : fais une seconde copie ailleurs.")
            + (Differents.Count == 0 ? "" : $" Différentes de l'original malgré la même date : {Citer(Differents)}. L'un des deux est abîmé, ou un logiciel modifie ce fichier sans changer sa date : ouvre les deux avant de choisir."));

    private static string Citer(IReadOnlyList<string> noms) => string.Join(", ", noms.Take(5)) + (noms.Count > 5 ? $" et {noms.Count - 5} de plus" : "");
}

/// <summary>
/// Une sauvegarde qu'on ne relit jamais n'est qu'un espoir : un disque peut perdre des données sans le dire. On relit des
/// copies au hasard, en entier, et on les compare à l'original quand il n'a pas changé. Rien n'est modifié.
/// </summary>
public static class ControleSauvegarde
{
    public const int Maximum = 500;

    public static BilanControle Relire(string racine, IReadOnlyList<string> dossiers, long octetsMaximum, Random hasard, IProgress<AvanceSauvegarde>? avance, CancellationToken jeton)
    {
        var copies = new List<(FileInfo Fichier, string Relatif)>();
        var debut = Chemins.Prefixe(Path.GetFullPath(racine));
        if (Directory.Exists(racine))
            foreach (var d in new DirectoryInfo(racine).GetDirectories().Where(d => !d.Name.Equals(CopieSauvegarde.DossierVersions, StringComparison.OrdinalIgnoreCase)))
                foreach (var f in ExplorateurFichiers.Fichiers(d, "*", true, jeton))
                    if (!f.Name.EndsWith(DossierTenu.Partiel, StringComparison.OrdinalIgnoreCase))
                        copies.Add((f, f.FullName[debut.Length..]));

        var choisies = new List<(FileInfo Fichier, string Relatif)>();
        long prevus = 0;
        foreach (var c in copies.OrderBy(_ => hasard.Next()))
        {
            // Une vidéo énorme ne doit pas prendre toute la place, mais une sauvegarde d'un seul gros fichier se relit quand même.
            if (choisies.Count > 0 && prevus + c.Fichier.Length > octetsMaximum)
                continue;
            choisies.Add(c);
            prevus += c.Fichier.Length;
            if (choisies.Count == Maximum)
                break;
        }

        int lus = 0, compares = 0;
        long octets = 0;
        List<string> illisibles = [], differents = [];
        foreach (var (copie, relatif) in choisies)
        {
            jeton.ThrowIfCancellationRequested();
            var original = Original(copie, RetrouverSauvegarde.Cible(relatif, dossiers));
            try
            {
                using var a = Ouvrir(copie.FullName);
                using var b = original is null ? null : OuvrirOriginal(original);
                bool pareil = Lire(a, b, jeton);
                lus++;
                octets += copie.Length;
                if (b is not null)
                {
                    compares++;
                    // Relu après coup : modifié pendant la comparaison, il n'est pas abîmé.
                    if (!pareil && Original(copie, original) is not null)
                        differents.Add(relatif);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Débranché en route : ce n'est pas une copie illisible.
                if (!Directory.Exists(racine))
                    throw new IOException("le disque de sauvegarde n'est plus là.", e);
                if (File.Exists(copie.FullName))
                {
                    lus++;
                    illisibles.Add(relatif);
                }
            }
            avance?.Report(new(lus, choisies.Count, octets, prevus));
        }
        var bilan = new BilanControle(lus, compares, octets, illisibles, differents);
        Suivi.Noter("sauvegarde", $"contrôle : {lus} copies relues, {compares} comparées, {octets} octets, {illisibles.Count} illisibles, {differents.Count} différentes");
        return bilan;
    }

    /// <summary>L'original, s'il est là et n'a pas changé depuis la copie ; un fichier en ligne ne se télécharge pas pour ça.</summary>
    private static string? Original(FileInfo copie, string? chemin)
    {
        if (chemin is null)
            return null;
        try
        {
            var f = new FileInfo(chemin);
            return f.Exists && f.Length == copie.Length && (f.LastWriteTimeUtc - copie.LastWriteTimeUtc).Duration() <= CopieSauvegarde.Ecart && !CopieSauvegarde.EstEnLigne(f) ? chemin : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static FileStream Ouvrir(string chemin) => new(chemin, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);

    /// <summary>Un original pris par un autre programme ne dit rien de la copie.</summary>
    private static FileStream? OuvrirOriginal(string chemin)
    {
        try { return Ouvrir(chemin); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Lit la copie jusqu'au bout ; faux si l'original, quand il est donné, n'a pas les mêmes octets.</summary>
    private static bool Lire(FileStream copie, FileStream? original, CancellationToken jeton)
    {
        byte[] a = new byte[1 << 20], b = original is null ? [] : new byte[1 << 20];
        bool pareil = true;
        while (copie.ReadAtLeast(a, a.Length, throwOnEndOfStream: false) is > 0 and var n)
        {
            jeton.ThrowIfCancellationRequested();
            if (original is null || !pareil)
                continue;
            try { pareil = original.ReadAtLeast(b.AsSpan(0, n), n, throwOnEndOfStream: false) == n && a.AsSpan(0, n).SequenceEqual(b.AsSpan(0, n)); }
            // C'est l'original que Windows ne rend plus : la copie, elle, se lit.
            catch (IOException) { original = null; }
        }
        return pareil;
    }
}
