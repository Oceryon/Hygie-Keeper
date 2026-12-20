using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Management;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using Hygie.Coeur.Demarrage;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Pilotes;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;
using EnumerationOptions = System.IO.EnumerationOptions;

namespace Hygie.Coeur.Suggestions;

/// <summary>Résultat du dernier examen, gardé dans suggestions.json pour que l'accueil le montre sans rien relancer.</summary>
/// <param name="Notes">Ce qui n'a pas pu être examiné, et pourquoi.</param>
public sealed record ResultatExamen(DateTime Date, IReadOnlyList<Suggestion> Suggestions, IReadOnlyList<string> Notes);

/// <summary>Cherche sur ce PC ce qui mérite une décision. Lecture seule, à part ses propres relevés.</summary>
public static class Examen
{
    internal static readonly TimeSpan Anciennete = TimeSpan.FromDays(182);
    internal static readonly TimeSpan SansRedemarrage = TimeSpan.FromDays(14);
    internal const int BureauCharge = 15;
    internal const int DemarrageCharge = 12;
    internal const long TelechargementsMinimal = 200L << 20;

    /// <summary>En dessous, désinstaller ne rend rien de sensible ; et ces petits outils servent souvent par le menu contextuel, que Windows ne compte pas.</summary>
    internal const long ProgrammeMinimal = 100L << 20;

    internal const string Installateurs = "installateurs";
    internal const string VieuxTelechargements = "telechargements";
    internal const string RaccourcisCasses = "raccourcis";
    internal const string ProgrammesOublies = "programmes";
    internal const string AnciensPilotes = "anciens-pilotes";

    /// <summary>Au-delà, garder les vieilles versions d'un pilote coûte plus que cela ne protège.</summary>
    internal const long PilotesMinimal = 1L << 30;

    private static readonly SemaphoreSlim Verrou = new(1);

    private static readonly string[] ExtensionsInstallateur = [".exe", ".msi", ".msix", ".msixbundle", ".appx", ".appxbundle"];

    public static string Fichier { get; set; } = Path.Combine(Produit.Donnees, "suggestions.json");

