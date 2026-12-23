using Microsoft.Win32;
using Hygie.Coeur.Demarrage;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Registre;

/// <summary>Racines du registre, injectées pour que les tests travaillent dans une clé jetable.</summary>
public sealed record SourcesRegistre(RegistryKey Utilisateur, RegistryKey Machine)
{
    public static SourcesRegistre Systeme() =>
        new(Registry.CurrentUser, RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64));
}

public sealed record FamilleRegistre(string Id, string Nom, string Description, bool CocheeParDefaut = true);

/// <summary>
/// Une entrée qui pointe vers rien. <paramref name="Valeur"/> nul : toute la clé est à retirer ; sinon
/// seulement cette valeur (chaîne vide pour la valeur par défaut).
/// </summary>
/// <param name="Morceau">Pour une liste séparée par des points-virgules, comme le PATH : seul ce morceau part, la valeur reste.</param>
public sealed record EntreeRegistre(FamilleRegistre Famille, RegistryKey Racine, string SousCle, string? Valeur, string Cible, bool NecessiteAdmin, string? Morceau = null)
{
    public string Emplacement => Valeur switch
    {
        _ when Morceau is not null => $@"{Racine.Name}\{SousCle} → {Valeur} : {Morceau}",
        null => $@"{Racine.Name}\{SousCle}",
        "" => $@"{Racine.Name}\{SousCle} (par défaut)",
        _ => $@"{Racine.Name}\{SousCle} → {Valeur}",
    };
}

public sealed record BilanRegistre(int Retirees, int Laissees, IReadOnlyList<string> Sauvegardes);

/// <summary>
/// Retire du registre ce qui pointe vers un fichier ou un programme vérifiablement absent, par familles
/// nommées. Le gain est l'ordre, pas la vitesse : Windows 11 ne ralentit pas à cause de ces entrées.
/// Jamais les classes COM ni les bibliothèques de types, jamais HKLM\SYSTEM. Tout est exporté en .reg
/// avant suppression et se restaure depuis la page Historique.
/// </summary>
public sealed class NettoyageRegistre(SourcesRegistre sources)
{
    public static readonly FamilleRegistre CheminsApplications = new("app-paths", "Chemins d'applications",
        "Noms courts de la boîte Exécuter (App Paths) vers un programme disparu.");
    public static readonly FamilleRegistre OuvrirAvec = new("ouvrir-avec", "Programmes « Ouvrir avec » disparus",
        "Applications proposées pour ouvrir un fichier, mais dont l'exécutable n'existe plus.");
    public static readonly FamilleRegistre Extensions = new("extensions", "Extensions sans programme",
        "Extensions de fichiers associées à un type qui n'existe plus. Décochée : un logiciel réinstallé peut recréer ce type et retrouver son association.",
        CocheeParDefaut: false);
    public static readonly FamilleRegistre NomsMemorises = new("muicache", "Noms de programmes mémorisés",
        "Cache des noms affichés (MUICache) pour des programmes disparus.");
    public static readonly FamilleRegistre ProgrammesRecents = new("recents", "Programmes récents et compatibilité",
        "Utilisation et réglages de compatibilité mémorisés pour des programmes disparus.");
    public static readonly FamilleRegistre DossiersDuPath = new("path", "Dossiers disparus du PATH",
        "Dossiers où ton compte cherche des commandes, mais qui n'existent plus : souvent ceux d'une version qu'une mise à jour a remplacée. Seul le PATH de ton compte est touché.");

    public static IReadOnlyList<FamilleRegistre> Familles { get; } = [CheminsApplications, OuvrirAvec, Extensions, NomsMemorises, ProgrammesRecents, DossiersDuPath];

    private const string Environnement = "Environment";

    /// <summary>
    /// Dossiers que leur outil met dans le PATH avant de les créer, au premier usage : les retirer casserait la
    /// première commande installée ensuite.
    /// </summary>
    private static readonly string[] CreesALaDemande = [@"\.dotnet\tools", @"\AppData\Roaming\npm"];

