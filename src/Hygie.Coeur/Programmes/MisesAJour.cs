using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace Hygie.Coeur.Programmes;

/// <summary>Un logiciel pour lequel winget connaît une version plus récente.</summary>
public sealed record MiseAJour(string Nom, string Id, string Version, string Disponible, string Source)
{
    /// <summary>winget tronque les colonnes trop longues par « … » : un identifiant tronqué ne se cible pas.</summary>
    public bool IdComplet => !Id.EndsWith('…');

    /// <summary>
    /// Edge et WebView2 ont leur propre module de mise à jour, et Windows refuse qu'on les désinstalle. winget ne sait pas
    /// les mettre à jour (son paquet Edge est un MSI, celui de Windows non), et leur version n'arrive que par vagues.
    /// </summary>
    public bool SeMetAJourSeul => Id.Equals("Microsoft.Edge", StringComparison.OrdinalIgnoreCase)
        || Id.Equals("Microsoft.EdgeWebView2Runtime", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Discord télécharge ses versions et les pose quand on le rouvre. L'installateur de winget irait dans un autre dossier
    /// que celui d'où il tourne : Hygie l'annonce, sans l'installer.
    /// </summary>
    public bool SInstalleALaReouverture => Id.Equals("Discord.Discord", StringComparison.OrdinalIgnoreCase);

    /// <summary>Hygie ne se remplace pas pendant qu'elle travaille : sa propre page ferme, change et rouvre, dans cet ordre.</summary>
    public bool EstHygie => Id.Equals(Systeme.Produit.IdentifiantWinget, StringComparison.OrdinalIgnoreCase);

    /// <summary>winget peut le mettre à jour si on le lui demande.</summary>
    public bool ADemander => IdComplet && !SeMetAJourSeul && !SInstalleALaReouverture && !EstHygie;

    /// <summary>Pourquoi ce paquet ne se coche pas ; vide s'il se coche.</summary>
    public string Empechement => !IdComplet ? "Identifiant tronqué par winget : à mettre à jour à la main"
        : EstHygie ? "Elle se met à jour depuis l'onglet « Hygie Keeper », juste à côté"
        : SInstalleALaReouverture ? "Il pose lui-même sa mise à jour : quitte-le (clic droit sur son icône près de l'horloge, Quitter), puis rouvre-le"
        : !SeMetAJourSeul ? ""
        : "Se met à jour tout seul, quand Microsoft propose cette version à ton PC : rien à faire."
            + (Id.Equals("Microsoft.Edge", StringComparison.OrdinalIgnoreCase) ? " Pour vérifier : dans Edge, menu …, Aide et commentaires, À propos de Microsoft Edge." : "");

    /// <summary>Vrai si cette version ferme au moins une faille connue de celle qui est installée.</summary>
    public bool Corrige(IReadOnlyList<Securite.LogicielTouche> touches) => touches.FirstOrDefault(t => Designe(t.Nom))?.Corrigees(Disponible) > 0;

    /// <summary>winget écrit « Unknown » pour un logiciel qui n'a pas déclaré sa version à Windows.</summary>
    public bool VersionConnue => Version.Any(char.IsDigit);

    /// <summary>Vrai si ce paquet est ce programme, par le nom que Windows affiche. winget coupe les noms trop longs par « … ».</summary>
    public bool Designe(string programme) => Nom.EndsWith('…') ? programme.StartsWith(Nom[..^1], StringComparison.OrdinalIgnoreCase)
        : programme.Equals(Nom, StringComparison.OrdinalIgnoreCase);
}

public sealed partial record ResultatMiseAJour(bool Reussi, int Code, string Message)
{
    /// <summary>winget ou l'installateur refuse de travailler en administrateur.</summary>
    public bool RefuseAdministrateur => (uint)Code is
        0x8A150056 or  // INSTALLER_PROHIBITS_ELEVATION
        0x8A15007D;    // ADMIN_CONTEXT_ACTION_PROHIBITED : logiciel installé pour le seul compte de l'utilisateur

    private const uint ChangeInstallateur = 0x8A15008E;  // UPDATE_INSTALL_TECHNOLOGY_MISMATCH
    private const uint ProgrammeAbsent = 0x800401F5;     // CO_E_APPNOTFOUND

    /// <summary>Recommencer n'y changera rien : il faut désinstaller, puis installer.</summary>
    public bool AReinstaller => (uint)Code == ChangeInstallateur;

