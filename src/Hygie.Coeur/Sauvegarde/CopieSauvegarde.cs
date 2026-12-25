using System.Globalization;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Sauvegarde;

public enum NatureCopie { Nouveau, Modifie, Disparu }

/// <param name="Source">Nulle pour un fichier qui n'est plus sur le PC.</param>
/// <param name="Relatif">Chemin sous la racine de la sauvegarde, dossier sauvegardé compris.</param>
public sealed record OperationCopie(NatureCopie Nature, string? Source, string Relatif, long Taille);

/// <summary>Ce qu'un passage fera. <paramref name="Ecartes"/> : les dossiers laissés tels quels, avec la raison.</summary>
/// <param name="Dehors">Ce que la copie ne contiendra pas, en une phrase ; vide si elle contient tout.</param>
public sealed record PlanSauvegarde(string Racine, IReadOnlyList<OperationCopie> Operations, IReadOnlyList<string> Ecartes, int Fichiers, string Dehors = "")
{
    /// <summary>Chaque dossier copié et son nom dans la sauvegarde.</summary>
    public IReadOnlyList<(string Source, string Nom)> Dossiers { get; init; } = [];

    /// <summary>Un grand changement à faire confirmer ; nul le plus souvent.</summary>
    public Doute? Doute { get; init; }

    /// <summary>Ce qui a été mis en attente par <see cref="Retenir"/>.</summary>
    public int Retenues { get; private init; }

    /// <summary>Le même plan, sans ce que le doute porte : le neuf se copie, le reste attend.</summary>
    public PlanSauvegarde Retenir() => Doute is not { } d ? this : this with { Operations = Operations.Where(o => !d.Retenues.Contains(o)).ToList(), Retenues = d.Retenues.Count };

    /// <summary>Aucun dossier n'a pu être lu : rien copier n'est alors pas une sauvegarde.</summary>
    public bool RienDeLu => Ecartes.Count > 0 && Fichiers == 0 && Operations.Count == 0;

    public long ACopier => Operations.Where(o => o.Nature != NatureCopie.Disparu).Sum(o => o.Taille);
}

public sealed record AvanceSauvegarde(int Faites, int Total, long Octets, long OctetsTotal);

public sealed record BilanSauvegarde(int Nouveaux, int Modifies, int Archives, int Laisses, long Octets, IReadOnlyList<string> Ecartes, string? Arret = null, string Dehors = "", Doute? Doute = null)
{
    public bool Complet => Arret is null && Laisses == 0 && Ecartes.Count == 0 && Doute is null;

    public string Texte => Arret is not null ? $"Arrêtée : {Arret}" + PasTouche
        : (Nouveaux + Modifies + Archives == 0 ? (Doute is not null ? "Rien de neuf à copier." : Laisses == 0 ? "Rien de changé depuis la dernière fois." : "Rien n'a pu être copié.")
            : string.Join(", ", new[]
            {
                Nouveaux == 0 ? null : Mots.Nombre(Nouveaux, "fichier ajouté", "fichiers ajoutés"),
                Modifies == 0 ? null : Mots.Nombre(Modifies, "modifié", "modifiés"),
                Archives == 0 ? null : Mots.Nombre(Archives, "effacé du PC mis de côté", "effacés du PC mis de côté"),
            }.OfType<string>()) + $" ({FormatTaille.Texte(Octets)} copiés).")
        + (Laisses == 0 ? "" : $" {Mots.Nombre(Laisses, "fichier ouvert ou refusé", "fichiers ouverts ou refusés")}, repris la prochaine fois.")
        + PasTouche
        + (Doute is null ? "" : $" En attente de ta réponse : {Doute.Texte}")
        + (Dehors.Length == 0 ? "" : $" {Dehors}");

    private string PasTouche => Ecartes.Count == 0 ? "" : $" Pas touché : {string.Join(" ; ", Ecartes)}.";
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

    /// <summary>Un dossier qu'Hygie tient dans la sauvegarde : aucun dossier du PC ne porte ce nom, il ne se compare ni ne se rend.</summary>
    internal static bool EstAHygie(string nom) => nom.Equals(DossierVersions, StringComparison.OrdinalIgnoreCase) || nom.Equals(Favoris.Dossier, StringComparison.OrdinalIgnoreCase);
    private const string Partiel = DossierTenu.Partiel;
    internal const string FormatPassage = "yyyy-MM-dd HH'h'mm";
    internal const string LisezMoi = "Lisez-moi Hygie.txt";

