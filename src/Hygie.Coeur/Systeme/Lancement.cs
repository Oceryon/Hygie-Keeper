using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Hygie.Coeur.Systeme;

/// <summary>
/// Lance un programme par le Bureau de Windows, donc avec les droits ordinaires de l'utilisateur, même
/// quand Hygie tourne en administrateur. Sans cela, un programme rouvert hériterait de ces droits.
/// </summary>
public static class Lancement
{
    private const int Bureau = 8;           // SWC_DESKTOP
    private const int AvecObjet = 1;        // SWFO_NEEDDISPATCH

    public static void Ordinaire(string executable, string arguments = "") => Ordinaire(executable, arguments, visible: true);

    private static void Ordinaire(string executable, string arguments, bool visible)
    {
        dynamic shell = ComposantsWindows.Explorateur();
        int fenetre = 0;
        dynamic bureau = shell.Windows().FindWindowSW(0, Type.Missing, Bureau, ref fenetre, AvecObjet)
            ?? throw new InvalidOperationException("Le Bureau de Windows ne répond pas.");
        var dossier = Path.IsPathFullyQualified(executable) ? Path.GetDirectoryName(executable) ?? "" : "";
        bureau.Document.Application.ShellExecute(executable, arguments, dossier, "open", visible ? 1 : 0);
    }

    /// <summary>
    /// Lance une commande sans fenêtre, avec des droits ordinaires, et attend sa fin. Le Bureau ne rend ni code ni
    /// sortie : cmd les écrit dans deux fichiers, celui du code en dernier. Leur contenu n'est que du texte à afficher.
    /// </summary>
    /// <exception cref="TimeoutException">La commande n'a pas fini à temps ; elle continue seule.</exception>
    public static async Task<(int Code, string Sortie)> OrdinaireAsync(string executable, string arguments, TimeSpan limite, CancellationToken jeton = default)
    {
        // cmd remplacerait ces caractères, même entre guillemets.
        if ((executable + arguments).AsSpan().ContainsAny("%!\r\n"))
            throw new InvalidOperationException("Cette commande contient un caractère que Windows interpréterait.");
        var dossier = Directory.CreateTempSubdirectory("hygie-").FullName;
        try
        {
            var sortie = Path.Combine(dossier, "sortie.txt");
            var code = Path.Combine(dossier, "code.txt");
            Ordinaire(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                $"/d /v:on /s /c \"\"{executable}\" {arguments} >\"{sortie}\" 2>&1 & >\"{code}\" echo !errorlevel!\"", visible: false);
            for (long depart = Stopwatch.GetTimestamp(); Stopwatch.GetElapsedTime(depart) < limite;)
            {
                await Task.Delay(300, jeton);
                if (LireSansGener(code) is { } texte && texte.EndsWith('\n') && int.TryParse(texte, out int rendu))
                    return (rendu, LireSansGener(sortie) ?? "");
            }
            throw new TimeoutException($"pas de réponse après {limite.TotalMinutes:0} minutes.");
        }
        finally
        {
            if (!Nettoyage.ExplorateurFichiers.SupprimerDossier(dossier))
                Suivi.Noter("lancement ordinaire", $"{dossier} n'a pas pu être retiré");
        }
    }