    internal static ResultatMiseAJour DeLaSortie(int code, string sortie) => Lire(code, (uint)code == InstallateurEnEchec ? sortie : MisesAJour.DerniereLigne(sortie));

    internal static ResultatMiseAJour Lire(int code, string message) => (uint)code switch
    {
        0x8A150109 or 0x8A15010B => new(true, code, "Fait, redémarre le PC pour finir"),  // REBOOT_REQUIRED_TO_FINISH, REBOOT_INITIATED
        ChangeInstallateur => new(false, code, "La nouvelle version s'installe autrement : l'ancienne doit d'abord être désinstallée."),
        // winget ne rend que « Application not found », sans dire laquelle.
        ProgrammeAbsent => new(false, code, "Windows n'a pas trouvé un programme que winget devait lancer, en général le désinstallateur de la version en place. Installe la nouvelle depuis le site de l'éditeur."),
        InstallateurEnEchec => new(false, code, EchecInstallateur(message)),
        _ => new(code == 0, code, message),
    };

    private const uint InstallateurEnEchec = 0x8A150006;  // SHELLEXEC_INSTALL_FAILED

    /// <summary>winget finit par l'adresse de son journal ; ce qui compte, le code de l'installateur, est la ligne d'avant.</summary>
    private static string EchecInstallateur(string sortie) => CodeDeSortie().Match(sortie) is not { Success: true } m ? MisesAJour.DerniereLigne(sortie) : m.Groups[1].Value switch
    {
        "1603" => "Son installateur s'est arrêté en route (code 1603). Ferme le logiciel et réessaie ; s'il échoue encore, installe la nouvelle version depuis le site de l'éditeur.",
        "1602" => "L'installation a été annulée dans la fenêtre de l'installateur.",
        "1618" => "Une autre installation est en cours : laisse-la finir, puis réessaie.",
        var autre => $"Son installateur s'est arrêté en route (code {autre}).",
    };

    /// <summary>« … code de sortie : 1603 », « … exit code: 1603 » : la seule ligne qui finit par un nombre après deux-points.</summary>
    [GeneratedRegex(@":\s*(-?\d+|0x[0-9a-fA-F]+)\s*$", RegexOptions.Multiline)]
    private static partial Regex CodeDeSortie();
}

/// <summary>
/// Mises à jour par winget, le gestionnaire de paquets de Windows. winget n'a pas de sortie JSON pour
/// « upgrade » : on lit son tableau à colonnes fixes, dont les intitulés suivent la langue de Windows
/// (Nom/ID/Version/Disponible/Source en français). Les positions des colonnes se prennent sur l'en-tête,
/// repéré par la ligne de tirets qui le suit.
/// </summary>
public static partial class MisesAJour
{
    /// <summary>Un identifiant va dans une ligne de commande : lu dans les préférences, il pourrait y glisser d'autres options.</summary>
    internal static string Verifie(string id) => Identifiant().IsMatch(id) ? id
        : throw new InvalidOperationException($"« {id} » n'est pas un identifiant winget.");

    private const string Commune = "--disable-interactivity --accept-source-agreements";

    public static async Task<IReadOnlyList<MiseAJour>> ListerAsync(CancellationToken jeton = default)
    {
        var depart = DateTime.Now;
        int processus = 0;
        var (code, sortie) = await ExecuterAsync($"upgrade --include-unknown {Commune}", jeton, p => processus = p);
        var liste = Interpreter(code, sortie);
        return await CompleterAsync(liste, Rattachements.Chercher(processus, depart),
            id => ExecuterAsync($"list --id \"{Verifie(id)}\" --exact --source winget --upgrade-available --include-unknown {Commune}", jeton));
    }

    /// <summary>Ajoute ceux dont winget n'a rien dit, faute de savoir quelle fiche choisir. Un échec ici ne doit pas coûter la liste.</summary>
    internal static async Task<IReadOnlyList<MiseAJour>> CompleterAsync(IReadOnlyList<MiseAJour> liste, IReadOnlyList<string> tus, Func<string, Task<(int Code, string Sortie)>> demander)
    {
        var complete = liste.ToList();
        foreach (var id in tus.Where(id => !liste.Any(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase))))
        {
            try
            {
                var (code, sortie) = await demander(id);
                complete.AddRange(Interpreter(code, sortie).Where(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
                    // Une seule source demandée : winget ne la redit pas.
                    .Select(p => p with { Source = "winget" }));
            }
            catch (InvalidOperationException e) { Systeme.Suivi.NoterErreur("winget", e); }
        }
        return complete;
    }

