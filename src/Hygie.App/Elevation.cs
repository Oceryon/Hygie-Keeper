using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;
using System.Windows;
using Hygie.App.VuesModeles;
using Hygie.Coeur.Systeme;

namespace Hygie.App;

public static class Elevation
{
    /// <summary>Relance l'application en administrateur sur la même page, puis ferme l'instance actuelle. Windows demande l'accord, sauf ouverture en administrateur déjà activée.</summary>
    public static void Relancer() => Relancer(0);

    /// <param name="commandes">Celles qui sont ouvertes sans rien faire d'autre qu'appeler ceci.</param>
    public static void Relancer(int commandes)
    {
        if (!App.AccepterDeFermer(commandes))
            return;
        var page = (Application.Current.MainWindow?.DataContext as FenetrePrincipaleVM)?.PartieCourante.Titre ?? "";
        string[] arguments = [OuvertureAdministrateur.ArgumentApres, $"{Environment.ProcessId}", OuvertureAdministrateur.ArgumentPage, page];
        if (OuvertureAdministrateur.Ouvrir(Environment.ProcessPath!, arguments) || Demander($"{arguments[0]} {arguments[1]} {arguments[2]} \"{page}\"") is not null)
            ((App)Application.Current).Quitter();
    }

    /// <summary>Ferme Hygie et la rouvre sur la même page, avec les mêmes droits : pour ce qui ne se lit qu'à l'ouverture.</summary>
    public static void Rouvrir()
    {
        if (!App.AccepterDeFermer(0))
            return;
        var page = (Application.Current.MainWindow?.DataContext as FenetrePrincipaleVM)?.PartieCourante.Titre ?? "";
        try { Process.Start(OuvertureAdministrateur.Lanceur(Environment.ProcessPath!), [OuvertureAdministrateur.ArgumentApres, $"{Environment.ProcessId}", OuvertureAdministrateur.ArgumentPage, page])?.Dispose(); }
        catch (Win32Exception e) { Suivi.NoterErreur("réouverture", e); return; }
        ((App)Application.Current).Quitter();
    }

    /// <summary>Active ou retire l'ouverture en administrateur ; faux si l'utilisateur ou Windows l'a refusé.</summary>
    public static bool Regler(bool activer)
    {
        var argument = activer ? OuvertureAdministrateur.ArgumentActiver : OuvertureAdministrateur.ArgumentRetirer;
        return Executer($"{argument} {WindowsIdentity.GetCurrent().User}") == 0;
    }

    /// <summary>Lance cet exécutable en administrateur et attend sa fin ; nul si l'accord est refusé.</summary>
    public static int? Executer(string arguments)
    {
        using var processus = Demander(arguments);
        processus?.WaitForExit();
        return processus?.ExitCode;
    }

    private static Process? Demander(string arguments)
    {
        try { return Process.Start(new ProcessStartInfo(OuvertureAdministrateur.Lanceur(Environment.ProcessPath!), arguments) { UseShellExecute = true, Verb = "runas" }); }
        catch (Win32Exception) { return null; }  // refusé dans la fenêtre de Windows : on reste tel quel
    }
}
