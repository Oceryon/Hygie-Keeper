using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.App;

/// <summary>
/// La taille à laquelle Hygie se dessine : celle demandée à Windows (Paramètres › Accessibilité › Taille du texte), ou
/// celle choisie dans les Réglages. Tout grandit ensemble, icônes et espaces compris : un texte seul agrandi sortirait
/// de ses cadres.
/// </summary>
internal static class TailleTexte
{
    private const string Cle = @"Software\Microsoft\Accessibility";

    /// <summary>En pour cent ; 0 suit Windows.</summary>
    public static IReadOnlyList<int> Choix { get; } = [100, 110, 125, 140, 160, 180, 200, 225];

    /// <summary>La place qu'il faut à une page pour rester entière, menu réduit à ses icônes, à la taille de 100 %.</summary>
    public const double LargeurUtile = 740, HauteurUtile = 500;

    /// <summary>En dessous de cette largeur, le menu ne garde que ses icônes.</summary>
    public const double LargeurMenuEntier = 880;

    public static event Action? Change;

    /// <summary>Entre 100 et 225 ; Windows n'écrit rien tant que personne n'y a touché.</summary>
    public static int DeWindows
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(Cle);
            return Math.Clamp(k?.GetValue("TextScaleFactor") as int? ?? 100, 100, 225);
        }
    }

    /// <summary>Pour les captures : impose une taille.</summary>
    internal static int? Imposee { get; set; }

    public static int Voulue => Imposee ?? (Preferences.Lire().Taille is > 0 and var t ? Math.Clamp(t, 100, 225) : DeWindows);

    public static void Choisir(int taille)
    {
        Preferences.Modifier(p => p.Taille = taille);
        Change?.Invoke();
    }

    /// <summary>La taille suivante dans un sens ou dans l'autre, en partant de celle qu'on a sous les yeux.</summary>
    public static int Voisine(int taille, int sens) => sens > 0 ? Choix.FirstOrDefault(c => c > taille, Choix[^1]) : Choix.LastOrDefault(c => c < taille, Choix[0]);

    /// <summary>
    /// Ce que la fenêtre peut montrer sans rien couper : une petite fenêtre grandit moins que demandé, et rattrape le
    /// reste quand on l'agrandit. Jamais plus petit que nature.
    /// </summary>
    public static double Facteur(double largeur, double hauteur, int voulue) => Math.Max(1, Math.Min(voulue / 100d, Math.Min(largeur / LargeurUtile, hauteur / HauteurUtile)));

    /// <summary>Le système annonce ce changement comme les autres réglages d'accessibilité.</summary>
    public static void Suivre(System.Windows.Threading.Dispatcher fil)
    {
        int connue = DeWindows;
        SystemEvents.UserPreferenceChanged += (_, _) => fil.BeginInvoke(() =>
        {
            if (DeWindows == connue)
                return;
            connue = DeWindows;
            Change?.Invoke();
        });
    }
}