    private static string? LireSansGener(string fichier)
    {
        if (!File.Exists(fichier))
            return null;
        try
        {
            using var lecteur = new StreamReader(new FileStream(fichier, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            return lecteur.ReadToEnd();
        }
        catch (IOException) { return null; }
    }

    /// <summary>Ouvre un dossier, un fichier ou une adresse : le navigateur ou le bloc-notes n'ont pas à devenir administrateurs.</summary>
    public static void Ouvrir(string cible, string arguments = "")
    {
        if (Privileges.EstAdministrateur())
            try
            {
                CederPremierPlan();
                SansGeler(() => Ordinaire(cible, arguments));
                return;
            }
            catch (Exception e) when (ErreurWindows.Est(e))
            {
                Suivi.NoterErreur("lancement ordinaire", e);
                // Surtout pas avec ses propres droits : ce qui ouvre ce fichier se choisit dans le registre de l'utilisateur.
                throw new InvalidOperationException($"L'Explorateur de Windows ne répond pas : {cible} n'a pas pu être ouvert.", e);
            }
        // Un navigateur qui se réveille a tenu la fenêtre deux secondes : il s'ouvre donc à part, lui aussi.
        SansGeler(() => Process.Start(new ProcessStartInfo(cible, arguments) { UseShellExecute = true })?.Dispose());
    }

    /// <summary>
    /// L'Explorateur met parfois plusieurs secondes à répondre. On attend un court instant, pour dire une erreur
    /// immédiate ; passé ce délai, la fenêtre reprend la main et l'ouverture se fait quand il voudra.
    /// </summary>
    internal static void SansGeler(Action geste)
    {
        Exception? erreur = null;
        var fil = new Thread(() =>
        {
            try { geste(); }
            catch (Exception e)
            {
                erreur = e;
                Suivi.NoterErreur("lancement ordinaire", e);
            }
        }) { IsBackground = true };
        fil.SetApartmentState(ApartmentState.STA);
        fil.Start();
        if (fil.Join(700) && erreur is { } e)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(e);
    }

    /// <summary>
    /// Lance un programme avec les droits ordinaires de l'utilisateur et rend son processus, pour pouvoir attendre sa
    /// fin. S'il réclame lui-même l'administrateur, c'est Windows qui pose la question.
    /// </summary>
    /// <returns>Nul si l'utilisateur a refusé cette question, ou si le programme a fini trop vite pour être vu.</returns>
    public static int? OrdinaireSuivi(string executable, string arguments)
    {
        const int ElevationRequise = 740;
        int erreur = AvecLesDroitsDuBureau(executable, arguments, out int numero);
        if (erreur == 0)
            return numero;
        if (erreur != ElevationRequise)
            throw new Win32Exception(erreur);
        var deja = Memes().ToHashSet();
        CederPremierPlan();
        Ordinaire(executable, arguments);
        // Le temps de lire la question de Windows et d'y répondre.
        for (long depart = Stopwatch.GetTimestamp(); Stopwatch.GetElapsedTime(depart) < TimeSpan.FromMinutes(2); Thread.Sleep(300))
            if (Memes().FirstOrDefault(n => !deja.Contains(n)) is > 0 and var nouveau)
                return nouveau;
        return null;

        IEnumerable<int> Memes()
        {
            foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(executable)))
                using (p)
                    if (string.Equals(Processus.Chemin(p), executable, StringComparison.OrdinalIgnoreCase))
                        yield return p.Id;
        }
    }

    private static int AvecLesDroitsDuBureau(string executable, string arguments, out int numero)
    {
        const uint Dupliquer = 2, Interroger = 8, Tout = 0x1 | 0x2 | 0x8 | 0x80 | 0x100, EnvironnementUnicode = 0x400;
        numero = 0;
        IntPtr processus = IntPtr.Zero, jeton = IntPtr.Zero, copie = IntPtr.Zero, environnement = IntPtr.Zero;
        try
        {
            if (GetWindowThreadProcessId(GetShellWindow(), out int bureau) == 0)
                throw new InvalidOperationException("Le Bureau de Windows ne répond pas.");
            processus = OpenProcess(0x1000, false, bureau);
            if (processus == IntPtr.Zero || !OpenProcessToken(processus, Dupliquer | Interroger, out jeton)
                || !DuplicateTokenEx(jeton, Tout, IntPtr.Zero, 2, 1, out copie) || !CreateEnvironmentBlock(out environnement, copie, false))
                return Marshal.GetLastWin32Error();
            var depart = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>() };
            if (!CreateProcessWithTokenW(copie, 0, executable, new System.Text.StringBuilder($"\"{executable}\" {arguments}", 32768), EnvironnementUnicode,
                    environnement, Path.GetDirectoryName(executable), ref depart, out var cree))
                return Marshal.GetLastWin32Error();
            CloseHandle(cree.hThread);
            CloseHandle(cree.hProcess);
            numero = cree.dwProcessId;
            return 0;
        }
        finally
        {
            if (environnement != IntPtr.Zero)
                DestroyEnvironmentBlock(environnement);
            foreach (var poignee in new[] { copie, jeton, processus })
                if (poignee != IntPtr.Zero)
                    CloseHandle(poignee);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb;
        public string? lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess, hThread;
        public int dwProcessId, dwThreadId;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr fenetre, out int processus);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(int acces, bool heriter, int id);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr poignee);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr processus, uint acces, out IntPtr jeton);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool DuplicateTokenEx(IntPtr jeton, uint acces, IntPtr securite, int niveau, int genre, out IntPtr copie);

    [DllImport("userenv.dll", SetLastError = true)]
    private static extern bool CreateEnvironmentBlock(out IntPtr bloc, IntPtr jeton, bool heriter);

    [DllImport("userenv.dll")]
    private static extern bool DestroyEnvironmentBlock(IntPtr bloc);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessWithTokenW(IntPtr jeton, uint ouverture, string executable, System.Text.StringBuilder commande, uint options,
        IntPtr environnement, string? dossier, ref STARTUPINFO depart, out PROCESS_INFORMATION cree);

    /// <summary>Laisse la fenêtre qui va s'ouvrir passer devant : lancée par un autre processus, elle clignoterait seulement.</summary>
    internal static void CederPremierPlan() => AllowSetForegroundWindow(-1);

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processus);
}
