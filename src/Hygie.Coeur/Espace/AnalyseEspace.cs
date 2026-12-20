using System.Security.Cryptography;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Espace;

public sealed record PoidsDossier(string Chemin, long Taille, int Fichiers);

public sealed record GrosFichier(string Chemin, long Taille, DateTime Modification);

public sealed record ResultatEspace(string Racine, long Total, int Fichiers, IReadOnlyList<PoidsDossier> Dossiers, IReadOnlyList<GrosFichier> GrosFichiers,
    IReadOnlyList<PoidsType> Types);

public sealed record GroupeDoublons(long Taille, string Empreinte, IReadOnlyList<string> Chemins)
{
    /// <summary>Place gagnée en ne gardant qu'un exemplaire.</summary>
    public long Gaspille => Taille * (Chemins.Count - 1);
}

/// <summary>
/// Où va la place. Une seule passe sur l'arborescence (sans traverser jonctions ni fichiers en nuage) :
/// chaque fichier est compté dans le sous-dossier direct de la racine qui le contient, et les plus gros
/// sont gardés au fil de l'eau.
/// </summary>
public static class AnalyseEspace
{
    public static ResultatEspace Analyser(string racine, int nombreGrosFichiers, IProgress<int>? progression, CancellationToken jeton)
    {
        var dossierRacine = new DirectoryInfo(racine);
        var parEnfant = new Dictionary<string, (long Taille, int Fichiers)>(StringComparer.OrdinalIgnoreCase);
        var parExtension = new Dictionary<string, (long Taille, int Fichiers)>(StringComparer.OrdinalIgnoreCase);
        var plusGros = new PriorityQueue<GrosFichier, long>();
        long total = 0;
        int compte = 0;
        var prefixe = Chemins.Prefixe(dossierRacine.FullName);

        foreach (var fichier in ExplorateurFichiers.Fichiers(dossierRacine, "*", true, jeton))
        {
            long taille;
            DateTime modification;
            try
            {
                taille = fichier.Length;
                modification = fichier.LastWriteTime;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }

            total += taille;
            if (++compte % 2000 == 0)
                progression?.Report(compte);

            var enfant = Enfant(prefixe, fichier.FullName);
            var (t, n) = parEnfant.GetValueOrDefault(enfant);
            parEnfant[enfant] = (t + taille, n + 1);
            var (te, ne) = parExtension.GetValueOrDefault(fichier.Extension);
            parExtension[fichier.Extension] = (te + taille, ne + 1);

            if (plusGros.Count < nombreGrosFichiers)
                plusGros.Enqueue(new GrosFichier(fichier.FullName, taille, modification), taille);
            else if (plusGros.TryPeek(out _, out var plusPetit) && taille > plusPetit)
                plusGros.EnqueueDequeue(new GrosFichier(fichier.FullName, taille, modification), taille);
        }

        var dossiers = parEnfant
            .Select(p => new PoidsDossier(p.Key.Length == 0 ? prefixe + "(fichiers à la racine)" : p.Key, p.Value.Taille, p.Value.Fichiers))
            .OrderByDescending(d => d.Taille)
            .ToList();
        var gros = new List<GrosFichier>();
        while (plusGros.Count > 0)
            gros.Add(plusGros.Dequeue());
        gros.Reverse();
        return new ResultatEspace(dossierRacine.FullName, total, compte, dossiers, gros, TypesFichiers.Regrouper(parExtension));
    }

    /// <summary>Sous-dossier direct de la racine qui contient ce fichier ; vide s'il est à la racine même.</summary>
    internal static string Enfant(string prefixe, string fichier)
    {
        int separateur = fichier.StartsWith(prefixe, StringComparison.OrdinalIgnoreCase) ? fichier.IndexOf(Path.DirectorySeparatorChar, prefixe.Length) : -1;
        return separateur < 0 ? "" : fichier[..separateur];
    }

    /// <summary>
    /// Fichiers identiques : regroupés par taille, puis par empreinte des 64 premiers Ko, puis par
    /// SHA-256 complet. Seuls les fichiers d'au moins <paramref name="tailleMinimale"/> octets comptent.
    /// Plusieurs noms d'un même contenu (liens physiques) n'en font qu'un : en retirer un ne libère rien.
    /// Windows, les programmes et leurs données ne sont pas regardés : voir <see cref="PerimetrePersonnel"/>.
    /// </summary>
    public static IReadOnlyList<GroupeDoublons> ChercherDoublons(string racine, long tailleMinimale, IProgress<int>? progression, CancellationToken jeton) =>
        ChercherDoublons(racine, tailleMinimale, PerimetrePersonnel.DuPc(racine), progression, jeton);

    internal static IReadOnlyList<GroupeDoublons> ChercherDoublons(string racine, long tailleMinimale, PerimetrePersonnel perimetre, IProgress<int>? progression, CancellationToken jeton)
    {
        if (perimetre.EcarteRacine(racine))
            return [];
        var parTaille = new Dictionary<long, List<string>>();
        int compte = 0;
        foreach (var fichier in ExplorateurFichiers.Fichiers(new DirectoryInfo(racine), "*", true, jeton, perimetre.Ecarte))
        {
            long taille;
            try { taille = fichier.Length; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            if (taille < tailleMinimale)
                continue;
            if (!parTaille.TryGetValue(taille, out var liste))
                parTaille[taille] = liste = [];
            liste.Add(fichier.FullName);
            if (++compte % 2000 == 0)
                progression?.Report(compte);
        }

        var groupes = new List<GroupeDoublons>();
        foreach (var (taille, candidats) in parTaille.Where(p => p.Value.Count > 1))
        {
            var distincts = candidats.DistinctBy(c => IdentiteFichier.Lire(c) is { Noms: > 1 } i ? $"{i.Volume}:{i.Numero}" : c);
            foreach (var parDebut in Regrouper(distincts, c => Empreinte(c, 64 * 1024, jeton)))
                foreach (var parComplet in Regrouper(parDebut, c => Empreinte(c, long.MaxValue, jeton)))
                    groupes.Add(new GroupeDoublons(taille, Empreinte(parComplet[0], long.MaxValue, jeton)!, OrdreExemplaires.Ranger(parComplet)));
        }
        return groupes.OrderByDescending(g => g.Gaspille).ToList();
    }

    private static IEnumerable<List<string>> Regrouper(IEnumerable<string> chemins, Func<string, string?> cle) =>
        chemins.Select(c => (Chemin: c, Cle: cle(c)))
            .Where(x => x.Cle is not null)
            .GroupBy(x => x.Cle)
            .Where(g => g.Count() > 1)
            .Select(g => g.Select(x => x.Chemin).ToList());

    private static string? Empreinte(string chemin, long limite, CancellationToken jeton)
    {
        jeton.ThrowIfCancellationRequested();
        try
        {
            using var flux = new FileStream(chemin, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16, FileOptions.SequentialScan);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var tampon = new byte[1 << 16];
            long lus = 0;
            int n;
            while (lus < limite && (n = flux.Read(tampon, 0, (int)Math.Min(tampon.Length, limite - lus))) > 0)
            {
                sha.AppendData(tampon, 0, n);
                lus += n;
            }
            return Convert.ToHexString(sha.GetHashAndReset());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
