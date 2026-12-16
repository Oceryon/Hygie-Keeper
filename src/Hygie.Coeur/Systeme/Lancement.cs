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
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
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
            try { Directory.Delete(dossier, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Suivi.NoterErreur("lancement ordinaire", e); }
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
                Ordinaire(cible, arguments);
                return;
            }
            catch (Exception e) when (e is COMException or InvalidOperationException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
            {
                Suivi.NoterErreur("lancement ordinaire", e);
            }
        Process.Start(new ProcessStartInfo(cible, arguments) { UseShellExecute = true })?.Dispose();
    }

    /// <summary>Laisse la fenêtre qui va s'ouvrir passer devant : lancée par un autre processus, elle clignoterait seulement.</summary>
    internal static void CederPremierPlan() => AllowSetForegroundWindow(-1);

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processus);
}