    private const string Classes = @"Software\Classes";
    private const string AppPaths = @"Software\Microsoft\Windows\CurrentVersion\App Paths";
    private const string AppPaths32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths";
    private const string MuiCache = Classes + @"\Local Settings\Software\Microsoft\Windows\Shell\MuiCache";

    private static readonly string[] ListesParChemin =
    [
        @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Compatibility Assistant\Store",
        @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers",
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\FeatureUsage\AppSwitched",
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\FeatureUsage\ShowJumpView",
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\FeatureUsage\AppBadgeUpdated",
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\FeatureUsage\AppLaunch",
    ];

    /// <summary>Ce que la page Registre coche d'elle-même, avec les droits qu'on a.</summary>
    public IReadOnlyList<EntreeRegistre> Proposees(bool estAdmin, CancellationToken jeton = default) =>
        Analyser(jeton).Where(e => e.Famille.CocheeParDefaut && (estAdmin || !e.NecessiteAdmin)).ToList();

    public IReadOnlyList<EntreeRegistre> Analyser(CancellationToken jeton = default)
    {
        var entrees = new List<EntreeRegistre>();
        foreach (var (racine, chemin, admin) in new[] { (sources.Utilisateur, AppPaths, false), (sources.Machine, AppPaths, true), (sources.Machine, AppPaths32, true) })
            ParSousCle(racine, chemin, jeton, (nom, cle) =>
            {
                if (cle.GetValue("") is string cible && CibleAbsente(Guillemets(cible)))
                    entrees.Add(new(CheminsApplications, racine, $@"{chemin}\{nom}", null, Guillemets(cible), admin));
            });

        foreach (var (racine, admin) in new[] { (sources.Utilisateur, false), (sources.Machine, true) })
        {
            ParSousCle(racine, Classes + @"\Applications", jeton, (nom, cle) =>
            {
                var cibles = Commandes(cle).ToList();
                if (cibles.Count > 0 && cibles.All(CibleAbsente))
                    entrees.Add(new(OuvrirAvec, racine, $@"{Classes}\Applications\{nom}", null, cibles[0], admin));
            });
            ParSousCle(racine, Classes, jeton, (nom, cle) =>
            {
                if (nom[0] != '.' || cle.GetValue("") is not string type || type.Length == 0 || TypeExiste(type))
                    return;
                // Une clé qui porte autre chose (type MIME, gestionnaires d'aperçu) ne perd que son association.
                bool seule = cle.SubKeyCount == 0 && cle.ValueCount == 1;
                entrees.Add(new(Extensions, racine, $@"{Classes}\{nom}", seule ? null : "", $"type « {type} » inexistant", admin));
            });
        }

        ParValeur(sources.Utilisateur, MuiCache, jeton, nom =>
        {
            foreach (var suffixe in new[] { ".FriendlyAppName", ".ApplicationCompany" })
                if (nom.EndsWith(suffixe, StringComparison.OrdinalIgnoreCase) && CibleAbsente(nom[..^suffixe.Length]))
                    entrees.Add(new(NomsMemorises, sources.Utilisateur, MuiCache, nom, nom[..^suffixe.Length], false));
        });
        foreach (var liste in ListesParChemin)
            ParValeur(sources.Utilisateur, liste, jeton, nom =>
            {
                if (CibleAbsente(nom))
                    entrees.Add(new(ProgrammesRecents, sources.Utilisateur, liste, nom, nom, false));
            });
        entrees.AddRange(DossiersDisparus(sources.Utilisateur));
        return entrees;
    }

