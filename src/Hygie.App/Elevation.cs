using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using Hygie.App.VuesModeles;

namespace Hygie.App;

public static class Elevation
{
    /// <summary>Relance l'application en administrateur (fenêtre UAC) sur la même page, puis ferme l'instance actuelle.</summary>
    public static void Relancer()
    {
        var exe = Environment.ProcessPath;
        if (exe is null)
            return;
        var page = (Application.Current.MainWindow?.DataContext as FenetrePrincipaleVM)?.SectionCourante.Titre ?? "";
        try
        {
            Process.Start(new ProcessStartInfo(exe, $"{InstanceUnique.ArgumentApres} {Environment.ProcessId} {App.ArgumentPage} \"{page}\"")
            {
                UseShellExecute = true,
                Verb = "runas",
            });
            ((App)Application.Current).Quitter();
        }
        catch (Win32Exception)
        {
            // Élévation refusée dans la fenêtre UAC : on reste tel quel.
        }
    }
}
