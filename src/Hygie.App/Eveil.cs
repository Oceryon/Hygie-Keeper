using System.Runtime.InteropServices;

namespace Hygie.App;

/// <summary>Empêche le PC de s'endormir pendant un travail qui dure ; l'écran, lui, peut s'éteindre. À poser et à lever dans le fil de la fenêtre.</summary>
internal sealed class Eveil : IDisposable
{
    private const uint Jusqua = 0x80000000, Systeme = 1;  // ES_CONTINUOUS, ES_SYSTEM_REQUIRED

    private static int _poses;

    public Eveil()
    {
        if (_poses++ == 0)
            SetThreadExecutionState(Jusqua | Systeme);
    }

    public void Dispose()
    {
        if (--_poses == 0)
            SetThreadExecutionState(Jusqua);
    }

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint etat);
}
