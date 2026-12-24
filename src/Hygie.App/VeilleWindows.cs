using System.Windows.Threading;
using Hygie.Coeur.Entretien;
using Hygie.Coeur.Systeme;

namespace Hygie.App;

/// <summary>
/// Note chaque semaine l'état du PC, et prévient quand Windows a changé de version : le délai pour revenir en arrière court
/// déjà, et personne ne l'annonce.
/// </summary>
internal static class VeilleWindows
{
    private static readonly TimeSpan Regard = TimeSpan.FromHours(3);
    private static DispatcherTimer? _minuteur;

    public static void Demarrer()
    {
        // Lire l'état du PC prend quelques secondes de disque : pas pendant l'ouverture de la session.
        _minuteur = new DispatcherTimer { Interval = TimeSpan.FromMinutes(9) };
        _minuteur.Tick += async (_, _) =>
        {
            _minuteur.Interval = Regard;
            try
            {
                if (await Task.Run(() => VersionWindows.Suivre(DateTime.Now)) is var (avant, apres, retour))
                    Notification.Afficher($"Windows est passé de {avant} à {apres}", "Clique ici pour voir ce qui a changé." + (retour is { } r ? $" Retour en arrière possible jusqu'au {r:dd/MM}." : ""), VersionWindows.Page);
            }
            catch (Exception e) when (ErreurWindows.Est(e)) { Suivi.NoterErreur("version de Windows", e); }
        };
        _minuteur.Start();
    }

    public static void Arreter() => _minuteur?.Stop();
}
