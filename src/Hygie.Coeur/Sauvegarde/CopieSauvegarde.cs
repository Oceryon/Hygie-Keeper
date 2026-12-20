using System.Globalization;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Sauvegarde;

public enum NatureCopie { Nouveau, Modifie, Disparu }

/// <param name="Source">Nulle pour un fichier qui n'est plus sur le PC.</param>
/// <param name="Relatif">Chemin sous la racine de la sauvegarde, dossier sauvegardé compris.</param>
public sealed record OperationCopie(NatureCopie Nature, string? Source, string Relatif, long Taille);

/// <summary>Ce qu'un passage fera. <paramref name="Ecartes"/> : les dossiers laissés tels quels, avec la raison.</summary>
public sealed record PlanSauvegarde(string Racine, IReadOnlyList<OperationCopie> Operations, IReadOnlyList<string> Ecartes, int Fichiers)
{
    public long ACopier => Operations.Where(o => o.Nature != NatureCopie.Disparu).Sum(o => o.Taille);
}

public sealed record AvanceSauvegarde(int Faites, int Total, long Octets, long OctetsTotal);

public sealed record BilanSauvegarde(int Nouveaux, int Modifies, int Archives, int Laisses, long Octets, IReadOnlyList<string> Ecartes, string? Arret = null)
{
    public bool Complet => Arret is null && Laisses == 0 && Ecartes.Count == 0;

    public string Texte => Arret is not null ? $"Arrêtée : {Arret}"
        : (Nouveaux + Modifies + Archives == 0 ? "Rien de changé depuis la dernière fois."
            : string.Join(", ", new[]
            {
                Nouveaux == 0 ? null : Mots.Nombre(Nouveaux, "fichier ajouté", "fichiers ajoutés"),
                Modifies == 0 ? null : Mots.Nombre(Modifies, "modifié", "modifiés"),
                Archives == 0 ? null : Mots.Nombre(Archives, "effacé du PC mis de côté", "effacés du PC mis de côté"),
            }.OfType<string>()) + $" ({FormatTaille.Texte(Octets)} copiés).")
        + (Laisses == 0 ? "" : $" {Mots.Nombre(Laisses, "fichier ouvert ou refusé", "fichiers ouverts ou refusés")}, repris la prochaine fois.")
        + (Ecartes.Count == 0 ? "" : $" Pas touché : {string.Join(" ; ", Ecartes)}.");
}

/// <summary>
/// Sauvegarde dans un seul sens, du PC vers l'autre disque. Rien n'est jamais supprimé sur le PC. Sur le disque de
/// sauvegarde, rien n'est perdu non plus : la version qu'un fichier modifié remplace, et le fichier effacé du PC, partent
/// dans « Anciennes versions », rangés par date, et n'en sont retirés qu'après le délai choisi. Une synchronisation dans
/// les deux sens recopierait l'effacement d'un fichier par erreur, ou par un rançongiciel, sur la sauvegarde elle-même.
/// </summary>
public static class CopieSauvegarde
{
    public const string DossierVersions = "Anciennes versions";
    private const string Partiel = ".hygie-partiel";
    private const string LisezMoi = "Lisez-moi Hygie.txt";

    /// <summary>FAT32 et exFAT notent l'heure à deux secondes près.</summary>
    private static readonly TimeSpan Ecart = TimeSpan.FromSeconds(2);