    /// <summary>Nul tant qu'aucun examen n'a été fait, ou si son résultat ne se lit plus.</summary>
    public static ResultatExamen? Dernier()
    {
        try { return File.Exists(Fichier) ? JsonSerializer.Deserialize<ResultatExamen>(File.ReadAllText(Fichier)) : null; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>L'échec d'un constat n'arrête pas les autres : il devient une note.</summary>
    public static async Task<ResultatExamen> ExecuterAsync(CancellationToken jeton)
    {
        // L'Accueil en lance un par jour : il ne doit pas croiser celui de la page.
        await Verrou.WaitAsync(jeton);
        try { return await ToutExaminerAsync(jeton); }
        finally { Verrou.Release(); }
    }

    private static async Task<ResultatExamen> ToutExaminerAsync(CancellationToken jeton)
    {
        var maintenant = DateTime.Now;
        var notes = new List<string>();
        var examens = new (string Sujet, Func<IEnumerable<Suggestion>> Examiner)[]
        {
            ("Téléchargements", () => Telechargements(DossierTelechargements(), maintenant, Programmes().Select(p => p.Nom).ToList(), jeton)),
            ("Raccourcis", () => Raccourcis(LireRaccourcis(LieuxDesRaccourcis(), jeton))),
            ("Bureau", () => Bureau(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory))),
            ("Programmes", () => Inutilises(Programmes(), DernierUsage.Ouvertures(Registry.CurrentUser, RaccourcisWindows.Lister(jeton)), DernierUsage.JeuxSteam(Registry.CurrentUser), EnService(), maintenant)),
            ("Dossiers qui grossissent", () => Grossissements(maintenant, notes, jeton)),
            ("Redémarrage", () => Redemarrage(TimeSpan.FromMilliseconds(Environment.TickCount64), RedemarrageAttendu())),
            ("Démarrage", Demarrage),
            ("Nettoyage automatique", () => Automatisme(NettoyagePlanifie.Lire() is not null, AssistantDeStockageActif(Registry.CurrentUser))),
            ("Sauvegarde", () => Sauvegarde(HistoriqueDesFichiersActif() || Preferences.Lire().Sauvegarde is { EstChoisie: true })),
            ("Partage des mises à jour", () => PartageMisesAJour(Hygie.Coeur.Reseau.Distribution.Lire())),
            ("Antenne Starlink", () => Obstruction(Hygie.Coeur.Surveillance.AntenneStarlink.EstConnue ? LireAntenne() : null)),
        }.ToList();
        // Windows ne livre la liste des points de restauration qu'en administrateur.
        if (Privileges.EstAdministrateur())
        {
            examens.Add(("Point de restauration", () => Restauration(PointDeRestauration.Dernier(), maintenant)));
            examens.Add(("Anciens pilotes", () => Pilotes(Hygie.Coeur.Pilotes.AnciensPilotes.ChercherAsync(jeton).GetAwaiter().GetResult())));
        }
        else
            notes.Add("Points de restauration, anciens pilotes et programmes lents au démarrage : Windows ne les livre qu'en administrateur.");

        var trouvees = await Task.WhenAll(examens.Select(x => Task.Run(() =>
        {
            try { return Suivi.Mesurer("examen", x.Sujet, () => x.Examiner().ToList(), l => $"{l.Count} suggestion(s)", 15); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException or ManagementException
                or COMException or InvalidOperationException or System.ComponentModel.Win32Exception or EventLogException)
            {
                lock (notes)
                    notes.Add($"{x.Sujet} : non examiné. {e.Message.Trim()}");
                return [];
            }
        }, jeton)));
        var resultat = new ResultatExamen(maintenant, Suggestion.Ordonner(trouvees.SelectMany(t => t)).ToList(), notes.Order().ToList());
        Garder(resultat);
        return resultat;
    }

    /// <summary>Retire du dernier examen ce qui est réglé depuis : fichier jeté, programme désinstallé, PC redémarré, nettoyage planifié.</summary>
    public static ResultatExamen Actualiser(ResultatExamen examen)
    {
        var installes = new InventaireProgrammes(SourcesProgrammes.Systeme()).ListerTout().Select(IdProgramme).ToHashSet();
        var reglees = new HashSet<string>();
        void Revoir(string id, Func<IEnumerable<Suggestion>> constat)
        {
            if (!examen.Suggestions.Any(s => s.Id == id))
                return;
            try
            {
                if (!constat().Any())
                    reglees.Add(id);
            }
            // Dans le doute, la suggestion reste.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException or COMException or InvalidOperationException) { }
        }
        Revoir("redemarrage", () => Redemarrage(TimeSpan.FromMilliseconds(Environment.TickCount64), RedemarrageAttendu()));
        Revoir("automatisme", () => Automatisme(NettoyagePlanifie.Lire() is not null, AssistantDeStockageActif(Registry.CurrentUser)));
        Revoir("sauvegarde", () => Sauvegarde(HistoriqueDesFichiersActif() || Preferences.Lire().Sauvegarde is { EstChoisie: true }));
        var actualise = Actualiser(examen, installes);
        return actualise with { Suggestions = actualise.Suggestions.Where(s => !reglees.Contains(s.Id)).ToList() };
    }

    internal static ResultatExamen Actualiser(ResultatExamen examen, IReadOnlySet<string> installes)
    {
        bool Reste(ElementSuggestion e) => e.Type switch
        {
            TypeElement.Fichier => File.Exists(e.Cible),
            TypeElement.Dossier => Directory.Exists(e.Cible),
            TypeElement.Programme => installes.Contains(e.Id),
            TypeElement.Pilote => File.Exists(Path.Combine(DossierPilotes, Path.GetFileName(e.Cible))),
            _ => true,
        };
        return examen with
        {
            Suggestions = examen.Suggestions
                .Select(s => (Avant: s, Apres: s with { Elements = s.Elements.Where(Reste).ToList() }))
                .Where(x => x.Avant.Elements.Count == 0 || x.Apres.Elements.Count > 0)
                .Select(x => x.Apres).ToList(),
        };
    }

    /// <summary>Windows y garde une copie du .inf de chaque paquet, et l'efface avec lui.</summary>
    internal static string DossierPilotes { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF");

    internal static string IdProgramme(ProgrammeInstalle p) => $"programme:{p.Portee}:{p.CleRegistre}";

    private static void Garder(ResultatExamen resultat)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Fichier)!);
            Hygie.Coeur.Systeme.DossierDonnees.Ecrire(Fichier, JsonSerializer.Serialize(resultat));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // L'accueil montrera l'examen précédent : pas de quoi perdre celui-ci.
        }
    }

    private static IReadOnlyList<ProgrammeInstalle> Programmes() => new InventaireProgrammes(SourcesProgrammes.Systeme()).Lister();

    // --- Téléchargements ---

    internal static string DossierTelechargements()
    {
        using var cle = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders");
        return cle?.GetValue("{374DE290-123F-4565-9164-39C4925E467B}") is string chemin && Path.IsPathFullyQualified(chemin)
            ? chemin
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    internal static IEnumerable<Suggestion> Telechargements(string dossier, DateTime maintenant, IReadOnlyList<string> programmes, CancellationToken jeton)
    {
        var installateurs = new List<ElementSuggestion>();
        var vieux = new List<ElementSuggestion>();
        foreach (var entree in Entrees(dossier))
        {
            jeton.ThrowIfCancellationRequested();
            if (Exclusions.Contient(entree.FullName) || Peser(entree, jeton) is not { } poids)
                continue;
            var age = maintenant - poids.Date;
            if (entree is FileInfo f && ExtensionsInstallateur.Contains(f.Extension, StringComparer.OrdinalIgnoreCase)
                && age > TimeSpan.FromDays(7) && ProgrammeDe(f, programmes) is { } programme)
                installateurs.Add(new(TypeElement.Fichier, f.Name, $"« {programme} » est déjà installé", poids.Taille, f.FullName));
            else if (age > Anciennete)
                vieux.Add(new(entree is FileInfo ? TypeElement.Fichier : TypeElement.Dossier, entree.Name,
                    $"Là depuis le {poids.Date:dd/MM/yyyy}", poids.Taille, entree.FullName));
        }
        if (installateurs.Count > 0)
            yield return new Suggestion(Installateurs, "Installateurs déjà utilisés",
                "Le programme est en place : le fichier téléchargé ne sert plus, et l'éditeur en proposera un plus récent le jour venu.",
                Suggestion.ImportanceDe(installateurs.Sum(e => e.Taille)), null, installateurs.OrderByDescending(e => e.Taille).ToList());
        if (vieux.Sum(e => e.Taille) >= TelechargementsMinimal || vieux.Count >= 20)
            yield return new Suggestion(VieuxTelechargements, "Vieux téléchargements",
                "Arrivés il y a plus de six mois et pas modifiés depuis. Range ailleurs ce qui compte, le reste peut partir.",
                Suggestion.ImportanceDe(vieux.Sum(e => e.Taille)), null, vieux.OrderByDescending(e => e.Taille).ToList());
    }

    private static IEnumerable<FileSystemInfo> Entrees(string dossier) => !Directory.Exists(dossier) ? []
        : new DirectoryInfo(dossier).EnumerateFileSystemInfos("*", new EnumerationOptions
        {
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System,
        });

    /// <summary>
    /// Taille et date la plus récente (création ou modification) d'un fichier ou d'un dossier entier. Nul
    /// si le dossier contient un lien ou un fichier en nuage, ou ne se lit pas en entier : on ne propose pas
    /// de jeter ce qu'on n'a pas vu.
    /// </summary>
    internal static (long Taille, DateTime Date)? Peser(FileSystemInfo entree, CancellationToken jeton)
    {
        static DateTime Recente(FileSystemInfo i) => i.CreationTime > i.LastWriteTime ? i.CreationTime : i.LastWriteTime;
        try
        {
            if (entree is FileInfo f)
                return (f.Length, Recente(f));
            long taille = 0;
            var date = Recente(entree);
            var aVoir = new Stack<DirectoryInfo>([(DirectoryInfo)entree]);
            while (aVoir.TryPop(out var dossier))
            {
                jeton.ThrowIfCancellationRequested();
                foreach (var i in dossier.EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = 0 }))
                {
                    if ((i.Attributes & FileAttributes.ReparsePoint) != 0 || Exclusions.Contient(i.FullName))
                        return null;
                    if (Recente(i) is var r && r > date)
                        date = r;
                    if (i is DirectoryInfo d)
                        aVoir.Push(d);
                    else
                        taille += ((FileInfo)i).Length;
                }
            }
            return (taille, date);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static string? ProgrammeDe(FileInfo fichier, IReadOnlyList<string> programmes)
    {
        string? produit = null;
        if (fichier.Extension.Equals(".exe", StringComparison.OrdinalIgnoreCase))
            try { produit = FileVersionInfo.GetVersionInfo(fichier.FullName).ProductName; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return Installe(string.IsNullOrWhiteSpace(produit) ? Path.GetFileNameWithoutExtension(fichier.Name) : produit, programmes);
    }

    /// <summary>
    /// Programme installé dont le nom commence, mot pour mot, par celui de l'installateur. Un nom de moins de
    /// trois lettres ne prouve rien.
    /// </summary>
    internal static string? Installe(string nom, IReadOnlyList<string> programmes)
    {
        var cherche = Mots(nom);
        return cherche.Sum(m => m.Length) < 3 ? null : programmes.FirstOrDefault(p =>
        {
            var mots = Mots(p);
            return mots.Count >= cherche.Count && mots.Take(cherche.Count).SequenceEqual(cherche);
        });
    }

    private static readonly HashSet<string> MotsVides =
        ["setup", "installer", "install", "installation", "win", "windows", "x", "bit", "bits", "amd", "the", "user", "full", "latest", "stable", "version", "v"];

    /// <summary>Mots d'un nom de logiciel jusqu'à son numéro de version, sans « setup », « x64 » et compagnie.</summary>
    private static List<string> Mots(string nom)
    {
        var mots = new List<string>();
        var mot = new StringBuilder();
        foreach (var c in nom.ToLowerInvariant() + " ")
        {
            if (char.IsLetter(c))
            {
                mot.Append(c);
                continue;
            }
            if (mot.Length > 0 && !MotsVides.Contains(mot.ToString()))
                mots.Add(mot.ToString());
            mot.Clear();
            if (char.IsDigit(c) && mots.Count > 0)
                break;
        }
        return mots;
    }

    // --- Raccourcis ---

    /// <summary>Bureau et menu Démarrer. Ceux de tous les utilisateurs ne se retirent qu'en administrateur : on ne les montre qu'alors.</summary>
    private static IEnumerable<string> LieuxDesRaccourcis()
    {
        List<Environment.SpecialFolder> lieux = [Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.Programs];
        if (Privileges.EstAdministrateur())
            lieux.AddRange([Environment.SpecialFolder.CommonDesktopDirectory, Environment.SpecialFolder.CommonPrograms]);
        return lieux.Select(Environment.GetFolderPath).Where(Path.IsPathFullyQualified);
    }

    internal static List<(FileInfo Fichier, string Cible)> LireRaccourcis(IEnumerable<string> dossiers, CancellationToken jeton)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        var liste = new List<(FileInfo, string)>();
        foreach (var f in dossiers.SelectMany(d => ExplorateurFichiers.Fichiers(new DirectoryInfo(d), "*.lnk", true, jeton)))
        {
            // CreateShortcut lit un raccourci existant ; rien n'est écrit sans Save.
            string? cible = null;
            try { cible = (string?)shell.CreateShortcut(f.FullName).TargetPath; }
            catch (COMException) { }
            if (!string.IsNullOrWhiteSpace(cible))
                liste.Add((f, cible));
        }
        return liste;
    }

    internal static IEnumerable<Suggestion> Raccourcis(IEnumerable<(FileInfo Fichier, string Cible)> raccourcis)
    {
        // L'outil de Windows rend parfois « Program Files (x86) » pour un programme 64 bits : on cherche des deux côtés.
        static bool Absente(string cible) => Registre.NettoyageRegistre.CibleAbsente(cible)
            && !File.Exists(cible.Replace(@"\Program Files (x86)\", @"\Program Files\", StringComparison.OrdinalIgnoreCase));
        var casses = raccourcis.Where(r => !Exclusions.Contient(r.Fichier.FullName) && Absente(r.Cible))
            .Select(r => new ElementSuggestion(TypeElement.Fichier, Path.GetFileNameWithoutExtension(r.Fichier.Name), $"Visait {r.Cible}", r.Fichier.Length, r.Fichier.FullName)).ToList();
        if (casses.Count > 0)
            yield return new Suggestion(RaccourcisCasses, "Raccourcis qui n'ouvrent plus rien",
                "Le programme visé a disparu, son raccourci est resté sur le Bureau ou dans le menu Démarrer.", 1, null, casses);
    }

    // --- Bureau ---

    internal static IEnumerable<Suggestion> Bureau(string dossier)
    {
        int poses = Entrees(dossier).Count(e => e.Extension.ToLowerInvariant() is not (".lnk" or ".url"));
        if (poses >= BureauCharge)
            yield return new Suggestion("bureau", $"{poses} fichiers et dossiers posés sur le Bureau",
                "On ne retrouve plus rien au milieu, et ce sont souvent des exemplaires uniques. Range-les dans Documents, garde les raccourcis.",
                1, new Suite("Ouvrir le Bureau", TypeSuite.Dossier, dossier), []);
    }

    // --- Programmes ---

    /// <summary>Exécutables qui tournent ou se lancent au démarrage : leur programme sert, même sans être ouvert à la main.</summary>
    internal static List<string> EnService()
    {
        var chemins = new List<string>();
        foreach (var p in Process.GetProcesses())
            using (p)
                if (Processus.Chemin(p) is { } c)
                    chemins.Add(c);
        chemins.AddRange(new GestionnaireDemarrage(SourcesDemarrage.Systeme()).Lister().Concat(TachesPlanifiees.Lister())
            .Where(e => e.EstActif).Select(e => e.Executable).OfType<string>());
        return chemins;
    }

    internal static IEnumerable<Suggestion> Inutilises(IReadOnlyList<ProgrammeInstalle> programmes, IReadOnlyDictionary<string, DateTime> ouvertures,
        IReadOnlyDictionary<string, JeuSteam> jeux, IReadOnlyList<string> enService, DateTime maintenant)
    {
        var elements = new List<ElementSuggestion>();
        foreach (var p in programmes.Where(p => p.DesinstallateurPresent))
        {
            var jeu = DernierUsage.Jeu(p, jeux);
            var vue = DernierUsage.Derniere(p, ouvertures, jeu);
            if (!AvisProgrammes.EstDelaisse(p, vue, enService, maintenant))
                continue;
            long taille = DernierUsage.Taille(p, jeu, CancellationToken.None) ?? 0;
            if (taille < ProgrammeMinimal)
                continue;
            elements.Add(new(TypeElement.Programme, p.Nom, $"Ouvert pour la dernière fois le {vue:dd/MM/yyyy}", taille, p.Nom,
                IdProgramme(p)));
        }
        if (elements.Count > 0)
            yield return new Suggestion(ProgrammesOublies, "Programmes que tu n'ouvres plus",
                "Pas ouverts depuis plus de six mois, d'après Windows et Steam. Windows ne voit pas ceux qu'un autre programme lance : vérifie avant de désinstaller.",
                Suggestion.ImportanceDe(elements.Sum(e => e.Taille)), null, elements.OrderByDescending(e => e.Taille).ToList());
    }

    // --- Anciens pilotes ---

    internal static IEnumerable<Suggestion> Pilotes(IReadOnlyList<AncienPilote> anciens)
    {
        long taille = anciens.Sum(a => a.Taille);
        if (taille >= PilotesMinimal)
            yield return new Suggestion(AnciensPilotes, "Anciens pilotes gardés par Windows",
                "Une version plus récente les remplace et aucun appareil ne s'en sert. Garde la dernière d'avant si le pilote actuel te joue des tours.",
                Suggestion.ImportanceDe(taille), new Suite("Choisir", TypeSuite.Page, "Mises à jour › Anciens pilotes"),
                anciens.OrderByDescending(a => a.Taille).Take(8).Select(a => new ElementSuggestion(TypeElement.Pilote, $"{a.Paquet.Fournisseur} {a.Paquet.Version}".Trim(),
                    $"{a.Paquet.Classe}, remplacé par {a.Remplacant.Version}", a.Taille, a.Paquet.Publie)).ToList());
    }

    // --- Dossiers qui grossissent ---

    private static IEnumerable<Suggestion> Grossissements(DateTime maintenant, List<string> notes, CancellationToken jeton)
    {
        var (releves, tailles) = RelevesEspace.Relever(maintenant, jeton);
        if (RelevesEspace.Reference(releves, maintenant) is { } reference)
            return Grossissements(reference, tailles);
        var premier = releves.Where(r => maintenant - r.Date < RelevesEspace.EcartMinimal).Select(r => r.Date).Append(maintenant).Min();
        lock (notes)
            notes.Add($"Dossiers qui grossissent : premier relevé pris, comparaison possible à partir du {premier + RelevesEspace.EcartMinimal:dd/MM}.");
        return [];
    }

    internal static IEnumerable<Suggestion> Grossissements(Releve reference, IReadOnlyDictionary<string, long> tailles)
    {
        var croissances = RelevesEspace.Comparer(reference, tailles);
        if (croissances.Count > 0)
            yield return new Suggestion("croissance", "Dossiers qui ont grossi",
                $"Comparés au relevé du {reference.Date:dd/MM/yyyy}. Un cache qui déborde ou un journal oublié se repère là ; un jeu installé depuis, aussi.",
                Suggestion.ImportanceDe(croissances.Sum(c => c.Gain)), null,
                croissances.Take(6).Select(c => new ElementSuggestion(TypeElement.Dossier, c.Dossier,
                    c.Avant == 0 ? "Nouveau" : $"{FormatTaille.Texte(c.Avant)} avant, {FormatTaille.Texte(c.Maintenant)} maintenant",
                    c.Gain, c.Dossier, $"croissance:{c.Dossier.ToLowerInvariant()}")).ToList());
    }

    // --- Windows ---

    internal static bool RedemarrageAttendu()
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var miseAJour = machine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired");
        using var composants = machine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending");
        return miseAJour is not null || composants is not null;
    }

    internal static IEnumerable<Suggestion> Redemarrage(TimeSpan allume, bool attendu)
    {
        if (attendu)
            yield return new Suggestion("redemarrage", "Windows attend un redémarrage",
                "Des mises à jour ne s'appliqueront qu'à ce moment-là. « Redémarrer » dans le menu Démarrer, pas « Arrêter ».",
                3, new Suite("Ouvrir Windows Update", TypeSuite.Parametres, "ms-settings:windowsupdate"), []);
        else if (allume >= SansRedemarrage)
            yield return new Suggestion("redemarrage", $"Pas de vrai redémarrage depuis {allume.Days} jours",
                "Avec le démarrage rapide, « Arrêter » ne remet pas Windows à zéro. « Redémarrer » libère ce que les programmes ont gardé en mémoire.",
                2, null, []);
    }

    private static IEnumerable<Suggestion> Demarrage()
    {
        var actifs = new GestionnaireDemarrage(SourcesDemarrage.Systeme()).Lister().Where(e => e is { EstActif: true, CibleIntrouvable: false }).ToList();
        return Demarrage(actifs, Privileges.EstAdministrateur() ? ImpactDemarrage.Lire().Ralentissements : []);
    }

    internal static IEnumerable<Suggestion> Demarrage(IReadOnlyList<ElementDemarrage> actifs, IReadOnlyList<Ralentissement> ralentissements)
    {
        var suite = new Suite("Ouvrir Démarrage", TypeSuite.Page, "Démarrage");
        var lents = ralentissements.Where(r => r.Fois >= 3 && r.RetardMoyen >= TimeSpan.FromSeconds(2))
            .Where(r => actifs.Any(a => r.Fichier.Equals(Path.GetFileName(a.Executable), StringComparison.OrdinalIgnoreCase))).Take(5)
            .Select(r => new ElementSuggestion(TypeElement.Information, r.Nom, $"+{r.RetardMoyen.TotalSeconds:N1} s en moyenne, {r.Fois} fois", 0, r.Chemin)).ToList();
        if (lents.Count > 0)
            yield return new Suggestion("demarrage", "Des programmes ralentissent ton démarrage",
                "Windows a mesuré leur retard. Ceux dont tu n'as pas besoin tout de suite peuvent attendre que tu les ouvres.", 2, suite, lents);
        else if (actifs.Count >= DemarrageCharge)
            yield return new Suggestion("demarrage", $"{actifs.Count} programmes se lancent avec Windows",
                "Chacun prend du temps à l'ouverture et de la mémoire ensuite. Décoche ceux dont tu n'as pas besoin tout de suite : ils marcheront quand tu les ouvriras.", 1, suite, []);
    }

    /// <summary>Actif, et à intervalle fixe : sans intervalle, il n'agit que lorsque le disque est déjà presque plein.</summary>
    internal static bool AssistantDeStockageActif(RegistryKey utilisateur)
    {
        using var cle = utilisateur.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\StorageSense\Parameters\StoragePolicy");
        return cle?.GetValue("01") is 1 && cle.GetValue("2048") is int jours && jours > 0;
    }

    internal static IEnumerable<Suggestion> Automatisme(bool nettoyagePlanifie, bool assistantActif)
    {
        if (!nettoyagePlanifie && !assistantActif)
            yield return new Suggestion("automatisme", "Aucun nettoyage ne passe tout seul",
                "Les fichiers temporaires s'accumulent jusqu'à ce que tu y penses. Un passage par semaine suffit, avec les seules catégories cochées par défaut.",
                2, new Suite("Planifier", TypeSuite.Page, "Réglages › Nettoyage"), []);
    }

    private static bool HistoriqueDesFichiersActif() => File.Exists(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\FileHistory\Configuration\Config1.xml"));

    internal static IEnumerable<Suggestion> Sauvegarde(bool historiqueDesFichiers)
    {
        if (!historiqueDesFichiers)
            yield return new Suggestion("sauvegarde", "Pas de sauvegarde automatique reconnue",
                "Hygie peut copier tes dossiers personnels sur un autre disque et les tenir à jour toute seule. Elle reconnaît aussi l'Historique des fichiers de Windows ; si tu copies déjà tes fichiers ailleurs, réponds « Ne plus proposer ».",
                1, new Suite("Choisir un disque", TypeSuite.Page, "Sauvegarde"), []);
    }

    /// <summary>Plus d'un gigaoctet envoyé ce mois-ci à des PC inconnus : de la montée prise sur la ligne, pour rien.</summary>
    internal static IEnumerable<Suggestion> PartageMisesAJour(Hygie.Coeur.Reseau.EtatDistribution? etat)
    {
        if (etat is { VersInternet: true, ParRegle: false, EnvoyesInternet: >= 1L << 30 })
            yield return new Suggestion("partage-maj", $"{FormatTaille.Texte(etat.EnvoyesInternet)} de mises à jour envoyés à des inconnus ce mois-ci",
                "Windows prête ta connexion pour distribuer ses mises à jour à d'autres PC sur Internet. Le limiter aux PC de la maison ne change rien à tes propres mises à jour.",
                2, new Suite("Voir", TypeSuite.Page, "Internet"), []);
    }

    private static Hygie.Coeur.Surveillance.EtatAntenne? LireAntenne()
    {
        using var antenne = new Hygie.Coeur.Surveillance.AntenneStarlink();
        return antenne.Lire();
    }

    /// <summary>Au-delà de cinq pour cent de ciel masqué, Starlink prévient lui-même de coupures régulières.</summary>
    internal static IEnumerable<Suggestion> Obstruction(Hygie.Coeur.Surveillance.EtatAntenne? antenne)
    {
        if (antenne?.Masque is >= 0.05 and var masque)
            yield return new Suggestion("obstruction", $"L'antenne voit {masque:P0} du ciel masqué",
                "Un arbre, un toit ou une cheminée coupe le signal par moments : de courtes coupures, même quand le débit est bon. L'application Starlink montre où, dans « Vérifier les obstructions ».",
                2, new Suite("Voir", TypeSuite.Page, "Internet"), []);
    }

    internal static IEnumerable<Suggestion> Restauration(DateTime? dernier, DateTime maintenant)
    {
        if (dernier is null || maintenant - dernier > TimeSpan.FromDays(60))
            yield return new Suggestion("restauration", dernier is null ? "Aucun point de restauration" : $"Dernier point de restauration : {dernier:dd/MM/yyyy}",
                "C'est ce qui permet de revenir en arrière après un pilote ou une mise à jour ratée. Tes fichiers personnels n'y sont pas. Le bouton est en bas de l'accueil.",
                1, new Suite("Ouvrir l'accueil", TypeSuite.Page, "Accueil"), []);
    }
}
