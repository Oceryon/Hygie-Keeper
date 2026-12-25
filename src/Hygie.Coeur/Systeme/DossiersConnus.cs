using System.Runtime.InteropServices;

namespace Hygie.Coeur.Systeme;

/// <summary>Documents, Images et les autres, là où Windows dit qu'ils sont : on peut les avoir déplacés.</summary>
public static class DossiersConnus
{
    public static readonly Guid Bureau = new("B4BFCC3A-DB2C-424C-B029-7FE99A87C641"), Documents = new("FDD39AD0-238F-46AF-ADB4-6C85480369C7"), Images = new("33E28130-4E1E-4676-835A-98395C3BC3BB"),
        Videos = new("18989B1D-99B5-455B-841C-AB7C74E4DDFC"), Musique = new("4BD8D571-6D19-48D3-BE97-422220080E43"), Telechargements = new("374DE290-123F-4565-9164-39C4925E467B");

    private const uint ParDefaut = 0x400, SansParent = 0x200, SansVerifier = 0x4000;

    /// <summary>Où il est, qu'il existe ou non ; nul si Windows ne le dit pas.</summary>
    public static string? Lire(Guid dossier) => Demander(dossier, SansVerifier);

    /// <summary>Où il serait sur un Windows neuf.</summary>
    public static string? Origine(Guid dossier) => Demander(dossier, ParDefaut | SansParent | SansVerifier);

    /// <summary>Dit à Windows où il est désormais, et l'annonce aux programmes. Aucun fichier ne bouge.</summary>
    /// <exception cref="IOException">Windows refuse : souvent un PC géré par une entreprise.</exception>
    public static void Definir(Guid dossier, string chemin)
    {
        int code = SHSetKnownFolderPath(dossier, 0, IntPtr.Zero, chemin);
        if (code != 0)
            throw new IOException($"Windows refuse de changer ce dossier de place (0x{code:X8}) : sur le PC d'une entreprise, c'est elle qui en décide.");
    }

    private static string? Demander(Guid dossier, uint options)
    {
        int code = SHGetKnownFolderPath(dossier, options, IntPtr.Zero, out var chemin);
        try { return code == 0 && Marshal.PtrToStringUni(chemin) is { Length: > 0 } lu && Path.IsPathFullyQualified(lu) ? Path.TrimEndingDirectorySeparator(lu) : null; }
        finally { Marshal.FreeCoTaskMem(chemin); }
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid dossier, uint options, IntPtr jeton, out IntPtr chemin);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHSetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid dossier, uint options, IntPtr jeton, string chemin);
}
