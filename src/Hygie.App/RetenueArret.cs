using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Hygie.Coeur.Systeme;

namespace Hygie.App;

/// <summary>
/// Demande à Windows de ne pas s'éteindre sans prévenir : il affiche la raison, et l'utilisateur choisit d'attendre
/// ou d'éteindre quand même. À poser et à lever dans le fil de la fenêtre.
/// </summary>
internal sealed class RetenueArret : IDisposable
{
    private const int DemandeDeFin = 0x0011;      // WM_QUERYENDSESSION
    private const long Imperatif = 0x40000000;    // ENDSESSION_CRITICAL

    private static int _posees;

    private readonly HwndSource _source;
    private bool _levee;

    /// <summary>Deux travaux peuvent se croiser : la fin du premier ne libère pas le second.</summary>
    public static bool EnCours => _posees > 0;

    /// <summary>Rend nul s'il n'y a pas de fenêtre : Windows n'aurait rien à montrer.</summary>
    public static RetenueArret? Poser(string raison) => Application.Current.MainWindow is { } fenetre
        && HwndSource.FromHwnd(new WindowInteropHelper(fenetre).Handle) is { } source ? new RetenueArret(source, raison) : null;

    private RetenueArret(HwndSource source, string raison)
    {
        _source = source;
        _posees++;
        source.AddHook(Repondre);
        ShutdownBlockReasonCreate(source.Handle, raison);
    }

    private static IntPtr Repondre(IntPtr fenetre, int message, IntPtr w, IntPtr l, ref bool traite)
    {
        if (message != DemandeDeFin || (l.ToInt64() & Imperatif) != 0)
            return IntPtr.Zero;
        Suivi.Noter("session", "Windows veut se fermer pendant des mises à jour : l'utilisateur doit choisir");
        traite = true;
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_levee)
            return;
        _levee = true;
        _posees--;
        if (_source.IsDisposed)
            return;
        _source.RemoveHook(Repondre);
        if (!EnCours)
            ShutdownBlockReasonDestroy(_source.Handle);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool ShutdownBlockReasonCreate(IntPtr fenetre, string raison);

    [DllImport("user32.dll")]
    private static extern bool ShutdownBlockReasonDestroy(IntPtr fenetre);
}
