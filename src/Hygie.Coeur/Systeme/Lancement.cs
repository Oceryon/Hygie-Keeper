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
        bureau.Document.Application.ShellExecute(executable, arguments, Path.GetDirectoryName(executable) ?? "", "open", 1);
    }
}