    /// <summary>Les mêmes, sans les logiciels que l'utilisateur ne veut plus voir, ni ceux dont on sait qu'ils sont à jour.</summary>
    public static Task<IReadOnlyList<MiseAJour>> ListerProposeesAsync(CancellationToken jeton = default) => EnCours.LireAsync(jeton);

    private static readonly Systeme.LecturePartagee<IReadOnlyList<MiseAJour>> EnCours = new(LireProposeesAsync);

    private static async Task<IReadOnlyList<MiseAJour>> LireProposeesAsync()
    {
        var liste = await ListerAsync();
        var preferences = Systeme.Preferences.Lire();
        var proposees = liste.Where(p => AProposer(p, preferences)).ToList();
        Lecture.Noter();
        Annoncer(proposees);
        return proposees;
    }

    /// <summary>La dernière liste lue, moins ceux qui se mettent à jour seuls ; nulle tant que winget n'a pas répondu.</summary>
    public static IReadOnlyList<MiseAJour>? Proposees { get; private set; }

    /// <summary>De quand date cette liste, quelle que soit la page qui l'a demandée. Un échec ne compte pas : il se retente.</summary>
    public static Systeme.Fraicheur Lecture { get; } = new(TimeSpan.FromHours(6));

    /// <summary>Levé après chaque lecture et chaque retrait, dans le fil qui l'a faite.</summary>
    public static event Action? ProposeesChangees;

    internal static void Annoncer(IEnumerable<MiseAJour> liste)
    {
        Proposees = liste.Where(p => !p.SeMetAJourSeul).ToList();
        ProposeesChangees?.Invoke();
    }

    /// <summary>Mis à jour ou écarté : il n'attend plus, sans redemander à winget.</summary>
    public static void Oublier(IReadOnlyList<string> ids)
    {
        if (Proposees is { } liste)
            Annoncer(liste.Where(p => !ids.Contains(p.Id, StringComparer.OrdinalIgnoreCase)));
    }

    // Les deux seuls codes non nuls qui veulent dire « rien à mettre à jour » (winget error <code>).
    private const uint MiseAJourInapplicable = 0x8A15002B;  // UPDATE_NOT_APPLICABLE
    private const uint AucunPaquet = 0x8A150014;            // NO_APPLICATIONS_FOUND

    /// <summary>Une panne (source injoignable, winget abîmé) ne doit jamais passer pour « tout est à jour ».</summary>
    internal static IReadOnlyList<MiseAJour> Interpreter(int code, string sortie)
    {
        var liste = Analyser(sortie);
        if (liste.Count == 0 && code != 0 && (uint)code is not (MiseAJourInapplicable or AucunPaquet))
            throw new InvalidOperationException($"winget a échoué (code 0x{code:X8}) : {DerniereLigne(sortie)}");
        return liste;
    }

    /// <summary>Vrai si winget voit ce paquet sur le PC ; nul s'il n'a pas su répondre.</summary>
    public static async Task<bool?> EstInstalleAsync(string id, CancellationToken jeton = default)
    {
        var (code, _) = await ExecuterAsync($"list --id \"{Verifie(id)}\" --exact {Commune}", jeton);
        return code == 0 ? true : (uint)code == AucunPaquet ? false : null;
    }

    /// <summary>Tout ce qui est installé, avec l'identifiant qui permet de le remettre quand winget le connaît. Sans les morceaux de Windows.</summary>
    public static async Task<IReadOnlyList<Sauvegarde.LogicielCarnet>> ListerInstallesAsync(CancellationToken jeton = default)
    {
        var (code, sortie) = await ExecuterAsync($"list {Commune}", jeton, lecture: true);
        var liste = AnalyserInstalles(sortie);
        return liste.Count > 0 ? liste : throw new InvalidOperationException($"winget n'a pas donné la liste des logiciels (code 0x{code:X8}) : {DerniereLigne(sortie)}");
    }

