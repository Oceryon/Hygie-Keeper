using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Hygie.Coeur.Systeme;

/// <summary>Ce que DISM et le vérificateur de fichiers ont fait.</summary>
/// <param name="AReinstaller">Des fichiers de Windows sont perdus : il ne reste que la réinstallation sur place.</param>
public sealed record Reparation(string Texte, bool AReinstaller);

/// <summary>
/// Outils de Windows qu'Hygie lance plutôt que de les refaire : ils touchent à des zones
/// (magasin de composants WinSxS, points de restauration) où une erreur coûte une réinstallation.
/// </summary>
public static partial class OutilsWindows
{
    /// <summary>Point de restauration du système, demandé en administrateur. Windows n'en crée qu'un par 24 h.</summary>
    public static bool CreerPointDeRestauration(string description) => LancerEnAdmin(@"WindowsPowerShell\v1.0\powershell.exe",
        $"-NoProfile -Command \"{ScriptPointDeRestauration(description)}\"");

    // Les modules de Windows seulement : ceux du profil pourraient porter une commande du même nom.
    /// <summary>Checkpoint-Computer réussit même quand il ne crée rien : on compare le dernier point avant et après.</summary>
    internal static string ScriptPointDeRestauration(string description) =>
        "$env:PSModulePath = $PSHOME + '\\Modules'; $dernier = { (Get-ComputerRestorePoint -ErrorAction SilentlyContinue | Select-Object -Last 1).SequenceNumber }; $avant = & $dernier; "
        + $"Checkpoint-Computer -Description '{description.Replace("'", "''")}' -RestorePointType MODIFY_SETTINGS; $apres = & $dernier; "
        + "if ($apres -and $apres -ne $avant) { Write-Host 'Point de restauration créé.' } "
        + "else { Write-Host 'Aucun point créé : Windows n''en fait qu''un par 24 h, et seulement si la Protection du système est active.' }; Start-Sleep 6";

    /// <summary>Nettoyage de disque de Windows (fichiers système, anciennes mises à jour, Windows.old).</summary>
    public static bool NettoyageDeDisque() => Lancer("cleanmgr.exe", "", admin: false);

    private const string NettoyageComposants = "/online /cleanup-image /startcomponentcleanup";

    /// <summary>
    /// Nettoyage du magasin de composants (WinSxS) par DISM, sans fenêtre : Hygie doit être administrateur. Rend ce qu'il
    /// faut en dire. DISM ne s'interrompt pas : l'arrêter au milieu laisserait le travail à refaire.
    /// </summary>
    public static async Task<string> NettoyerComposantsAsync(IProgress<string> avance)
    {
        if (await Task.Run(DismTravaille))
            return DejaEnCours;
        var lecteur = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
        long avant = lecteur.AvailableFreeSpace;
        using var etape = new Etape("", avance);
        var (code, _) = await ExecuterAsync("dism.exe", NettoyageComposants, SansLimite, avance: etape);
        long gagne = lecteur.AvailableFreeSpace - avant;
        Suivi.Noter("composants", $"DISM a fini par le code 0x{code:X8}, {gagne} octets de plus");
        return CompteRendu(code, gagne, lecteur.Name[..2]);
    }

    /// <summary>
    /// Une réparation a déjà demandé près de deux heures : renoncer avant la fin laisserait DISM travailler sans que
    /// personne ne lise son résultat.
    /// </summary>
    private static readonly TimeSpan SansLimite = Timeout.InfiniteTimeSpan;

    public const string DejaEnCours = "DISM travaille déjà sur les composants de Windows, lancé plus tôt ou par un autre programme. Laisse-le finir avant de recommencer : cela peut dépasser deux heures.";

    /// <summary>
    /// Un DISM lancé avant une fermeture d'Hygie continue sans elle, et un second échouerait. Celui qui ne fait que lire
    /// l'état de Windows ne dure pas, et ne gêne rien.
    /// </summary>
    public static bool DismTravaille()
    {
        try
        {
            using var recherche = new ManagementObjectSearcher("SELECT CommandLine FROM Win32_Process WHERE Name = 'dism.exe'");
            return recherche.Get().Cast<ManagementObject>().Any(p => EstUnTravail(p["CommandLine"] as string));
        }
        catch (Exception e) when (e is ManagementException or COMException or UnauthorizedAccessException) { return false; }
    }

    /// <param name="commande">Nulle quand Windows la cache, faute de droits : dans le doute, il travaille.</param>
    internal static bool EstUnTravail(string? commande) =>
        commande is null || new[] { "/restorehealth", "/startcomponentcleanup" }.Any(c => commande.Contains(c, StringComparison.OrdinalIgnoreCase));

    private const int RedemarrageNecessaire = 3010;  // ERROR_SUCCESS_REBOOT_REQUIRED

