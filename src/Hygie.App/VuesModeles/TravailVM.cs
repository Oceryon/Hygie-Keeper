using System.Diagnostics;
using System.Windows.Input;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

/// <summary>Passe un avancement à la fenêtre quelques fois par seconde : un disque rapide en annonce des milliers, et elle ne ferait plus que les écrire.</summary>
internal sealed class Cadence<T>(Action<T> montrer) : IProgress<T>
{
    private static readonly TimeSpan Pas = TimeSpan.FromMilliseconds(150);
    private readonly SynchronizationContext? _fenetre = SynchronizationContext.Current;
    private long _dernier;

    public void Report(T valeur)
    {
        if (_dernier != 0 && Stopwatch.GetElapsedTime(_dernier) < Pas)
            return;
        _dernier = Stopwatch.GetTimestamp();
        if (_fenetre is null)
            montrer(valeur);
        else
            _fenetre.Post(_ => montrer(valeur), null);
    }
}

/// <summary>Un travail qui dure, qui se montre et qui s'arrête : le même bandeau pour toutes les pages qui en ont un.</summary>
public abstract class TravailVM : ObservableObject
{
    private bool _enCours, _alerte;
    private double _part;
    private string _message = "", _avancement = "";
    private CancellationTokenSource? _arret;

    public bool EnCours { get => _enCours; private set { Changer(ref _enCours, value); Signaler(nameof(Libre)); } }
    public bool Libre => !EnCours;

    /// <summary>De 0 à 100.</summary>
    public double Part { get => _part; private set { Changer(ref _part, value); Signaler(nameof(SansMesure)); } }

    /// <summary>Rien à mesurer encore : la barre va et vient.</summary>
    public bool SansMesure => Part <= 0;
    public string Avancement { get => _avancement; private set => Changer(ref _avancement, value); }
    public string Message { get => _message; protected set => Changer(ref _message, value); }
    public bool EstAlerte { get => _alerte; protected set => Changer(ref _alerte, value); }
    public ICommand ArreterCommande { get; }

    protected TravailVM() => ArreterCommande = new Commande(() => _arret?.Cancel(), () => EnCours && _arret is { IsCancellationRequested: false });

    /// <summary>Un avancement arrivé après la fin ne s'écrit pas par-dessus la conclusion.</summary>
    protected void Avancer(double part, string texte)
    {
        if (!EnCours)
            return;
        Part = Math.Clamp(part * 100, 0, 100);
        Avancement = texte;
    }

    /// <param name="travail">Rend la conclusion, et dit si elle alerte.</param>
    protected async Task MenerAsync(string sujet, string debut, Func<CancellationToken, Task<(string Texte, bool Alerte)>> travail)
    {
        if (EnCours)
            return;
        using var arret = _arret = new CancellationTokenSource();
        using var eveil = new Eveil();
        EnCours = true;
        EstAlerte = false;
        (Part, Avancement, Message) = (0, "", debut);
        (string Texte, bool Alerte) fin;
        try { fin = await travail(arret.Token); }
        catch (OperationCanceledException) { fin = ("Arrêté à ta demande.", false); }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            Suivi.NoterErreur(sujet, e);
            fin = (e.Message.Trim(), true);
        }
        _arret = null;
        EnCours = false;
        (Message, EstAlerte) = fin;
        CommandManager.InvalidateRequerySuggested();
    }
}
