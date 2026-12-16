using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Hygie.Coeur.Programmes;

namespace Hygie.App;

/// <summary>Icône d'un programme, lue dans son propre fichier. Une image est figée : elle se lit sur un fil et s'affiche sur un autre.</summary>
internal static class IconesProgrammes
{
    private const int Cote = 32;
    private static readonly ConcurrentDictionary<(string, int), ImageSource?> Lues = new();

    public static ImageSource? Lire(ProgrammeInstalle programme)
    {
        var fichier = Environment.ExpandEnvironmentVariables(programme.Icone ?? "");
        return Lire(fichier, programme.RangIcone) ?? Lire(IconeMsi(programme.CleRegistre), 0) ?? Lire(FichierAuNom(programme), 0);
    }

    private static ImageSource? Lire(string? fichier, int rang) =>
        // Un chemin réseau ferait attendre, et dirait à un autre poste qu'on regarde.
        fichier is not { Length: > 0 } || !Path.IsPathFullyQualified(fichier) || fichier.StartsWith(@"\\", StringComparison.Ordinal) || !File.Exists(fichier)
            ? null : Lues.GetOrAdd((fichier.ToLowerInvariant(), rang), _ => Extraire(fichier, rang));

    /// <summary>Un paquet MSI range son icône chez Windows Installer, sous son identifiant écrit à l'envers.</summary>
    private static string? IconeMsi(string cleRegistre)
    {
        if (!Guid.TryParseExact(cleRegistre.Split('\\')[^1], "B", out var id))
            return null;
        var n = id.ToString("N").ToUpperInvariant();
        // Les trois premiers groupes sont retournés en entier ; les huit derniers octets, deux chiffres par deux.
        var serre = string.Concat(n[..8].Reverse()) + string.Concat(n[8..12].Reverse()) + string.Concat(n[12..16].Reverse())
            + string.Concat(Enumerable.Range(8, 8).Select(i => $"{n[2 * i + 1]}{n[2 * i]}"));
        foreach (var (racine, chemin) in new[] { (Registry.LocalMachine, @"SOFTWARE\Classes\Installer\Products\"), (Registry.CurrentUser, @"Software\Microsoft\Installer\Products\") })
            using (var cle = racine.OpenSubKey(chemin + serre))
                if (cle?.GetValue("ProductIcon") is string icone)
                    return icone.Split(',')[0].Trim('"');
        return null;
    }

    /// <summary>D'autres ne déclarent rien : leur exécutable au même nom a la sienne, ou un fichier d'icône attend dans leur dossier.</summary>
    private static string? FichierAuNom(ProgrammeInstalle programme)
    {
        if (programme.DossierInstallation is not { Length: > 0 } dossier || !Path.IsPathFullyQualified(dossier) || !Directory.Exists(dossier))
            return null;
        try
        {
            var nom = Serrer(programme.Nom);
            return Directory.EnumerateFiles(dossier, "*.exe").Take(200)
                .Where(f => Serrer(Path.GetFileNameWithoutExtension(f)) is { Length: >= 3 } n && nom.Contains(n, StringComparison.OrdinalIgnoreCase))
                .MaxBy(f => Path.GetFileName(f).Length) ?? Directory.EnumerateFiles(dossier, "*.ico").FirstOrDefault();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static string Serrer(string texte) => string.Concat(texte.Where(char.IsLetterOrDigit));

    private static BitmapSource? Extraire(string fichier, int rang)
    {
        var icones = new IntPtr[1];
        if (PrivateExtractIcons(fichier, rang, Cote, Cote, icones, null, 1, 0) is 0 or uint.MaxValue || icones[0] == IntPtr.Zero)
            return null;
        try
        {
            var image = Imaging.CreateBitmapSourceFromHIcon(icones[0], Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is COMException or ArgumentException) { return null; }
        finally { DestroyIcon(icones[0]); }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "PrivateExtractIconsW")]
    private static extern uint PrivateExtractIcons(string fichier, int rang, int largeur, int hauteur, [Out] IntPtr[] icones, uint[]? numeros, uint combien, uint options);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr icone);
}
