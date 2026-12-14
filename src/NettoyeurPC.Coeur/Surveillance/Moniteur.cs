using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace NettoyeurPC.Coeur.Surveillance;

/// <summary>Un programme, toutes ses instances réunies (un navigateur en lance des dizaines).</summary>
public sealed record EtatProgramme(string Nom, double Cpu, long Memoire, int Instances);

public sealed record EtatSysteme(double Cpu, long MemoireUtilisee, long MemoireTotale, IReadOnlyList<EtatProgramme> Programmes);

/// <summary>
/// Mesure par échantillonnage : l'usage processeur est la différence de temps processeur entre deux
/// appels, rapportée au temps écoulé et au nombre de cœurs. Le premier appel donne donc 0 %.
/// </summary>
public sealed class Moniteur
{
    private Dictionary<int, TimeSpan> _tempsPrecedents = [];
    private long _instantPrecedent;
    private (ulong Repos, ulong Total) _systemePrecedent;

    public EtatSysteme Mesurer()
    {
        long instant = Stopwatch.GetTimestamp();
        double ecouleMs = _instantPrecedent == 0 ? 0 : Stopwatch.GetElapsedTime(_instantPrecedent, instant).TotalMilliseconds;
        var temps = new Dictionary<int, TimeSpan>();
        var mesures = new List<(string Nom, double Cpu, long Memoire)>();

        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                long memoire;
                try { memoire = p.WorkingSet64; }
                catch (InvalidOperationException) { continue; }
                double cpu = 0;
                try
                {
                    var t = p.TotalProcessorTime;
                    temps[p.Id] = t;
                    if (ecouleMs > 0 && _tempsPrecedents.TryGetValue(p.Id, out var avant))
                        cpu = Math.Max(0, (t - avant).TotalMilliseconds / ecouleMs / Environment.ProcessorCount * 100);
                }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException)
                {
                    // Processus protégé (antivirus, système) : mémoire seulement.
                }
                mesures.Add((p.ProcessName, cpu, memoire));
            }
        }
        _tempsPrecedents = temps;
        _instantPrecedent = instant;

        var programmes = mesures
            .GroupBy(m => m.Nom, StringComparer.OrdinalIgnoreCase)
            .Select(g => new EtatProgramme(g.Key, g.Sum(m => m.Cpu), g.Sum(m => m.Memoire), g.Count()))
            .OrderByDescending(p => p.Cpu).ThenByDescending(p => p.Memoire)
            .ToList();

        double cpuSysteme = 0;
        if (GetSystemTimes(out var repos, out var noyau, out var utilisateur))
        {
            ulong total = noyau + utilisateur; // le temps noyau inclut déjà le repos
            var (reposAvant, totalAvant) = _systemePrecedent;
            if (totalAvant > 0 && total > totalAvant)
                cpuSysteme = 100.0 * (1 - (double)(repos - reposAvant) / (total - totalAvant));
            _systemePrecedent = (repos, total);
        }

        var etatMemoire = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        GlobalMemoryStatusEx(ref etatMemoire);
        return new EtatSysteme(Math.Clamp(cpuSysteme, 0, 100), (long)(etatMemoire.ullTotalPhys - etatMemoire.ullAvailPhys), (long)etatMemoire.ullTotalPhys, programmes);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);
}
