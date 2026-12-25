using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Hygie.Coeur.Systeme;

/// <summary>
/// Comparaisons de chemins partagées par les modules qui suppriment. « C:\ » garde son séparateur
/// quand on veut le lui retirer : ajouter le sien à la main donne « C:\\ », que rien ne commence.
/// </summary>
public static class Chemins
{
    /// <summary>Le dossier suivi d'un séparateur et d'un seul, racine de lecteur comprise.</summary>
    public static string Prefixe(string dossier) =>
        Path.EndsInDirectorySeparator(dossier) ? dossier : dossier + Path.DirectorySeparatorChar;

    /// <summary>Vrai si le chemin est ce dossier ou se trouve dedans.</summary>
    public static bool EstDans(string chemin, string dossier) =>
        Prefixe(chemin).StartsWith(Prefixe(dossier), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Chemin tapé ou collé : sans les guillemets de « Copier en tant que chemin », variables remplacées, et
    /// « C: » compris comme la racine du lecteur (pour Windows, c'est le dossier courant de ce lecteur).
    /// </summary>
    public static string Saisi(string texte)
    {
        var net = Environment.ExpandEnvironmentVariables(texte.Trim().Trim('"').Trim());
        return net is [var lettre, ':'] && char.IsAsciiLetter(lettre) ? net + Path.DirectorySeparatorChar : net;
    }

    public static bool Egaux(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);

    private static readonly Environment.SpecialFolder[] Speciaux =
    [
        Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
        Environment.SpecialFolder.CommonProgramFiles, Environment.SpecialFolder.CommonProgramFilesX86,
        Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.CommonDesktopDirectory, Environment.SpecialFolder.CommonDocuments,
        Environment.SpecialFolder.CommonPictures, Environment.SpecialFolder.CommonMusic, Environment.SpecialFolder.CommonVideos,
        Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments,
        Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.MyVideos,
        Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData,
    ];

    /// <summary>Dossiers personnels et communs de Windows : leur contenu se traite, jamais eux.</summary>
    public static IReadOnlyList<string> Proteges { get; private set; } = Lister();

    /// <summary>À refaire dès que l'un d'eux a changé de place : c'est le nouveau qu'il faut protéger.</summary>
    public static void Relire() => Proteges = Lister();

    private static List<string> Lister() => Speciaux.Select(Environment.GetFolderPath).Append(DossiersConnus.Lire(DossiersConnus.Telechargements) ?? "")
        .Where(Path.IsPathFullyQualified).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// Vrai si agir sur tout ce dossier emporterait un dossier protégé : il en est un, il en contient un
    /// (C:\Users, AppData) ou c'est une racine de lecteur.
    /// </summary>
    public static bool EmporteUnProtege(string dossier)
    {
        var complet = Path.GetFullPath(dossier);
        return Egaux(Path.GetPathRoot(complet) ?? "", complet) || Proteges.Any(p => EstDans(p, complet));
    }
}

/// <summary>
/// Identité d'un fichier sur son volume. Deux noms peuvent désigner le même contenu (liens physiques) :
/// écraser l'un détruit l'autre, et en supprimer un ne libère rien.
/// </summary>
public readonly record struct IdentiteFichier(uint Volume, ulong Numero, uint Noms)
{
    /// <summary>Nul si le fichier ne s'ouvre pas ou si son volume ne le dit pas.</summary>
    public static IdentiteFichier? Lire(string chemin)
    {
        try
        {
            // Aucun droit demandé sur le contenu : un fichier ouvert ailleurs répond quand même.
            using var fichier = CreateFile(chemin, 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero);
            return fichier.IsInvalid ? null : Lire(fichier);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    public static IdentiteFichier? Lire(SafeFileHandle fichier) => GetFileInformationByHandle(fichier, out var i)
        ? new IdentiteFichier(i.Volume, ((ulong)i.NumeroHaut << 32) | i.NumeroBas, i.Noms) : null;

    [StructLayout(LayoutKind.Sequential)]
    private struct BY_HANDLE_FILE_INFORMATION
    {
        public uint Attributs;
        public System.Runtime.InteropServices.ComTypes.FILETIME Creation, Acces, Ecriture;
        public uint Volume, TailleHaute, TailleBasse, Noms, NumeroHaut, NumeroBas;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
    private static extern SafeFileHandle CreateFile(string nom, uint acces, uint partage, IntPtr securite, uint creation, uint options, IntPtr modele);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle fichier, out BY_HANDLE_FILE_INFORMATION informations);
}
