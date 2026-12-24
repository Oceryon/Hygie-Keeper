using System.Runtime.CompilerServices;

namespace Hygie.Tests;

internal static class FilsDeTravail
{
    /// <summary>
    /// Sur une machine à deux ou quatre cœurs, quelques essais qui attendent suffisent à occuper tous les fils prêts, et .NET
    /// n'en ajoute qu'un ou deux par seconde : les autres essais ratent alors ce qu'ils guettaient (vu chez GitHub le 24/12/2026).
    /// </summary>
    [ModuleInitializer]
    internal static void EnPrevoirAssez()
    {
        ThreadPool.GetMinThreads(out int fils, out int entrees);
        ThreadPool.SetMinThreads(Math.Max(fils, 64), Math.Max(entrees, 64));
    }
}
