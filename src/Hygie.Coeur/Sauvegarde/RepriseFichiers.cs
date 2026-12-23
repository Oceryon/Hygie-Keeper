using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Sauvegarde;

/// <param name="Source">Le dossier copié, sur le disque de sauvegarde.</param>
/// <param name="Cible">Où ses fichiers iront sur ce PC.</param>
public sealed record DossierARendre(string Source, string Cible)
{
    public string Nom => Path.GetFileName(Source);
}

public sealed record PlanReprise(IReadOnlyList<(string Source, string Cible, long Taille)> Fichiers, int DejaLa, string? Refus)
{
    public long Octets => Fichiers.Sum(f => f.Taille);
}

public sealed record BilanReprise(int Rendus, long Octets, IReadOnlyList<string> Refuses, string? Arret)
{
    public string Texte => $"{Mots.Nombre(Rendus, "fichier rendu", "fichiers rendus")} ({FormatTaille.Texte(Octets)})."
        + (Refuses.Count == 0 ? "" : $" {Mots.Nombre(Refuses.Count, "refusé")} : {string.Join(", ", Refuses.Take(3).Select(Path.GetFileName))}{(Refuses.Count > 3 ? "…" : "")}. Recommencer ne reprend que ceux-là.")
        + (Arret is null ? "" : $" Arrêté : {Arret}");
}

/// <summary>Rend une sauvegarde entière à un PC, neuf ou non. Un fichier déjà là n'est jamais remplacé : recommencer reprend où l'on s'était arrêté.</summary>
public static class RepriseFichiers
{
    private const long Marge = 2L << 30;

    /// <summary>
    /// Chaque dossier copié et sa place ici. Un carnet trafiqué pourrait désigner C:\Windows : hors du dossier personnel et
    /// d'un autre disque que celui de Windows, les fichiers vont dans « Documents\Repris de … ».
    /// </summary>
    public static IReadOnlyList<DossierARendre> Dossiers(SauvegardeTrouvee sauvegarde) =>
        sauvegarde.Racine is not { } racine || !Directory.Exists(racine) ? []
        : new DirectoryInfo(racine).GetDirectories()
            .Where(d => !d.Name.Equals(CopieSauvegarde.DossierVersions, StringComparison.OrdinalIgnoreCase) && (d.Attributes & FileAttributes.ReparsePoint) == 0)
            .Select(d => new DossierARendre(d.FullName, Place(sauvegarde, d.Name))).ToList();

    private static string Place(SauvegardeTrouvee sauvegarde, string nom)
    {
        var ecrit = sauvegarde.Carnet?.Dossiers.FirstOrDefault(d => d.Nom.Equals(nom, StringComparison.OrdinalIgnoreCase))?.Chemin;
        var voulu = ecrit is null ? ReperesDossiers.ParNom(nom) : ReperesDossiers.Lire(ecrit);
        return voulu is not null && EstAccepte(voulu) ? voulu
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), $"Repris de {sauvegarde.Machine}", nom);
    }

    internal static bool EstAccepte(string dossier)
    {
        var profil = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (Chemins.EstDans(dossier, profil))
            // Les programmes y rangent leurs réglages, et Windows ce qu'il lance au démarrage.
            return !Chemins.EstDans(dossier, Path.Combine(profil, "AppData"));
        if (ReperesDossiers.ParNom(Path.GetFileName(dossier)) is { } connu && Chemins.Egaux(connu, dossier))
            return true;
        var lecteur = Path.GetPathRoot(dossier) ?? "";
        return lecteur is [_, ':', '\\'] && Directory.Exists(lecteur) && !Chemins.Egaux(lecteur, Path.GetPathRoot(Environment.SystemDirectory)!);
    }

    public static PlanReprise Preparer(IEnumerable<DossierARendre> dossiers, CancellationToken jeton)
    {
        var fichiers = new List<(string, string, long)>();
        int dejaLa = 0;
        foreach (var d in dossiers)
        {
            var debut = Chemins.Prefixe(d.Source);
            foreach (var f in ExplorateurFichiers.Fichiers(new DirectoryInfo(d.Source), "*", true, jeton))
                if (f.Name.EndsWith(DossierTenu.Partiel, StringComparison.OrdinalIgnoreCase))
                    continue;
                else if (Path.Combine(d.Cible, f.FullName[debut.Length..]) is var cible && File.Exists(cible))
                    dejaLa++;
                else
                    fichiers.Add((f.FullName, cible, f.Length));
        }
        // Chaque disque de destination doit pouvoir tout recevoir.
        foreach (var g in fichiers.GroupBy(f => Path.GetPathRoot(f.Item2) ?? "", StringComparer.OrdinalIgnoreCase))
            if (g.Sum(f => f.Item3) is var besoin && Volumes.Libre(g.Key) is { } libre && besoin + Marge > libre)
                return new(fichiers, dejaLa, $"Il faudrait {FormatTaille.Texte(besoin)} sur {g.Key[..2]}, qui n'a que {FormatTaille.Texte(libre)} de libres.");
        return new(fichiers, dejaLa, null);
    }

    public static BilanReprise Executer(PlanReprise plan, IProgress<AvanceSauvegarde>? avance, CancellationToken jeton)
    {
        int rendus = 0, faits = 0;
        long octets = 0, total = plan.Octets;
        var refuses = new List<string>();
        using var tenus = new DossiersTenus();
        foreach (var (source, cible, taille) in plan.Fichiers)
        {
            if (jeton.IsCancellationRequested)
                return Bilan("à ta demande. Recommencer reprend où l'on en était.");
            var dossier = Path.GetDirectoryName(cible)!;
            var provisoire = Path.Combine(dossier, $".{Guid.NewGuid():N}{DossierTenu.Partiel}");
            try
            {
                tenus.Tenir(dossier);
                using var lue = DossierTenu.Lire(source);
                File.Copy(source, provisoire);
                File.Move(provisoire, cible, overwrite: false);
                rendus++;
                octets += taille;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (File.Exists(provisoire))
                    ExplorateurFichiers.SupprimerFichier(provisoire);
                if (!File.Exists(source))
                    return Bilan("le disque de sauvegarde n'est plus là.");
                // Apparu entre-temps : il est là, c'est ce qu'on voulait.
                if (!File.Exists(cible))
                    refuses.Add(cible);
            }
            avance?.Report(new(++faits, plan.Fichiers.Count, octets, total));
        }
        return Bilan(null);

        BilanReprise Bilan(string? arret)
        {
            Suivi.Noter("sauvegarde", $"reprise : {rendus} rendus, {octets} octets, {refuses.Count} refusés{(arret is null ? "" : ", arrêtée")}");
            return new(rendus, octets, refuses, arret);
        }
    }
}