    /// <summary>
    /// Le PATH de ce compte, lu sans développer les variables : un morceau se retire tel qu'il est écrit. Celui de la
    /// machine vit sous HKLM\SYSTEM, où ce nettoyage ne va jamais.
    /// </summary>
    internal static IEnumerable<EntreeRegistre> DossiersDisparus(RegistryKey utilisateur)
    {
        using var cle = Ouvrir(utilisateur, Environnement);
        if (cle?.GetValue("Path", null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not string path)
            yield break;
        // Un même dossier écrit deux fois, avec et sans barre finale, ne fait qu'une ligne : le retrait emporte les deux.
        foreach (var morceau in path.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).DistinctBy(Normal, StringComparer.OrdinalIgnoreCase))
        {
            var dossier = Path.TrimEndingDirectorySeparator(Environment.ExpandEnvironmentVariables(morceau));
            if (!CreesALaDemande.Any(d => dossier.EndsWith(d, StringComparison.OrdinalIgnoreCase)) && CibleAbsente(dossier))
                yield return new(DossiersDuPath, utilisateur, Environnement, "Path", dossier, false, morceau);
        }
    }

    /// <summary>Le PATH sans ce dossier, écrit comme avant : variables non développées, autres morceaux intacts, vides compris.</summary>
    internal static string SansMorceau(string liste, string morceau) =>
        string.Join(';', liste.Split(';').Where(m => !Normal(m).Equals(Normal(morceau), StringComparison.OrdinalIgnoreCase)));

    private static string Normal(string morceau) => Path.TrimEndingDirectorySeparator(morceau.Trim());

