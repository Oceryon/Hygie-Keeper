using System.Text.Json;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Espace;

/// <summary>
/// Déplace des fichiers dans des sous-dossiers de leur propre dossier, et note de quoi les remettre. Partagé par « Ranger »
/// et par les photos rangées par date : chacun a son carnet, et dit lui-même quels dossiers il accepte.
/// </summary>
internal sealed class CarnetDeRangement(string carnet, string sousDossier)
{
    private const int Gardes = 10;

    /// <param name="choisis">Chaque fichier, et le sous-dossier où il va.</param>
    /// <exception cref="IOException">Le carnet ne s'écrit pas : sans lui, rien ne se déferait.</exception>
    public BilanRangement Ranger(string dossier, IReadOnlyList<(string Chemin, string Sous)> choisis, DateTime maintenant, CancellationToken jeton = default)
    {
        // Écrit avant de rien déplacer : un disque plein doit se découvrir ici.
        var avant = Lire();
        Ecrire(avant);
        var faits = new List<Deplacement>();
        var laisses = new List<string>();
        using var tenus = new DossiersTenus();
        try
        {
            tenus.Tenir(dossier);
            foreach (var f in choisis)
            {
                if (jeton.IsCancellationRequested)
                    break;
                var (nom, sous) = (Path.GetFileName(f.Chemin), f.Sous);
                try
                {
                    tenus.Tenir(Path.Combine(dossier, sousDossier, sous));
                    var libre = Libre(Path.Combine(dossier, sousDossier, sous), nom);
                    File.Move(Path.Combine(dossier, nom), Path.Combine(dossier, sousDossier, sous, libre));
                    faits.Add(new(nom, Path.Combine(sous, libre)));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { laisses.Add(nom); }
                // Une coupure de courant en plein rangement ne doit pas faire perdre de quoi revenir en arrière.
                if (faits.Count % 25 == 24)
                    Ecrire([new(maintenant, dossier, faits), .. avant]);
            }
        }
        finally
        {
            if (faits.Count > 0)
                Ecrire([new(maintenant, dossier, faits), .. avant]);
        }
        Suivi.Noter("rangement", $"{faits.Count} rangés, {laisses.Count} laissés");
        return new(faits.Count, laisses);
    }

    /// <summary>Le dernier rangement qui peut encore se défaire, pour ce dossier ; nul s'il n'y en a pas.</summary>
    public RangementFait? Dernier(string dossier) => Lire().FirstOrDefault(r => Chemins.Egaux(r.Dossier, dossier));

    /// <summary>Remet chaque fichier où il était. Celui qui a bougé ou changé de nom depuis, ou dont la place est reprise, n'est pas touché.</summary>
    public BilanRangement Defaire(RangementFait rangement)
    {
        int faits = 0;
        var laisses = new List<string>();
        var aReprendre = new List<Deplacement>();
        var ranges = Path.Combine(rangement.Dossier, sousDossier);
        using (var tenus = new DossiersTenus())
        {
            tenus.Tenir(rangement.Dossier);
            foreach (var d in rangement.Deplacements.Where(EstDuDossier))
                try
                {
                    var source = Path.Combine(ranges, d.Nouveau);
                    if (!File.Exists(source))
                    {
                        laisses.Add(d.Ancien);
                        continue;
                    }
                    tenus.Tenir(Path.GetDirectoryName(source)!);
                    File.Move(source, Path.Combine(rangement.Dossier, d.Ancien));
                    faits++;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    laisses.Add(d.Ancien);
                    // Ouvert dans un programme : il suffira de le fermer et de recommencer.
                    if (!Path.Exists(Path.Combine(rangement.Dossier, d.Ancien)))
                        aReprendre.Add(d);
                }
        }
        foreach (var sous in rangement.Deplacements.Where(EstDuDossier).Select(d => Path.GetDirectoryName(d.Nouveau)!).SelectMany(d => new[] { d, Path.GetDirectoryName(d) ?? "" }).Append("").Distinct().Where(d => d.Length > 0 || sousDossier.Length > 0).OrderByDescending(d => d.Length))
            RetirerSiVide(Path.Combine(ranges, sous));
        var autres = Lire().Where(r => r.Date != rangement.Date || !Chemins.Egaux(r.Dossier, rangement.Dossier));
        Ecrire(aReprendre.Count > 0 ? [rangement with { Deplacements = aReprendre }, .. autres] : autres);
        Suivi.Noter("rangement", $"défait : {faits} remis, {laisses.Count} laissés");
        return new(faits, laisses);
    }

    private static void RetirerSiVide(string dossier)
    {
        if (Directory.Exists(dossier) && !Directory.EnumerateFileSystemEntries(dossier).Any())
            CheminReel.Supprimer(dossier, dossier: true);
    }

    private static string Libre(string dossier, string nom)
    {
        var essai = nom;
        for (int n = 2; Path.Exists(Path.Combine(dossier, essai)); n++)
            essai = $"{Path.GetFileNameWithoutExtension(nom)} ({n}){Path.GetExtension(nom)}";
        return essai;
    }

    private static bool EstDuDossier(Deplacement d) => d is { Ancien.Length: > 0, Nouveau.Length: > 0 } && Path.GetFileName(d.Ancien) == d.Ancien && Segments(d.Ancien) && Segments(d.Nouveau);

    // Un nom à deux points désignerait un flux caché d'un autre fichier, ou un autre lecteur.
    private static bool Segments(string chemin) => !chemin.Contains(':') && !chemin.Contains('/') && chemin.Split('\\').All(s => s.Length > 0 && s.Trim(' ', '.').Length > 0);

    private IReadOnlyList<RangementFait> Lire()
    {
        try
        {
            return File.Exists(carnet) && JsonSerializer.Deserialize<List<RangementFait?>>(File.ReadAllText(carnet)) is { } lus
                ? lus.Where(r => r is { Dossier: not null, Deplacements: not null }).Select(r => r! with { Deplacements = [.. r.Deplacements.Where(d => d is not null)] }).ToList() : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { Suivi.NoterErreur("rangement", e); return []; }
    }

    private void Ecrire(IEnumerable<RangementFait> rangements)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(carnet)!);
        DossierDonnees.Ecrire(carnet, JsonSerializer.Serialize(rangements.Take(Gardes)));
    }
}