    /// <summary>Le nom de chaque dossier dans la sauvegarde : le sien, suivi d'un numéro si deux portent le même.</summary>
    public static IReadOnlyList<(string Source, string Nom)> Noms(IReadOnlyList<string> dossiers)
    {
        var pris = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DossierVersions };
        return dossiers.Select(d =>
        {
            var nom = Path.GetFileName(Path.TrimEndingDirectorySeparator(d));
            if (nom.Length == 0)
                nom = $"Lecteur {d[0]}";
            var choisi = nom;
            for (int i = 2; !pris.Add(choisi); i++)
                choisi = $"{nom} ({i})";
            return (d, choisi);
        }).ToList();
    }

    /// <summary>Le dossier de sauvegarde dans l'un des dossiers sauvegardés, ou l'inverse, copierait sans fin.</summary>
    public static string? Refus(IReadOnlyList<string> dossiers, string racine) =>
        dossiers.FirstOrDefault(d => Chemins.EstDans(racine, d) || Chemins.EstDans(d, racine)) is { } d ? $"La sauvegarde ne peut pas aller dans {d}, qu'elle copie." : null;

    public static PlanSauvegarde Preparer(IReadOnlyList<string> dossiers, string racine, CancellationToken jeton)
    {
        if (Refus(dossiers, racine) is { } refus)
            throw new InvalidOperationException(refus);
        var operations = new List<OperationCopie>();
        var ecartes = new List<string>();
        int fichiers = 0;
        foreach (var (source, nom) in Noms(dossiers))
        {
            var cible = Path.Combine(racine, nom);
            var copie = Lister(cible, jeton, sauvegarde: true);
            var ici = Directory.Exists(source) ? Lister(source, jeton, sauvegarde: false) : null;
            // Un dossier renommé, ou un disque débranché, ne veut pas dire que tout a été effacé.
            if (ici is null || ici.Count == 0 && copie.Count > 0)
            {
                ecartes.Add(ici is null ? $"{source} est introuvable" : $"{source} est vide alors que sa copie ne l'est pas");
                continue;
            }
            fichiers += ici.Count;
            foreach (var (relatif, f) in ici)
                if (!copie.TryGetValue(relatif, out var c))
                    operations.Add(new(NatureCopie.Nouveau, f.FullName, Path.Combine(nom, relatif), f.Length));
                else if (c.Length != f.Length || (c.LastWriteTimeUtc - f.LastWriteTimeUtc).Duration() > Ecart)
                    operations.Add(new(NatureCopie.Modifie, f.FullName, Path.Combine(nom, relatif), f.Length));
            foreach (var (relatif, c) in copie)
                if (!ici.ContainsKey(relatif))
                    operations.Add(new(NatureCopie.Disparu, null, Path.Combine(nom, relatif), c.Length));
        }
        return new(racine, operations, ecartes, fichiers);
    }

    /// <summary>Les fichiers d'un dossier, par chemin relatif. Ni les fichiers en nuage (OneDrive), ni ceux que Windows cache pour lui.</summary>
    private static Dictionary<string, FileInfo> Lister(string dossier, CancellationToken jeton, bool sauvegarde)
    {
        var fichiers = new Dictionary<string, FileInfo>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(dossier))
            return fichiers;
        var prefixe = Chemins.Prefixe(Path.GetFullPath(dossier));
        foreach (var f in ExplorateurFichiers.Fichiers(new DirectoryInfo(dossier), "*", true, jeton, d => (d.Attributes & FileAttributes.System) != 0))
        {
            if (f.Name.EndsWith(Partiel, StringComparison.OrdinalIgnoreCase))
            {
                // Laissé par un passage coupé net : jamais une vraie copie.
                if (sauvegarde)
                    ExplorateurFichiers.SupprimerFichier(f.FullName);
                continue;
            }
            if (!sauvegarde && EstAEcarter(f))
                continue;
            fichiers[f.FullName[prefixe.Length..]] = f;
        }
        return fichiers;
    }

    /// <summary>Fichier gardé en ligne (OneDrive et semblables) : le lire le téléchargerait.</summary>
    private const FileAttributes EnNuage = (FileAttributes)0x400000;

    /// <summary>Les fichiers de travail de Windows et d'Office, qui ne valent rien hors de leur dossier.</summary>
    internal static bool EstAEcarter(FileInfo f) =>
        (f.Attributes & (FileAttributes.Offline | EnNuage)) != 0 ||
        (f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == (FileAttributes.Hidden | FileAttributes.System)
        || f.Name.StartsWith("~$", StringComparison.Ordinal) || f.Extension.Equals(".tmp", StringComparison.OrdinalIgnoreCase)
        || f.Name.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase) || f.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase);

    /// <summary>Après cinquante échecs de suite, on regarde si le disque est encore là.</summary>
    private const int EchecsAvantVerification = 50;

    /// <summary>Marge laissée libre sur le disque de sauvegarde.</summary>
    private const long Marge = 256L << 20;

    public static BilanSauvegarde Executer(PlanSauvegarde plan, DateTime maintenant, int joursVersions, IProgress<AvanceSauvegarde>? avance, CancellationToken jeton)
    {
        var racine = plan.Racine;
        Directory.CreateDirectory(racine);
        long libre = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(racine))!).AvailableFreeSpace;
        if (plan.ACopier + Marge > libre)
            return new(0, 0, 0, 0, 0, plan.Ecartes, $"il faudrait {FormatTaille.Texte(plan.ACopier)}, et le disque n'a que {FormatTaille.Texte(libre)} de libres.");
        var versions = Path.Combine(racine, DossierVersions, maintenant.ToString("yyyy-MM-dd HH'h'mm", CultureInfo.InvariantCulture));
        int nouveaux = 0, modifies = 0, archives = 0, laisses = 0, faites = 0, echecs = 0;
        long octets = 0, total = plan.ACopier;
        // Les copies d'abord : un passage interrompu aura au moins sauvé ce qui est neuf.
        foreach (var o in plan.Operations.OrderBy(o => o.Nature == NatureCopie.Disparu))
        {
            if (jeton.IsCancellationRequested)
                return Bilan("arrêtée à ta demande ; le reste sera fait au prochain passage.");
            var cible = Path.Combine(racine, o.Relatif);
            bool reussi = o.Nature switch
            {
                NatureCopie.Disparu => Archiver(cible, versions, o.Relatif),
                NatureCopie.Modifie => Archiver(cible, versions, o.Relatif) && Copier(o.Source!, cible),
                _ => Copier(o.Source!, cible),
            };
            faites++;
            if (reussi)
            {
                echecs = 0;
                _ = o.Nature switch { NatureCopie.Nouveau => nouveaux++, NatureCopie.Modifie => modifies++, _ => archives++ };
                if (o.Nature != NatureCopie.Disparu)
                    octets += o.Taille;
            }
            else
            {
                laisses++;
                if (++echecs >= EchecsAvantVerification && !Directory.Exists(racine))
                    return Bilan("le disque de sauvegarde n'est plus là.");
            }
            avance?.Report(new(faites, plan.Operations.Count, octets, total));
        }
        int purgees = Purger(Path.Combine(racine, DossierVersions), maintenant, joursVersions);
        Suivi.Noter("sauvegarde", $"{nouveaux} nouveaux, {modifies} modifiés, {archives} mis de côté, {laisses} laissés, {octets} octets ; {purgees} anciennes versions retirées");
        EcrireLisezMoi(racine, maintenant, joursVersions);
        return Bilan(null);

        BilanSauvegarde Bilan(string? arret) => new(nouveaux, modifies, archives, laisses, octets, plan.Ecartes, arret);
    }

    /// <summary>Copie sous un nom provisoire, puis remplace d'un coup : une copie coupée au milieu ne passe jamais pour la bonne.</summary>
    private static bool Copier(string source, string cible)
    {
        var provisoire = cible + Partiel;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cible)!);
            File.Copy(source, provisoire, overwrite: true);
            File.Move(provisoire, cible, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ExplorateurFichiers.SupprimerFichier(provisoire);
            return false;
        }
    }

    /// <summary>Range l'exemplaire de la sauvegarde dans les anciennes versions ; vrai aussi s'il n'y en avait pas.</summary>
    private static bool Archiver(string cible, string versions, string relatif)
    {
        if (!File.Exists(cible))
            return true;
        try
        {
            var rangee = Path.Combine(versions, relatif);
            Directory.CreateDirectory(Path.GetDirectoryName(rangee)!);
            File.Move(cible, rangee, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Retire les passages plus vieux que le délai, et eux seuls : un dossier au nom inattendu reste.</summary>
    internal static int Purger(string versions, DateTime maintenant, int jours)
    {
        if (!Directory.Exists(versions))
            return 0;
        int retires = 0;
        foreach (var d in Directory.EnumerateDirectories(versions))
            if (DateTime.TryParseExact(Path.GetFileName(d), "yyyy-MM-dd HH'h'mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) && maintenant - date > TimeSpan.FromDays(jours))
                try
                {
                    Directory.Delete(d, recursive: true);
                    retires++;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return retires;
    }

    private static void EcrireLisezMoi(string racine, DateTime maintenant, int jours)
    {
        try
        {
            File.WriteAllText(Path.Combine(racine, LisezMoi),
                $"Sauvegarde du PC {Environment.MachineName} par Hygie Keeper. Dernier passage : {maintenant:dd/MM/yyyy à HH:mm}.\r\n\r\n"
                + "Chaque dossier est une copie ordinaire : pour récupérer un fichier, copie-le simplement vers le PC.\r\n"
                + $"« {DossierVersions} » garde, par date de passage, ce qui a été modifié ou effacé sur le PC, pendant {jours} jours.\r\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Ce que dit l'Accueil. Rien tant qu'aucune sauvegarde n'est choisie : l'idée en est dans les Suggestions.</summary>
    public static IReadOnlyList<PointVerifie> Point(ReglageSauvegarde? reglage, DateTime maintenant)
    {
        if (reglage is not { EstChoisie: true })
            return [];
        if (!reglage.Active)
            return [new("Sauvegarde", "En pause.", Optimisation.Niveau.Information, Page)];
        if (reglage.Derniere is not { } d)
            return [new("Sauvegarde", $"Pas encore faite : branche {reglage.Description}.", Optimisation.Niveau.Information, Page)];
        var age = maintenant - d;
        var quand = d.Date == maintenant.Date ? $"aujourd'hui à {d:HH:mm}" : $"le {d:dd/MM à HH:mm}";
        return age > TimeSpan.FromDays(14) ? [new("Sauvegarde", $"Dernière {quand}, il y a {age.Days} jours. Branche {reglage.Description}.", Optimisation.Niveau.Alerte, Page)]
            : age > TimeSpan.FromHours(reglage.Heures * 2 + 12) ? [new("Sauvegarde", $"Dernière {quand}. Branche {reglage.Description}.", Optimisation.Niveau.Information, Page)]
            : [new("Sauvegarde", $"Dernière {quand}.", Optimisation.Niveau.Bon, Page)];
    }

    public const string Page = "Sauvegarde";
}