    /// <summary>FAT32 et exFAT notent l'heure à deux secondes près.</summary>
    internal static readonly TimeSpan Ecart = TimeSpan.FromSeconds(2);

    /// <summary>Le nom de chaque dossier dans la sauvegarde : le sien, suivi d'un numéro si deux portent le même.</summary>
    public static IReadOnlyList<(string Source, string Nom)> Noms(IReadOnlyList<string> dossiers)
    {
        var pris = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DossierVersions, Favoris.Dossier };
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
        int fichiers = 0, enLigne = 0, liens = 0, illisibles = 0;
        var connus = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var presents = new HashSet<(string, long)>();
        foreach (var (source, nom) in Noms(dossiers))
        {
            var cible = Path.Combine(racine, nom);
            var copie = ListerCopie(cible, jeton);
            // Un dossier renommé, ou un disque débranché, ne veut pas dire que tout a été effacé.
            if (!Directory.Exists(source))
            {
                ecartes.Add($"{source} est introuvable");
                continue;
            }
            var lu = Inventaire.Lire(source, jeton);
            if (lu.Refus is not null || lu.Fichiers.Count == 0 && lu.EnLigne.Count == 0 && copie.Count > 0)
            {
                ecartes.Add(lu.Refus ?? $"{source} est vide alors que sa copie ne l'est pas");
                continue;
            }
            var ici = lu.Fichiers;
            connus[nom] = copie.Count;
            presents.UnionWith(ici.Values.Select(f => GrandChangement.Cle(f.Name, f.Length)));
            fichiers += ici.Count;
            enLigne += lu.EnLigne.Count;
            liens += lu.Liens;
            illisibles += lu.Illisibles;
            foreach (var (relatif, f) in ici)
                if (!copie.TryGetValue(relatif, out var c))
                    operations.Add(new(NatureCopie.Nouveau, f.FullName, Path.Combine(nom, relatif), f.Length));
                else if (c.Length != f.Length || (c.LastWriteTimeUtc - f.LastWriteTimeUtc).Duration() > Ecart)
                    operations.Add(new(NatureCopie.Modifie, f.FullName, Path.Combine(nom, relatif), f.Length));
            foreach (var (relatif, c) in copie)
                if (!ici.ContainsKey(relatif) && !lu.Garde(relatif))
                    operations.Add(new(NatureCopie.Disparu, null, Path.Combine(nom, relatif), c.Length));
        }
        var dehors = new[]
        {
            enLigne == 0 ? null : Mots.Nombre(enLigne, "fichier gardé en ligne", "fichiers gardés en ligne"),
            liens == 0 ? null : Mots.Nombre(liens, "lien vers un autre dossier", "liens vers d'autres dossiers"),
            illisibles == 0 ? null : Mots.Nombre(illisibles, "sous-dossier que Windows ne laisse pas lire", "sous-dossiers que Windows ne laisse pas lire"),
        }.OfType<string>().ToList();
        return new(racine, operations, ecartes, fichiers, dehors.Count == 0 ? "" : $"Pas dans la copie : {string.Join(", ", dehors)}.") { Dossiers = Noms(dossiers), Doute = GrandChangement.Juger(operations, connus, presents) };
    }

    /// <summary>
    /// Ce qu'un dossier du PC contient, et ce qu'on n'en sait pas. Un fichier que la sauvegarde connaît et qu'on ne voit
    /// plus n'est effacé que si l'on a bien regardé là où il était : sinon, libérer la place d'un fichier OneDrive, ou
    /// perdre l'accès à un sous-dossier, ferait partir sa seule copie dans les anciennes versions, puis à la poubelle.
    /// </summary>
    private sealed class Inventaire
    {
        private static readonly EnumerationOptions Tout = new() { AttributesToSkip = 0, IgnoreInaccessible = false };

        private readonly HashSet<string> _presents = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _fermes = [];

        /// <summary>À copier, par chemin relatif.</summary>
        public Dictionary<string, FileInfo> Fichiers { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Gardés en ligne : ici, il n'y a que leur nom.</summary>
        public List<FileInfo> EnLigne { get; } = [];

        public int Liens { get; private set; }
        public int Illisibles { get; private set; }

        /// <summary>Pourquoi le dossier entier est laissé ; nul s'il a été lu.</summary>
        public string? Refus { get; private set; }

        /// <summary>Vrai si le PC a encore ce fichier sans qu'il soit à copier, ou s'il était dans un dossier qu'on n'a pas pu ouvrir.</summary>
        public bool Garde(string relatif) => _presents.Contains(relatif) || _fermes.Any(f => relatif.StartsWith(f, StringComparison.OrdinalIgnoreCase));

        public static Inventaire Lire(string dossier, CancellationToken jeton)
        {
            var lu = new Inventaire();
            var racine = new DirectoryInfo(Path.GetFullPath(dossier));
            if (EstUnLien(racine))
            {
                lu.Refus = $"{dossier} est un lien : choisis le dossier où il mène";
                return lu;
            }
            var prefixe = Chemins.Prefixe(racine.FullName);
            var aVisiter = new Stack<DirectoryInfo>([racine]);
            while (aVisiter.TryPop(out var visite))
            {
                jeton.ThrowIfCancellationRequested();
                FileSystemInfo[] contenu;
                try { contenu = visite.GetFileSystemInfos("*", Tout); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    if (visite == racine)
                    {
                        lu.Refus = $"Windows ne laisse pas lire {dossier}";
                        return lu;
                    }
                    lu.Illisibles++;
                    lu._fermes.Add(Chemins.Prefixe(visite.FullName[prefixe.Length..]));
                    continue;
                }
                foreach (var element in contenu)
                    if (lu.Ranger(element, element.FullName[prefixe.Length..]) is { } sousDossier)
                        aVisiter.Push(sousDossier);
            }
            return lu;
        }

        /// <summary>Rend le sous-dossier s'il est à ouvrir.</summary>
        private DirectoryInfo? Ranger(FileSystemInfo element, string relatif)
        {
            bool reserve = EstReserve(element.Attributes), lien = EstUnLien(element);
            if (lien && !reserve)
                Liens++;
            if (element is DirectoryInfo dossier)
            {
                if (!lien && !reserve)
                    return dossier;
                _fermes.Add(Chemins.Prefixe(relatif));
            }
            else if (element is FileInfo fichier)
            {
                bool enLigne = EstEnLigne(fichier);
                if (enLigne)
                    EnLigne.Add(fichier);
                if (enLigne || lien || EstDeTravail(fichier) || fichier.Name.EndsWith(Partiel, StringComparison.OrdinalIgnoreCase))
                    _presents.Add(relatif);
                else
                    Fichiers[relatif] = fichier;
            }
            return null;
        }
    }

    /// <summary>Les fichiers de ces dossiers que la copie laisse, parce que leur contenu n'est pas sur le PC.</summary>
    internal static IEnumerable<FileInfo> GardesEnLigne(IEnumerable<string> dossiers, CancellationToken jeton) =>
        dossiers.Where(Directory.Exists).SelectMany(d => Inventaire.Lire(d, jeton).EnLigne);

    /// <summary>Les fichiers déjà copiés, par chemin relatif.</summary>
    private static Dictionary<string, FileInfo> ListerCopie(string dossier, CancellationToken jeton)
    {
        var fichiers = new Dictionary<string, FileInfo>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(dossier))
            return fichiers;
        var prefixe = Chemins.Prefixe(Path.GetFullPath(dossier));
        foreach (var f in ExplorateurFichiers.Fichiers(new DirectoryInfo(dossier), "*", true, jeton))
            // Laissé par un passage coupé net : jamais une vraie copie.
            if (f.Name.EndsWith(Partiel, StringComparison.OrdinalIgnoreCase))
                ExplorateurFichiers.SupprimerFichier(f.FullName);
            else
                fichiers[f.FullName[prefixe.Length..]] = f;
        return fichiers;
    }

    /// <summary>
    /// Jonction ou lien symbolique. OneDrive et la compression de Windows posent aussi une étiquette sur leurs fichiers,
    /// mais ceux-là sont bien ici : seul un vrai lien a une cible. Une cible illisible vaut un lien.
    /// </summary>
    internal static bool EstUnLien(FileSystemInfo element)
    {
        if ((element.Attributes & FileAttributes.ReparsePoint) == 0)
            return false;
        try { return element.LinkTarget is not null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    /// <summary>Caché et système à la fois : la Corbeille, les points de restauration. « Système » seul n'est que la marque d'un dossier à l'icône changée.</summary>
    private static bool EstReserve(FileAttributes attributs) => (attributs & (FileAttributes.Hidden | FileAttributes.System)) == (FileAttributes.Hidden | FileAttributes.System);

    /// <summary>Gardé en ligne (OneDrive et semblables) : le lire le téléchargerait.</summary>
    internal static bool EstEnLigne(FileInfo f)
    {
        const FileAttributes RappelALOuverture = (FileAttributes)0x40000, RappelALaLecture = (FileAttributes)0x400000;
        return (f.Attributes & (FileAttributes.Offline | RappelALOuverture | RappelALaLecture)) != 0;
    }

    /// <summary>Les fichiers de travail de Windows et d'Office, qui ne valent rien hors de leur dossier.</summary>
    private static bool EstDeTravail(FileInfo f) => EstReserve(f.Attributes)
        || f.Name.StartsWith("~$", StringComparison.Ordinal) || f.Extension.Equals(".tmp", StringComparison.OrdinalIgnoreCase)
        || f.Name.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase) || f.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase);

    /// <summary>Après cinquante échecs de suite, on regarde si le disque est encore là.</summary>
    private const int EchecsAvantVerification = 50;

    /// <summary>Marge laissée libre sur le disque de sauvegarde.</summary>
    private const long Marge = 256L << 20;

    public static BilanSauvegarde Executer(PlanSauvegarde plan, DateTime maintenant, int joursVersions, IProgress<AvanceSauvegarde>? avance, CancellationToken jeton)
    {
        var racine = plan.Racine;
        if (plan.RienDeLu)
            return new(0, 0, 0, 0, 0, plan.Ecartes, "aucun fichier n'a pu être lu.");
        using var tenus = new DossiersTenus();
        tenus.Tenir(racine);
        // Un partage qui ne dit pas sa place reçoit quand même : plein, il refusera les fichiers un à un.
        long libre = Volumes.Libre(racine) ?? long.MaxValue;
        if (plan.ACopier + Marge > libre)
            return new(0, 0, 0, 0, 0, plan.Ecartes, $"il faudrait {FormatTaille.Texte(plan.ACopier)}, et le disque n'a que {FormatTaille.Texte(libre)} de libres.");
        var versions = Path.Combine(racine, DossierVersions, maintenant.ToString(FormatPassage, CultureInfo.InvariantCulture));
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
                NatureCopie.Disparu => Archiver(tenus, cible, versions, o.Relatif),
                NatureCopie.Modifie => Copier(tenus, o.Source!, cible, () => Archiver(tenus, cible, versions, o.Relatif)),
                _ => Copier(tenus, o.Source!, cible),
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
        // Débranché pendant les dernières copies : rien ne dit alors ce qui a vraiment été écrit.
        if (laisses > 0 && !Directory.Exists(racine))
            return Bilan("le disque de sauvegarde n'est plus là.");
        tenus.Tenir(racine);
        // Tant que la réponse manque, une ancienne version est peut-être la dernière bonne.
        int purgees = plan.Retenues > 0 ? 0 : Purger(Path.Combine(racine, DossierVersions), maintenant, joursVersions);
        Suivi.Noter("sauvegarde", $"{nouveaux} nouveaux, {modifies} modifiés, {archives} mis de côté, {laisses} laissés, {plan.Retenues} en attente, {octets} octets ; {purgees} anciennes versions retirées");
        EcrireLisezMoi(racine, maintenant, joursVersions, plan.Dossiers);
        return Bilan(null);

        BilanSauvegarde Bilan(string? arret) => new(nouveaux, modifies, archives, laisses, octets, plan.Ecartes, arret, plan.Dehors, plan.Retenues > 0 ? plan.Doute : null);
    }

    /// <summary>Copie sous un nom provisoire, puis remplace d'un coup : une copie coupée au milieu ne passe jamais pour la bonne.</summary>
    /// <param name="ranger">Met de côté la version d'avant, une fois la nouvelle entière : un fichier ouvert, qu'on ne peut pas lire, garde ainsi sa copie.</param>
    private static bool Copier(DossiersTenus tenus, string source, string cible, Func<bool>? ranger = null)
    {
        var provisoire = cible + Partiel;
        try
        {
            tenus.Tenir(Path.GetDirectoryName(cible)!);
            using var lue = DossierTenu.Lire(source);
            ExplorateurFichiers.SupprimerFichier(provisoire);
            File.Copy(source, provisoire);
            if (ranger?.Invoke() == false)
            {
                ExplorateurFichiers.SupprimerFichier(provisoire);
                return false;
            }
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
    private static bool Archiver(DossiersTenus tenus, string cible, string versions, string relatif)
    {
        if (!File.Exists(cible))
            return true;
        try
        {
            var rangee = Path.Combine(versions, relatif);
            tenus.Tenir(Path.GetDirectoryName(cible)!);
            tenus.Tenir(Path.GetDirectoryName(rangee)!);
            File.Move(cible, rangee, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>La date d'un dossier des anciennes versions ; nulle si son nom n'en est pas une.</summary>
    internal static DateTime? Passage(string nom) =>
        DateTime.TryParseExact(nom, FormatPassage, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    /// <summary>Retire les passages plus vieux que le délai, et eux seuls : un dossier au nom inattendu reste.</summary>
    internal static int Purger(string versions, DateTime maintenant, int jours)
    {
        if (!Directory.Exists(versions))
            return 0;
        int retires = 0;
        foreach (var d in Directory.EnumerateDirectories(versions))
            if (Passage(Path.GetFileName(d)) is { } date && maintenant - date > TimeSpan.FromDays(jours) && ExplorateurFichiers.SupprimerDossier(d))
                retires++;
        return retires;
    }

    private static void EcrireLisezMoi(string racine, DateTime maintenant, int jours, IReadOnlyList<(string Source, string Nom)> dossiers)
    {
        try
        {
            DossierDonnees.Ecrire(Path.Combine(racine, LisezMoi),
                $"Sauvegarde du PC {Environment.MachineName} par Hygie Keeper. Dernier passage : {maintenant:dd/MM/yyyy à HH:mm}.\r\n\r\n"
                + "Pour récupérer un fichier : dans Hygie, page Sauvegarde, onglet « Retrouver ». Sans Hygie, copie-le simplement vers le PC : chaque dossier est une copie ordinaire.\r\n"
                + $"« {DossierVersions} » garde, par date de passage, ce qui a été modifié ou effacé sur le PC, pendant {jours} jours.\r\n"
                + $"« {Favoris.Dossier} », s'il y est, garde un fichier par navigateur : dans le navigateur, menu des favoris, « Importer », puis « Fichier HTML ».\r\n"
                // « saves » ne dit pas de quel jeu il vient, ni où le remettre.
                + (dossiers.Count == 0 ? "" : $"\r\nD'où vient chaque dossier :\r\n{string.Concat(dossiers.Select(d => $"- {d.Nom} : {d.Source}\r\n"))}"));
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
            return [new("Sauvegarde", $"Pas encore faite. {reglage.ARetablir}.", Optimisation.Niveau.Information, Page)];
        var age = maintenant - d;
        var quand = d.Date == maintenant.Date ? $"aujourd'hui à {d:HH:mm}" : $"le {d:dd/MM à HH:mm}";
        return age > TimeSpan.FromDays(14) ? [new("Sauvegarde", $"Dernière {quand}, il y a {age.Days} jours. {reglage.ARetablir}.", Optimisation.Niveau.Alerte, Page)]
            : age > TimeSpan.FromHours(reglage.Heures * 2 + 12) ? [new("Sauvegarde", $"Dernière {quand}. {reglage.ARetablir}.", Optimisation.Niveau.Information, Page)]
            : reglage.Attente.Length > 0 ? [new("Sauvegarde", $"Un grand changement attend ta réponse. {reglage.Attente}", Optimisation.Niveau.Alerte, Page)]
            : reglage.ControleMauvais ? [new("Sauvegarde", $"Dernière {quand}, mais le contrôle a trouvé des copies douteuses : la page dit lesquelles.", Optimisation.Niveau.Alerte, Page)]
            : reglage.Incomplete ? [new("Sauvegarde", $"Dernière {quand}, incomplète : la page dit ce qui manque.", Optimisation.Niveau.Information, Page)]
            : reglage.EssaiDu(maintenant) ? [new("Sauvegarde", $"Dernière {quand}. Aucun essai de restauration depuis un an : cinq minutes suffisent.", Optimisation.Niveau.Information, Page)]
            : [new("Sauvegarde", $"Dernière {quand}.", Optimisation.Niveau.Bon, Page)];
    }

    /// <summary>Le second endroit n'alarme jamais : la première copie est là.</summary>
    public static IReadOnlyList<PointVerifie> PointSecond(ReglageSauvegarde? reglage, DateTime maintenant) => Point(reglage, maintenant)
        .Select(p => p with { Sujet = "Seconde sauvegarde", Niveau = p.Niveau == Optimisation.Niveau.Alerte ? Optimisation.Niveau.Information : p.Niveau }).ToList();

    public const string Page = "Sauvegarde";
}
