using System.Diagnostics;
using System.Runtime.InteropServices;
using Hygie.Coeur.Supervision;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Surveillance;

/// <summary>
/// Attend que personne ne se serve du PC. Le Planificateur sait le faire, mais il arrête la tâche dès que quelqu'un
/// revient : couper un installateur au milieu abîme le logiciel. Ici, une fois commencé, le passage va au bout.
/// </summary>
public static class PcLibre
{
    private static readonly TimeSpan Calme = TimeSpan.FromMinutes(10), Pause = TimeSpan.FromSeconds(30);

    /// <param name="attendre">Attend cette durée ; faux s'il faut renoncer.</param>
    /// <param name="occupe">Pour les essais ; par défaut, ce que Windows en dit.</param>
    /// <returns>Faux si l'on a dû renoncer. Vrai si le PC est libre, ou si l'on a assez attendu.</returns>
    public static bool Attendre(TimeSpan patience, Func<TimeSpan, bool> attendre, Func<bool>? occupe = null, Func<TimeSpan>? ecoule = null)
    {
        var montre = Stopwatch.StartNew();
        occupe ??= Occupe;
        ecoule ??= () => montre.Elapsed;
        while (occupe())
        {
            if (ecoule() >= patience)
            {
                Suivi.Noter("mises à jour", $"le PC a servi sans arrêt depuis {Mots.Duree(patience)} : le passage commence quand même");
                return true;
            }
            if (!attendre(Pause))
                return false;
        }
        return true;
    }

    /// <summary>Un geste récent, ou un plein écran : une manette et un film ne passent pas pour des gestes.</summary>
    private static bool Occupe() => MesuresCommunes.SansGeste() < Calme || PleinEcran();

    /// <summary>Un jeu, un film ou une présentation tient l'écran.</summary>
    public static bool PleinEcran() => SHQueryUserNotificationState(out int etat) == 0 && etat is Occupee or JeuPleinEcran or Presentation;

    private const int Occupee = 2, JeuPleinEcran = 3, Presentation = 4;

    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int etat);
}
