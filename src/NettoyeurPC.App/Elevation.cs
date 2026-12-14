using System.ComponentModel;
using System.Diagnostics;
using System.Windows;

namespace NettoyeurPC.App;

public static class Elevation
{
    /// <summary>Relance l'application en administrateur (fenêtre UAC), puis ferme l'instance actuelle.</summary>
    public static void Relancer()
    {
        var exe = Environment.ProcessPath;
        if (exe is null)
            return;
        try
        {
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas" });
            Application.Current.Shutdown();
        }
        catch (Win32Exception)
        {
            // Élévation refusée dans la fenêtre UAC : on reste tel quel.
        }
    }
}