    internal static string CompteRendu(int code, long gagne, string lecteur) => unchecked((uint)code) switch
    {
        0 => "Composants nettoyés. " + (gagne >= 50L << 20 ? $"{FormatTaille.Texte(gagne)} de plus sur {lecteur}" : "Il n'y avait presque rien à gagner."),
        RedemarrageNecessaire => "Composants nettoyés. Redémarre le PC pour finir.",
        0x800F0806 => "Windows attend un redémarrage pour finir une mise à jour : redémarre le PC, puis recommence.",  // CBS_E_PENDING
        FichiersIntrouvables or 0x800736B3 or 0x80073712 => $"Des fichiers de Windows manquent, et Windows Update ne les fournit plus (erreur 0x{unchecked((uint)code):X8}).",
        0x80240034 or 0x80246010 or 0x800F0906 or 0x800F0907 => $"Windows Update n'a pas pu fournir les fichiers à remettre (erreur 0x{unchecked((uint)code):X8}). Vérifie la connexion, coupe un VPN s'il y en a un, puis recommence.",
        var autre => $"DISM s'est arrêté sur l'erreur 0x{autre:X8}. Le détail est dans {Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Logs\DISM\dism.log")}.",
    };

    private const uint FichiersIntrouvables = 0x800F081F;  // CBS_E_SOURCE_MISSING

    /// <summary>
    /// Des fichiers de Windows manquent et rien ne les rendra : seule la réinstallation sur place en vient à bout.
    /// 0x800736B3 et 0x80073712 : ERROR_SXS_ASSEMBLY_NOT_FOUND, ERROR_SXS_COMPONENT_STORE_CORRUPT.
    /// </summary>
    internal static bool ComposantsPerdus(int code) => unchecked((uint)code) is FichiersIntrouvables or 0x800736B3 or 0x80073712;

    /// <summary>Le même sans les droits d'administrateur : Windows les demande, dans une fenêtre qui attend une touche à la fin.</summary>
    public static bool NettoyageDesComposants() =>
        LancerEnAdmin("cmd.exe", $"/d /c \"\"{Chemin("dism.exe")}\" {NettoyageComposants} & pause\"");

    private const string RemiseEnEtat = "/online /cleanup-image /restorehealth";

    /// <summary>La même réparation sans fenêtre : Hygie doit être administrateur. Rend ce qu'il faut en dire.</summary>
    /// <param name="avance">Reçoit l'étape en cours, son pourcentage et sa durée.</param>
    public static async Task<Reparation> ReparerWindowsAsync(IProgress<string> avance)
    {
        if (await Task.Run(DismTravaille))
            return new(DejaEnCours, false);
        int code, fin;
        string sortie;
        using (var etape = new Etape("Étape 1 sur 2, les composants", avance))
            (code, _) = await ExecuterAsync("dism.exe", RemiseEnEtat, SansLimite, avance: etape);
        Suivi.Noter("réparation", $"DISM a fini par le code 0x{code:X8}");
        // Même après un échec de DISM : sfc répare ce que le magasin de composants a encore de sain.
        // Seul de son espèce, il écrit en UTF-16 quand on le redirige.
        using (var etape = new Etape("Étape 2 sur 2, les fichiers de Windows", avance))
            (fin, sortie) = await ExecuterAsync("sfc.exe", "/scannow", SansLimite, avance: etape, page: Encoding.Unicode);
        Suivi.Noter("réparation", $"sfc a fini par le code 0x{fin:X8}");
        return Bilan(code, fin, Conclusion(sortie));
    }

    internal static Reparation Bilan(int dism, int sfc, string conclusion)
    {
        var fichiers = conclusion.Length > 0 ? $"Fichiers de Windows : {conclusion}" : $"Le vérificateur de fichiers s'est arrêté sur le code 0x{sfc:X8}.";
        if (dism is 0 or RedemarrageNecessaire)
            return new($"Réparation terminée. Les composants sont en ordre. {fichiers}" + (dism == RedemarrageNecessaire ? " Redémarre le PC pour finir." : ""), false);
        bool perdus = ComposantsPerdus(dism);
        return new($"Les composants n'ont pas pu être réparés. {CompteRendu(dism, 0, "")} {fichiers}"
            + (perdus ? " Ce qui reste à faire : réinstaller Windows sur place (« Ouvrir Récupération »), ce qui garde tes fichiers et tes logiciels." : ""), perdus);
    }

    /// <summary>Ce que sfc écrit après sa dernière ligne d'avancement.</summary>
    internal static string Conclusion(string sortie)
    {
        var lignes = sortie.Split('\r', '\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        return string.Join(" ", lignes.Skip(lignes.FindLastIndex(l => l.Contains('%')) + 1));
    }

    /// <summary>
    /// DISM reste parfois une demi-heure sur le même pourcentage : la durée, elle, avance, et montre que rien n'est figé.
    /// </summary>
    internal sealed class Etape : IProgress<double>, IDisposable
    {
        private readonly string _nom;
        private readonly IProgress<string> _avance;
        private readonly long _depart = Stopwatch.GetTimestamp();
        private readonly Timer _rappel;
        private double _pourcent;

        public Etape(string nom, IProgress<string> avance)
        {
            (_nom, _avance) = (nom, avance);
            var minute = TimeSpan.FromMinutes(1);
            _rappel = new Timer(_ => Dire(), null, minute, minute);
        }

        public void Report(double value)
        {
            Volatile.Write(ref _pourcent, value);
            Dire();
        }

        private void Dire() => _avance.Report(Texte(_nom, Volatile.Read(ref _pourcent), Stopwatch.GetElapsedTime(_depart)));

        internal static string Texte(string nom, double pourcent, TimeSpan duree) =>
            (nom.Length > 0 ? $"{nom} : " : "") + $"{pourcent:0} %" + (duree.TotalMinutes < 1 ? "" : $", depuis {Mots.Duree(duree)}");

        public void Dispose() => _rappel.Dispose();
    }

    /// <summary>
    /// Réparation des fichiers de Windows : DISM remet le magasin de composants d'aplomb depuis Windows Update, puis le
    /// vérificateur de fichiers système (sfc) répare ce qui en dépend, même si DISM a échoué. La fenêtre attend une
    /// touche à la fin.
    /// </summary>
    public static bool ReparationDeWindows() =>
        LancerEnAdmin("cmd.exe", $"/d /c \"\"{Chemin("dism.exe")}\" {RemiseEnEtat} & \"{Chemin("sfc.exe")}\" /scannow & pause\"");

    /// <summary>
    /// Un outil se lance par son chemin entier : par son seul nom, Windows regarderait d'abord dans le registre de
    /// l'utilisateur, où n'importe quel programme peut l'avoir remplacé.
    /// </summary>
    public static string Chemin(string outil) => Path.Combine(Environment.SystemDirectory, outil);

    /// <summary>
    /// Lance un outil de System32 sans fenêtre, avec les droits d'Hygie, et attend sa fin. Sa sortie est lue dans la page
    /// de codes du système, celle qu'emploient pnputil et powercfg quand on la redirige.
    /// </summary>
    /// <param name="limite"><see cref="Timeout.InfiniteTimeSpan"/> pour attendre jusqu'au bout.</param>
    /// <param name="avance">Reçoit le dernier pourcentage écrit par l'outil.</param>
    /// <param name="page">Pour un outil qui n'écrit pas dans la page de codes du système.</param>
    public static async Task<(int Code, string Sortie)> ExecuterAsync(string outil, string arguments, TimeSpan limite, CancellationToken jeton = default, IProgress<double>? avance = null, Encoding? page = null)
    {
        page ??= PageDuSysteme();
        var info = new ProcessStartInfo(Chemin(outil), arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = page,
            StandardErrorEncoding = page,
            WorkingDirectory = Environment.SystemDirectory,
        };
        using var processus = Process.Start(info) ?? throw new InvalidOperationException($"{outil} n'a pas pu être lancé.");
        using var delai = CancellationTokenSource.CreateLinkedTokenSource(jeton);
        delai.CancelAfter(limite);
        var sortie = LireAsync(processus.StandardOutput, avance, delai.Token);
        var erreurs = processus.StandardError.ReadToEndAsync(delai.Token);
        try { await processus.WaitForExitAsync(delai.Token); }
        catch (OperationCanceledException)
        {
            // Un outil bloqué continuerait seul en arrière-plan après l'abandon.
            try { processus.Kill(); }
            catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
            jeton.ThrowIfCancellationRequested();
            throw new TimeoutException($"{outil} n'a pas répondu en {limite.TotalMinutes:0} minutes.");
        }
        return (processus.ExitCode, await sortie + await erreurs);
    }

    /// <summary>Un outil redessine sa barre sur la même ligne : attendre une fin de ligne ne montrerait rien avant la fin.</summary>
    private static async Task<string> LireAsync(StreamReader flux, IProgress<double>? avance, CancellationToken jeton)
    {
        if (avance is null)
            return await flux.ReadToEndAsync(jeton);
        var tout = new StringBuilder();
        var tampon = new char[256];
        int lus;
        while ((lus = await flux.ReadAsync(tampon, jeton)) > 0)
        {
            tout.Append(tampon, 0, lus);
            int debut = Math.Max(0, tout.Length - 2 * tampon.Length);
            if (Pourcentage().Match(tout.ToString(debut, tout.Length - debut)) is { Success: true } dernier)
                avance.Report(double.Parse(dernier.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture));
        }
        return tout.ToString();
    }

    [GeneratedRegex(@"(?<!\d)(\d{1,3}(?:[.,]\d+)?)\s?%", RegexOptions.RightToLeft)]
    private static partial Regex Pourcentage();

    private static Encoding PageDuSysteme()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        try { return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.ANSICodePage); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException) { return Encoding.Latin1; }
    }

    private static bool LancerEnAdmin(string programme, string arguments) => Lancer(programme, arguments, admin: true);

    private static bool Lancer(string programme, string arguments, bool admin)
    {
        try
        {
            Process.Start(new ProcessStartInfo(Chemin(programme), arguments) { UseShellExecute = true, Verb = admin ? "runas" : "", WorkingDirectory = Environment.SystemDirectory });
            return true;
        }
        catch (Win32Exception)
        {
            // Demande d'élévation refusée par l'utilisateur.
            return false;
        }
    }
}
