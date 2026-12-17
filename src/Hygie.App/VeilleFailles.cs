using System.IO;
using System.Windows.Threading;
using Hygie.Coeur.Securite;
using Hygie.Coeur.Systeme;
using Windows.Networking.Connectivity;

namespace Hygie.App;

/// <summary>
/// Rafraîchit chaque jour la base de failles, une fois que l'utilisateur l'a demandée. Ce qui touche ce PC est ensuite
/// annoncé par le veilleur « Failles de tes logiciels ».
/// </summary>
internal static class VeilleFailles
{
    private static readonly TimeSpan Chaque = TimeSpan.FromHours(24), Regard = TimeSpan.FromMinutes(30);
    private static readonly SemaphoreSlim Verrou = new(1);
    private static DispatcherTimer? _minuteur;

    /// <summary>Levé dans le fil de la fenêtre quand la base vient de changer.</summary>
    public static event Action? Change;

    public static void Demarrer()
    {
        // Après la recherche d'une nouvelle Hygie : deux téléchargements n'ont pas à se gêner à l'ouverture.
        _minuteur = new DispatcherTimer { Interval = TimeSpan.FromMinutes(6) };
        _minuteur.Tick += async (_, _) =>
        {
            _minuteur.Interval = Regard;
            await RonderAsync();
        };
        _minuteur.Start();
    }

    public static void Arreter() => _minuteur?.Stop();

    private static async Task RonderAsync()
    {
        var source = new BaseFailles();
        if (!Preferences.Lire().ChercherFailles || source.Etat() is not { } etat || DateTime.Now - etat.Fraiche < Chaque && etat.Fraiche <= DateTime.Now)
            return;
        // Après une longue absence, tout est à reprendre : une centaine de mégaoctets ne passent pas par un partage de téléphone.
        if (source.ToutReprendre(DateTime.Now) && EstLimitee())
            return;
        try { await MettreAJourAsync(); }
        // Sans connexion, on réessaiera dans une demi-heure : rien à en dire.
        catch (ErreurBase e) { Suivi.NoterErreur("base de failles", e); }
    }

    /// <exception cref="ErreurBase">La base n'a pas pu être prise ; celle d'avant reste en place.</exception>
    public static async Task<EtatBase> MettreAJourAsync(IProgress<string>? avance = null)
    {
        await Verrou.WaitAsync();
        try
        {
            long depart = System.Diagnostics.Stopwatch.GetTimestamp();
            var etat = await Task.Run(() => new BaseFailles().MettreAJourAsync(DateTime.Now, avance));
            Suivi.NoterDuree("base de failles", $"{etat.Failles} failles", depart);
            Change?.Invoke();
            return etat;
        }
        finally { Verrou.Release(); }
    }

    /// <summary>Vrai si Windows sait que cette connexion est comptée au mégaoctet.</summary>
    private static bool EstLimitee()
    {
        try { return NetworkInformation.GetInternetConnectionProfile()?.GetConnectionCost()?.NetworkCostType is NetworkCostType.Fixed or NetworkCostType.Variable; }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or IOException) { return false; }
    }
}