    /// <summary>Le tableau de « winget list » : la source est la dernière colonne, et manque sur les lignes que winget ne sait pas remettre.</summary>
    internal static IReadOnlyList<Sauvegarde.LogicielCarnet> AnalyserInstalles(string sortie)
    {
        var lignes = Lignes(sortie);
        int trait = lignes.FindIndex(l => Tirets().IsMatch(l));
        if (trait < 1)
            return [];
        var debuts = Mot().Matches(lignes[trait - 1]).Select(m => m.Index).ToArray();
        if (debuts.Length < 4)
            return [];
        return lignes.Skip(trait + 1).Where(l => l.Length > debuts[1]).Select(l =>
            {
                var (nom, id, version, source) = (Champ(l, debuts, 0), Champ(l, debuts, 1), Champ(l, debuts, 2), Champ(l, debuts, debuts.Length - 1));
                bool connu = source is "winget" or "msstore" && Identifiant().IsMatch(id) && !id.EndsWith('…');
                // Une application de Windows, ou livrée avec lui, qu'aucune source ne propose.
                return !connu && !id.StartsWith(@"ARP\", StringComparison.OrdinalIgnoreCase) ? null : new Sauvegarde.LogicielCarnet(nom, connu ? id : "", version, connu ? source : "");
            })
            .OfType<Sauvegarde.LogicielCarnet>().Where(l => l.Nom.Length > 0).DistinctBy(l => l.Id.Length > 0 ? l.Id : l.Nom, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Installe un logiciel qu'un carnet nomme, sans question.</summary>
    public static async Task<ResultatMiseAJour> InstallerAsync(string id, string source, CancellationToken jeton = default)
    {
        if (source is not ("winget" or "msstore"))
            throw new InvalidOperationException($"« {source} » n'est pas une source de winget.");
        var (code, sortie) = await LancerAsync($"install --id \"{Verifie(id)}\" --exact --source {source} --silent --accept-package-agreements {Commune}", jeton);
        return ResultatMiseAJour.DeLaSortie(code, sortie);
    }

    /// <summary>Met à jour un paquet sans question (l'installateur peut tout de même demander l'élévation).</summary>
    public static async Task<ResultatMiseAJour> MettreAJourAsync(string id, CancellationToken jeton = default)
    {
        // Sans --include-unknown, winget liste un logiciel de version inconnue mais refuse de le mettre à jour.
        var (code, sortie) = await LancerAsync($"upgrade --id \"{Verifie(id)}\" --exact --include-unknown --silent --accept-package-agreements {Commune}", jeton);
        return ResultatMiseAJour.DeLaSortie(code, sortie);
    }

    /// <summary>
    /// Pour une nouvelle version qui change d'installateur : télécharge, désinstalle l'ancienne, installe la nouvelle.
    /// Le téléchargement vient d'abord : s'il échoue, l'ancienne version reste en place.
    /// </summary>
    public static Task<ResultatMiseAJour> ReinstallerAsync(string id, Action<string>? etape = null, CancellationToken jeton = default) =>
        ReinstallerAsync(id, etape, a => LancerAsync(a, jeton), TimeSpan.FromSeconds(2), jeton);

    internal static async Task<ResultatMiseAJour> ReinstallerAsync(string id, Action<string>? etape, Func<string, Task<(int Code, string Sortie)>> lancer,
        TimeSpan pause, CancellationToken jeton = default)
    {
        Verifie(id);
        if (new MiseAJour(id, id, "", "", "").SeMetAJourSeul)
            throw new InvalidOperationException("Windows refuse qu'on le désinstalle, et il se met à jour tout seul : rien n'a changé.");
        var dossier = Directory.CreateTempSubdirectory("hygie-telechargement-").FullName;
        try
        {
            etape?.Invoke("Téléchargement…");
            var (code, sortie) = await lancer($"download --id \"{id}\" --exact --download-directory \"{dossier}\" --accept-package-agreements {Commune}");
            if (code != 0)
                return new(false, code, $"Téléchargement impossible, rien n'a changé : {DerniereLigne(sortie)}");

            etape?.Invoke("Désinstallation de l'ancienne version…");
            (code, sortie) = await lancer($"uninstall --id \"{id}\" --exact --silent {Commune}");
            if (code != 0)
                return new(false, code, $"Désinstallation refusée, la nouvelle version n'est pas posée : {DerniereLigne(sortie)}");
            // Certains désinstallateurs rendent la main avant d'avoir fini : installer par-dessus effacerait la nouvelle version.
            for (int i = 0; ; i++)
            {
                (code, _) = await lancer($"list --id \"{id}\" --exact {Commune}");
                if ((uint)code == AucunPaquet)
                    break;
                if (i == 30)
                    return new(false, code, "La désinstallation n'est pas finie : termine-la, puis recommence.");
                await Task.Delay(pause, jeton);
            }

            etape?.Invoke("Installation de la nouvelle version…");
            (code, sortie) = await lancer($"install --id \"{id}\" --exact --silent --accept-package-agreements {Commune}");
            var resultat = ResultatMiseAJour.DeLaSortie(code, sortie);
            return resultat.Reussi ? resultat
                : resultat with { Message = $"L'ancienne version est désinstallée, mais la nouvelle n'a pas pu être posée. À installer à la main (identifiant {id}) : {resultat.Message}" };
        }
        finally
        {
            if (!Nettoyage.ExplorateurFichiers.SupprimerDossier(dossier))
                Systeme.Suivi.Noter("winget", $"{dossier} n'a pas pu être retiré");
        }
    }

    /// <summary>
    /// Un logiciel qui ne dit pas sa version resterait proposé pour toujours : on retient celle qu'on vient de poser.
    /// </summary>
    public static void Retenir(MiseAJour paquet)
    {
        if (paquet.VersionConnue)
            return;
        try { Systeme.Preferences.Modifier(p => p.VersionsPosees[paquet.Id] = paquet.Disponible); }
        // Il sera seulement proposé une fois de trop.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Systeme.Suivi.NoterErreur("winget", e); }
    }

    internal static bool AProposer(MiseAJour paquet, Systeme.Preferences p) =>
        !p.MisesAJourEcartees.Contains(paquet.Id, StringComparer.OrdinalIgnoreCase)
        && (paquet.VersionConnue || p.VersionsPosees.GetValueOrDefault(paquet.Id) != paquet.Disponible);

    /// <summary>Refusée parce qu'Hygie est administrateur, la commande est relancée avec des droits ordinaires.</summary>
    private static async Task<(int Code, string Sortie)> LancerAsync(string arguments, CancellationToken jeton)
    {
        var (code, sortie) = await ExecuterAsync(arguments, jeton);
        if (!new ResultatMiseAJour(false, code, "").RefuseAdministrateur || !Systeme.Privileges.EstAdministrateur())
            return (code, sortie);
        try
        {
            (code, sortie) = await Systeme.Lancement.OrdinaireAsync(Executable(), arguments, DureeMaximale, jeton);
            Systeme.Suivi.Noter("winget", $"{arguments}, relancé avec des droits ordinaires : code 0x{code:X8}, {DerniereLigne(sortie)}");
            return (code, sortie);
        }
        catch (Exception e) when (e is InvalidOperationException or TimeoutException or IOException or UnauthorizedAccessException
            or System.Runtime.InteropServices.COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            Systeme.Suivi.NoterErreur("winget", e);
            return (code, $"{DerniereLigne(sortie)} Relance avec des droits ordinaires impossible : {e.Message}");
        }
    }

    private static readonly TimeSpan DureeMaximale = TimeSpan.FromMinutes(30);

    /// <summary>Lit tous les tableaux d'une sortie de « winget upgrade ».</summary>
    public static IReadOnlyList<MiseAJour> Analyser(string sortie)
    {
        var lignes = Lignes(sortie);
        var resultat = new List<MiseAJour>();
        for (int i = 1; i < lignes.Count; i++)
        {
            if (!Tirets().IsMatch(lignes[i]))
                continue;
            var debuts = Mot().Matches(lignes[i - 1]).Select(m => m.Index).ToArray();
            if (debuts.Length < 4)
                continue;
            for (i++; i < lignes.Count; i++)
            {
                var ligne = lignes[i];
                // Le titre du tableau suivant est l'affaire du tour d'après.
                if (ligne.Length <= debuts[3] || i + 1 < lignes.Count && Tirets().IsMatch(lignes[i + 1]))
                    break;
                var champs = Enumerable.Range(0, debuts.Length).Select(c => Champ(ligne, debuts, c)).ToArray();
                if (champs[1].Length == 0)
                    break;
                // Sous un tableau étroit, « 1 mises à niveau disponibles. » est assez long pour passer pour un logiciel.
                if (!Identifiant().IsMatch(champs[1]))
                    continue;
                resultat.Add(new MiseAJour(champs[0], champs[1], champs[2], champs[3], champs.Length > 4 ? champs[4] : ""));
            }
        }
        return resultat;
    }

    /// <summary>La barre de progression se réécrit sur place par des retours chariot : seul le dernier état compte.</summary>
    private static List<string> Lignes(string sortie) => sortie.Replace("\r\n", "\n").Split('\n').Select(l => l[(l.LastIndexOf('\r') + 1)..].TrimEnd()).ToList();

    private static string Champ(string ligne, int[] debuts, int colonne)
    {
        int debut = debuts[colonne];
        if (debut >= ligne.Length)
            return "";
        int fin = colonne + 1 < debuts.Length ? Math.Min(debuts[colonne + 1], ligne.Length) : ligne.Length;
        return ligne[debut..fin].Trim();
    }

    internal static string DerniereLigne(string sortie) =>
        sortie.Replace("\r\n", "\n").Split('\n')
            .Select(l => l[(l.LastIndexOf('\r') + 1)..].Trim())
            .LastOrDefault(l => l.Length > 1 && !l.All(c => "-\\|/█▒ ".Contains(c))) ?? "";

    private static async Task<(int Code, string Sortie)> ExecuterAsync(string arguments, CancellationToken jeton, Action<int>? lance = null, bool lecture = false)
    {
        var info = new ProcessStartInfo(Executable(), arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Environment.SystemDirectory,
        };
        long depart = Stopwatch.GetTimestamp();
        using var processus = Process.Start(info) ?? throw new InvalidOperationException("winget n'a pas pu être lancé.");
        lance?.Invoke(processus.Id);
        var sortie = processus.StandardOutput.ReadToEndAsync(jeton);
        var erreurs = processus.StandardError.ReadToEndAsync(jeton);
        try { await processus.WaitForExitAsync(jeton); }
        catch (OperationCanceledException) when (lecture)
        {
            // Une lecture abandonnée s'arrête ; une installation, jamais : elle laisserait un logiciel à moitié posé.
            try { processus.Kill(true); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException) { Systeme.Suivi.NoterErreur("winget", e); }
            throw;
        }
        var texte = await sortie + await erreurs;
        Systeme.Suivi.NoterDuree("winget", $"{arguments} : code 0x{processus.ExitCode:X8}, {DerniereLigne(texte)}", depart, 60);
        if (processus.ExitCode != 0)
            Systeme.Suivi.Noter("winget", $"sortie complète : {(texte.Length > 4000 ? texte[^4000..] : texte)}");
        return (processus.ExitCode, texte);
    }

    /// <summary>
    /// Dans le dossier du paquet, que personne ne peut modifier. L'alias de même nom est dans le profil, où n'importe
    /// quel programme pourrait le remplacer : Hygie administrateur ne le lance jamais.
    /// </summary>
    internal static string Executable()
    {
        try
        {
            var paquet = new Windows.Management.Deployment.PackageManager().FindPackagesForUser("", "Microsoft.DesktopAppInstaller_8wekyb3d8bbwe").FirstOrDefault();
            // En mode développeur, n'importe quel programme peut enregistrer un paquet de ce nom depuis un dossier à lui.
            if (paquet is { IsDevelopmentMode: false } && Path.Combine(paquet.InstalledPath, "winget.exe") is var direct && File.Exists(direct))
                return direct;
        }
        // Paquet abîmé, ou en pleine mise à jour : il est introuvable, dit plus bas en clair.
        catch (Exception e) when (Systeme.ErreurWindows.Est(e)) { Systeme.Suivi.NoterErreur("winget", e); }
        if (Systeme.Privileges.EstAdministrateur())
            throw new InvalidOperationException("winget est introuvable dans son dossier d'origine : répare « Programme d'installation d'application » depuis le Microsoft Store.");
        var alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WindowsApps", "winget.exe");
        if (File.Exists(alias))
            return alias;
        throw new InvalidOperationException("winget est introuvable : installe « Programme d'installation d'application » depuis le Microsoft Store.");
    }

    [GeneratedRegex(@"^[\w][^\s""\\/:*?<>|]*$")]
    private static partial Regex Identifiant();

    [GeneratedRegex(@"^-{20,}$")]
    private static partial Regex Tirets();

    [GeneratedRegex(@"\S+")]
    private static partial Regex Mot();
}
