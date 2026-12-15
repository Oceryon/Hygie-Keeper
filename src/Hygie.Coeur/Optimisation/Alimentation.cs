using System.Runtime.InteropServices;

namespace Hygie.Coeur.Optimisation;

public sealed record ModeAlimentation(Guid Id, string Nom);

/// <summary>Modes de gestion de l'alimentation, par l'API de Windows (powrprof.dll). Changer de mode n'exige pas l'administrateur.</summary>
public static class Alimentation
{
    private const uint Modes = 16;  // ACCESS_SCHEME

    public static Guid Actif()
    {
        if (PowerGetActiveScheme(IntPtr.Zero, out var pointeur) != 0)
            return Guid.Empty;
        try { return Marshal.PtrToStructure<Guid>(pointeur); }
        finally { LocalFree(pointeur); }
    }

    public static IReadOnlyList<ModeAlimentation> Lister()
    {
        var modes = new List<ModeAlimentation>();
        for (uint i = 0; ; i++)
        {
            var tampon = new byte[16];
            uint taille = 16;
            if (PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, Modes, i, tampon, ref taille) != 0)
                return modes;
            var id = new Guid(tampon);
            modes.Add(new ModeAlimentation(id, Nom(id)));
        }
    }

    public static bool Activer(Guid mode) => PowerSetActiveScheme(IntPtr.Zero, ref mode) == 0;

    private static string Nom(Guid mode)
    {
        uint taille = 0;
        PowerReadFriendlyName(IntPtr.Zero, ref mode, IntPtr.Zero, IntPtr.Zero, null, ref taille);
        var tampon = new byte[Math.Max(taille, 2)];
        return PowerReadFriendlyName(IntPtr.Zero, ref mode, IntPtr.Zero, IntPtr.Zero, tampon, ref taille) == 0
            ? System.Text.Encoding.Unicode.GetString(tampon, 0, (int)taille).TrimEnd('\0')
            : mode.ToString();
    }

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActiveScheme(IntPtr racine, out IntPtr mode);

    [DllImport("powrprof.dll")]
    private static extern uint PowerSetActiveScheme(IntPtr racine, ref Guid mode);

    [DllImport("powrprof.dll")]
    private static extern uint PowerEnumerate(IntPtr racine, IntPtr mode, IntPtr groupe, uint acces, uint rang, byte[] tampon, ref uint taille);

    [DllImport("powrprof.dll")]
    private static extern uint PowerReadFriendlyName(IntPtr racine, ref Guid mode, IntPtr groupe, IntPtr reglage, byte[]? tampon, ref uint taille);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memoire);
}
