using System.Runtime.InteropServices;

namespace Hygie.Coeur.Entretien;

/// <summary>Une touche à sa place sur le clavier, en largeurs de touche.</summary>
/// <param name="Code">Son code physique : le même quelle que soit la langue, 0x100 en plus pour une touche étendue.</param>
/// <param name="Nom">Vide pour une lettre ou un signe : la langue du clavier le dit.</param>
public sealed record TouchePhysique(int Code, double X, double Y, double Largeur = 1, double Hauteur = 1, string Nom = "");

/// <summary>
/// Un clavier complet de 105 touches, suivi par le code que la touche envoie et non par la lettre qu'elle écrit : l'essai
/// vaut pour toutes les langues. Un portable en a moins, ce qui n'est pas un défaut.
/// </summary>
public static class ClavierEssai
{
    public const int Echap = 0x01;
    private const int Etendue = 0x100;

    public const double Largeur = 22.5, Hauteur = 6.25;

    public static IReadOnlyList<TouchePhysique> Touches { get; } = Dessiner();

    private static List<TouchePhysique> Dessiner()
    {
        var t = new List<TouchePhysique> { new(Echap, 0, 0, Nom: "Échap") };
        void Rang(double x, double y, params (int Code, double Largeur, string Nom)[] touches)
        {
            foreach (var (code, largeur, nom) in touches)
            {
                t.Add(new(code, x, y, largeur, 1, nom));
                x += largeur;
            }
        }
        (int, double, string) S(int code) => (code, 1, "");
        (int, double, string)[] Suite(int debut, int nombre) => Enumerable.Range(debut, nombre).Select(S).ToArray();

        Rang(2, 0, [.. Enumerable.Range(0, 4).Select(i => (0x3B + i, 1.0, $"F{i + 1}"))]);
        Rang(6.5, 0, [.. Enumerable.Range(0, 4).Select(i => (0x3F + i, 1.0, $"F{i + 5}"))]);
        Rang(11, 0, (0x43, 1, "F9"), (0x44, 1, "F10"), (0x57, 1, "F11"), (0x58, 1, "F12"));
        Rang(15.25, 0, (Etendue | 0x37, 1, "Impr."), (0x46, 1, "Défil."), (0x45, 1, "Pause"));

        Rang(0, 1.25, [S(0x29), .. Suite(0x02, 12), (0x0E, 2, "Retour")]);
        Rang(0, 2.25, [(0x0F, 1.5, "Tab"), .. Suite(0x10, 12)]);
        Rang(0, 3.25, [(0x3A, 1.75, "Verr. maj"), .. Suite(0x1E, 11), S(0x2B)]);
        t.Add(new(0x1C, 13.75, 2.25, 1.25, 2, "Entrée"));
        Rang(0, 4.25, [(0x2A, 1.25, "Maj"), S(0x56), .. Suite(0x2C, 10), (0x36, 2.75, "Maj")]);
        Rang(0, 5.25, (0x1D, 1.25, "Ctrl"), (Etendue | 0x5B, 1.25, "Windows"), (0x38, 1.25, "Alt"), (0x39, 6.25, "Espace"), (Etendue | 0x38, 1.25, "Alt Gr"), (Etendue | 0x5C, 1.25, "Windows"),
            (Etendue | 0x5D, 1.25, "Menu"), (Etendue | 0x1D, 1.25, "Ctrl"));

        Rang(15.25, 1.25, (Etendue | 0x52, 1, "Inser"), (Etendue | 0x47, 1, "Début"), (Etendue | 0x49, 1, "Page ↑"));
        Rang(15.25, 2.25, (Etendue | 0x53, 1, "Suppr"), (Etendue | 0x4F, 1, "Fin"), (Etendue | 0x51, 1, "Page ↓"));
        Rang(16.25, 4.25, (Etendue | 0x48, 1, "↑"));
        Rang(15.25, 5.25, (Etendue | 0x4B, 1, "←"), (Etendue | 0x50, 1, "↓"), (Etendue | 0x4D, 1, "→"));

        Rang(18.5, 1.25, (Etendue | 0x45, 1, "Verr. num"), (Etendue | 0x35, 1, "/"), (0x37, 1, "*"), (0x4A, 1, "-"));
        Rang(18.5, 2.25, (0x47, 1, "7"), (0x48, 1, "8"), (0x49, 1, "9"));
        Rang(18.5, 3.25, (0x4B, 1, "4"), (0x4C, 1, "5"), (0x4D, 1, "6"));
        Rang(18.5, 4.25, (0x4F, 1, "1"), (0x50, 1, "2"), (0x51, 1, "3"));
        Rang(18.5, 5.25, (0x52, 2, "0"), (0x53, 1, "."));
        t.Add(new(0x4E, 21.5, 2.25, 1, 2, "+"));
        t.Add(new(Etendue | 0x1C, 21.5, 4.25, 1, 2, "Entrée"));
        return t;
    }

    /// <summary>Le code physique que porte un message de clavier de Windows : bits 16 à 23, et 24 pour une touche étendue.</summary>
    public static int DuMessage(long lParam) => (int)(lParam >> 16 & 0xFF) | ((lParam >> 24 & 1) != 0 ? Etendue : 0);

    /// <summary>Le nombre de fois qu'une touche tenue s'est répétée se lit au bit 30 : elle était déjà enfoncée.</summary>
    public static bool EstRepetee(long lParam) => (lParam >> 30 & 1) != 0;

    /// <summary>Ce que la touche écrit avec le clavier choisi dans Windows ; son nom sinon.</summary>
    public static string Libelle(TouchePhysique touche)
    {
        if (touche.Nom.Length > 0)
            return touche.Nom;
        var tampon = new char[32];
        int n = GetKeyNameText((touche.Code & 0xFF) << 16 | (touche.Code & Etendue) << 16, tampon, tampon.Length);
        if (n is > 0 and <= 2)
            return new(tampon, 0, n);
        // « ACCENT CIRCONFLEXE » ne tient pas sur une touche ; le signe, si. Le bit de poids fort dit qu'elle attend la suivante.
        char signe = (char)(MapVirtualKey(MapVirtualKey((uint)touche.Code & 0xFF, 1), 2) & 0x7FFF);
        return signe > ' ' ? $"{signe}" : n > 0 ? new(tampon, 0, n) : "?";
    }

    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
    private static extern uint MapVirtualKey(uint code, uint sens);

    [DllImport("user32.dll", EntryPoint = "GetKeyNameTextW")]
    private static extern int GetKeyNameText(int lParam, [Out, MarshalAs(UnmanagedType.LPArray)] char[] texte, int taille);
}