    /// <summary>Exporte, puis retire. Une entrée refusée par Windows est laissée et comptée.</summary>
    public static BilanRegistre Retirer(IEnumerable<EntreeRegistre> entrees, JournalNettoyage? journal = null)
    {
        var liste = entrees.ToList();
        var sauvegardes = new List<string>();
        foreach (var groupe in liste.GroupBy(e => e.NecessiteAdmin))
            sauvegardes.Add(Sauvegardes.Exporter(groupe.Select(e => (e.Racine, e.SousCle, e.Valeur)),
                groupe.Key ? "registre-machine" : "registre-utilisateur"));

        int retirees = 0;
        bool environnement = false;
        foreach (var e in liste)
        {
            bool fait = false;
            try
            {
                if (e.Morceau is not null)
                {
                    using var cle = e.Racine.OpenSubKey(e.SousCle, writable: true);
                    if (cle?.GetValue(e.Valeur, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string texte)
                    {
                        // Un PATH écrit en REG_SZ garde son genre : le changer ferait développer ses variables autrement.
                        cle.SetValue(e.Valeur, SansMorceau(texte, e.Morceau), cle.GetValueKind(e.Valeur!));
                        environnement = true;
                    }
                }
                else if (e.Valeur is null)
                    e.Racine.DeleteSubKeyTree(e.SousCle, throwOnMissingSubKey: false);
                else
                {
                    using var cle = e.Racine.OpenSubKey(e.SousCle, writable: true);
                    cle?.DeleteValue(e.Valeur, throwOnMissingValue: false);
                }
                fait = true;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException) { }
            if (fait)
                retirees++;
            journal?.Ecrire($"{(fait ? "supprimé" : "ignoré")}\t0\t{e.Emplacement}");
        }
        // Les programmes ouverts ensuite, l'Explorateur compris, relisent alors le PATH.
        if (environnement)
            Environnements.Annoncer();
        return new BilanRegistre(retirees, liste.Count - retirees, sauvegardes);
    }

    /// <summary>
    /// Retire les noms que Windows a mémorisés pour des programmes de ce dossier. Pour les traces d'Hygie elle-même :
    /// elles ne sont à personne d'autre, donc ni question ni sauvegarde.
    /// </summary>
    public static int Oublier(string dossier, RegistryKey? utilisateur = null)
    {
        var debut = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dossier)) + @"\";
        int oubliees = 0;
        foreach (var liste in ListesParChemin.Prepend(MuiCache))
            using (var cle = (utilisateur ?? Registry.CurrentUser).OpenSubKey(liste, writable: true))
                foreach (var nom in cle?.GetValueNames() ?? [])
                    if (nom.StartsWith(debut, StringComparison.OrdinalIgnoreCase))
                    {
                        cle!.DeleteValue(nom, throwOnMissingValue: false);
                        oubliees++;
                    }
        return oubliees;
    }

    /// <summary>
    /// Vrai seulement si l'absence est certaine : chemin complet, sur un disque fixe présent (pas une clé
    /// USB débranchée ni un lecteur réseau), dans un dossier que l'on a le droit de lire. Jamais
    /// pour un chemin du dossier de Windows.
    /// </summary>
    internal static bool CibleAbsente(string chemin)
    {
        chemin = Environment.ExpandEnvironmentVariables(chemin).Trim();
        if (chemin.Length < 4 || !char.IsAsciiLetter(chemin[0]) || chemin[1] != ':' || chemin[2] != '\\'
            || chemin.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || chemin.IndexOfAny(['*', '?', '%', '"']) >= 0)
            return false;
        try
        {
            if (File.Exists(chemin) || Directory.Exists(chemin))
                return false;
            // Ce qui vise le dossier de Windows est l'affaire de Windows : le 15/12/2026, le registre du poste
            // déclarait un composant de SystemApps pas encore installé, laissé là par une mise à jour.
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + @"\";
            if (chemin.StartsWith(windows, StringComparison.OrdinalIgnoreCase))
                return false;
            var lecteur = new DriveInfo(chemin[..1]);
            if (lecteur.DriveType != DriveType.Fixed || !lecteur.IsReady)
                return false;

            var parent = Path.GetDirectoryName(chemin);
            while (parent is not null && !Directory.Exists(parent))
                parent = Path.GetDirectoryName(parent);
            if (parent is null)
                return false;
            // Un dossier interdit de lecture (WindowsApps, profil d'un autre compte) fait croire à une absence.
            using var contenu = Directory.EnumerateFileSystemEntries(parent).GetEnumerator();
            contenu.MoveNext();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            return false;
        }
    }

    private bool TypeExiste(string type)
    {
        foreach (var racine in new[] { sources.Utilisateur, sources.Machine })
            try
            {
                using var cle = racine.OpenSubKey($@"{Classes}\{type}");
                if (cle is not null)
                    return true;
            }
            // Une clé fermée à ce compte est là quand même.
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return true; }
        return false;
    }

    /// <summary>Exécutables des commandes shell\verbe\command. Une commande illisible rend un nom vide, jamais « absent ».</summary>
    private static IEnumerable<string> Commandes(RegistryKey application)
    {
        using var shell = Ouvrir(application, "shell");
        foreach (var verbe in shell?.GetSubKeyNames() ?? [])
            if (Commande(shell!, verbe) is { } commande)
                yield return commande;
    }

    private static string? Commande(RegistryKey shell, string verbe)
    {
        try
        {
            using var commande = shell.OpenSubKey(verbe + @"\command");
            return commande is null ? null : commande.GetValue("") is string texte ? Guillemets(LigneCommande.Executable(texte) ?? "") : "";
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return ""; }
    }

    private static string Guillemets(string chemin) => Environment.ExpandEnvironmentVariables(chemin).Trim().Trim('"');

    private static void ParSousCle(RegistryKey racine, string chemin, CancellationToken jeton, Action<string, RegistryKey> action)
    {
        using var parent = Ouvrir(racine, chemin);
        foreach (var nom in parent?.GetSubKeyNames() ?? [])
        {
            jeton.ThrowIfCancellationRequested();
            using var cle = Ouvrir(parent!, nom);
            if (cle is not null && nom.Length > 0)
                action(nom, cle);
        }
    }

    private static void ParValeur(RegistryKey racine, string chemin, CancellationToken jeton, Action<string> action)
    {
        using var cle = Ouvrir(racine, chemin);
        foreach (var nom in cle?.GetValueNames() ?? [])
        {
            jeton.ThrowIfCancellationRequested();
            action(nom);
        }
    }

    private static RegistryKey? Ouvrir(RegistryKey racine, string chemin)
    {
        try { return racine.OpenSubKey(chemin); }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return null; }
    }
}
