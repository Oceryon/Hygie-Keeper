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

    public static void Ordinaire(string executable, string arguments = "")
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        int fenetre = 0;
        dynamic bureau = shell.Windows().FindWindowSW(0, Type.Missing, Bureau, ref fenetre, AvecObjet)
            ?? throw new InvalidOperationException("Le Bureau de Windows ne répond pas.");
        var dossier = Path.IsPathFullyQualified(executable) ? Path.GetDirectoryName(executable) ?? "" : "";
        bureau.Document.Application.ShellExecute(executable, arguments, dossier, "open", 1);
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
