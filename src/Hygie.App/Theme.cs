using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.App;

/// <summary>
/// Thème clair ou sombre : celui de Windows, suivi même quand il change application ouverte, ou celui que
/// l'utilisateur impose dans les Réglages. Les contrôles standard prennent le thème Fluent de WPF
/// (ThemeMode) ; nos couleurs sont remplacées ici, d'où DynamicResource dans toutes les vues. Quand Windows est en
/// contraste élevé, ses couleurs passent avant tout : qui l'a choisi en a besoin pour lire.
/// </summary>
public static class Theme
{
    private static readonly Dictionary<string, (string Clair, string Sombre)> Couleurs = new()
    {
        ["Fond"] = ("#F3F6FC", "#0F1522"),
        ["Carte"] = ("#FFFFFF", "#171E2E"),
        ["CarteSurvol"] = ("#EEF3FC", "#202A40"),
        ["Champ"] = ("#FFFFFF", "#121928"),
        ["Piste"] = ("#E3E9F5", "#273250"),
        ["Menu"] = ("#101A33", "#0A0F1A"),
        ["MenuSurvol"] = ("#1B2849", "#151D2E"),
        ["MenuChoisi"] = ("#263C70", "#1B2B4E"),
        ["MenuTexte"] = ("#E6ECF7", "#DCE4F3"),
        ["MenuDiscret"] = ("#93A4C6", "#8795B0"),
        // Accent : textes, icônes et traits. AccentPlein : fond des boutons, sombre assez pour du texte blanc.
        ["Accent"] = ("#2563EB", "#6EA8FF"),
        ["AccentPlein"] = ("#2563EB", "#2F6FEB"),
        ["AccentDoux"] = ("#DFE9FE", "#1D2F55"),
        ["Texte"] = ("#172033", "#E9EEF8"),
        ["TexteDiscret"] = ("#58657C", "#9DABC4"),
        ["Bordure"] = ("#DFE6F2", "#263047"),
        ["BordureForte"] = ("#C2CCDF", "#3A4763"),
        ["Contour"] = ("#75829B", "#7486A8"),
        ["Alerte"] = ("#A34A06", "#F5AC5F"),
        ["FondAlerte"] = ("#FFF5E8", "#2A2118"),
        ["BordureAlerte"] = ("#F4D6AE", "#56421F"),
        ["Reussite"] = ("#15784A", "#4FC98D"),
        ["FondReussite"] = ("#E3F5EB", "#14302A"),
        ["Danger"] = ("#C42B2B", "#C93A3A"),
        // Écrit sur AccentPlein, Danger ou un dégradé.
        ["SurAccent"] = ("#FFFFFF", "#FFFFFF"),
        ["MenuTitre"] = ("#FFFFFF", "#FFFFFF"),
        ["MenuChampSurvol"] = ("#2A3B62", "#2A3B62"),
        // Le fond suffit à montrer ce qui est choisi, sauf en contraste élevé, où il ne change pas.
        ["BordureChoisie"] = ("#00FFFFFF", "#00FFFFFF"),
    };

    /// <summary>
    /// En contraste élevé, Windows ne garantit la lisibilité que par paires : texte sur fenêtre, sélection sur sa couleur.
    /// Tous nos fonds deviennent donc celui de la fenêtre, et ce qui se distinguait par un fond le fait par une bordure.
    /// </summary>
    private static readonly Dictionary<string, Func<Contrastes, Color>> CouleursContraste = new()
    {
        ["Fond"] = c => c.Fenetre, ["Carte"] = c => c.Fenetre, ["CarteSurvol"] = c => c.Fenetre, ["Champ"] = c => c.Fenetre, ["Piste"] = c => c.Fenetre,
        ["Menu"] = c => c.Fenetre, ["MenuSurvol"] = c => c.Fenetre, ["MenuChoisi"] = c => c.Fenetre, ["MenuChampSurvol"] = c => c.Fenetre,
        ["MenuTexte"] = c => c.Texte, ["MenuDiscret"] = c => c.Texte, ["MenuTitre"] = c => c.Texte,
        ["Accent"] = c => c.Lien, ["AccentPlein"] = c => c.Selection, ["AccentDoux"] = c => c.Fenetre, ["SurAccent"] = c => c.SurSelection, ["BordureChoisie"] = c => c.Selection,
        ["Texte"] = c => c.Texte, ["TexteDiscret"] = c => c.Texte, ["Bordure"] = c => c.Texte, ["BordureForte"] = c => c.Texte, ["Contour"] = c => c.Texte,
        ["Alerte"] = c => c.Texte, ["FondAlerte"] = c => c.Fenetre, ["BordureAlerte"] = c => c.Lien,
        ["Reussite"] = c => c.Texte, ["FondReussite"] = c => c.Fenetre, ["Danger"] = c => c.Selection,
    };

    internal sealed record Contrastes(Color Fenetre, Color Texte, Color Selection, Color SurSelection, Color Lien)
    {
        public static Contrastes Windows => new(SystemColors.WindowColor, SystemColors.WindowTextColor, SystemColors.HighlightColor, SystemColors.HighlightTextColor, SystemColors.HotTrackColor);

        /// <summary>« Ciel nocturne », livré avec Windows 11 : pour voir le résultat sans changer l'écran de personne.</summary>
        public static Contrastes Exemple => new(Couleur("#000000"), Couleur("#FFFFFF"), Couleur("#D6B4FD"), Couleur("#2B2B2B"), Couleur("#8080FF"));
    }

    /// <summary>Remplissage des jauges et des graphiques ; du bleu vers le cyan.</summary>
    private static readonly (string Debut, string Fin) Degrade = ("#2F6FEB", "#22B8E6");
    private static readonly (string Debut, string Fin) DegradeAlerte = ("#D9700F", "#F5AC5F");

    /// <summary>Contrôles Fluent qui gardent leur dessin : leurs couleurs rejoignent les nôtres.</summary>
    private static readonly Dictionary<string, string> Fluent = new()
    {
        ["ComboBoxBackground"] = "Champ",
        ["ComboBoxBackgroundPointerOver"] = "CarteSurvol",
        ["ComboBoxBackgroundPressed"] = "CarteSurvol",
        ["ComboBoxBorderBrush"] = "BordureForte",
        ["ComboBoxBorderBrushPointerOver"] = "Contour",
        ["ComboBoxDropDownBackground"] = "Carte",
        ["ComboBoxDropDownBorderBrush"] = "BordureForte",
        ["ComboBoxForeground"] = "Texte",
        ["ComboBoxItemPillFillBrush"] = "Accent",
        ["AccentFillColorDefaultBrush"] = "AccentPlein",
    };

    private static bool? _impose;

    public static bool Sombre { get; private set; }

    /// <summary>Windows est en contraste élevé : ses couleurs remplacent les nôtres.</summary>
    public static bool Contraste { get; private set; }

    /// <summary>Les couleurs viennent de changer : ce qui les a copiées doit les relire.</summary>
    public static event Action? Change;

    public static void Suivre(Application application)
    {
        Choisir(application, Preferences.Lire().Theme);
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is UserPreferenceCategory.Accessibility or UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
                application.Dispatcher.BeginInvoke(() => Appliquer(application, _impose));
        };
    }

    /// <summary>Applique le choix des Réglages : clair, sombre, ou celui de Windows.</summary>
    public static void Choisir(Application application, ChoixTheme choix)
    {
        _impose = choix switch { ChoixTheme.Clair => false, ChoixTheme.Sombre => true, _ => null };
        Appliquer(application, _impose);
    }

    /// <param name="exemple">Pour les captures : un contraste élevé donné, au lieu de celui de Windows.</param>
    internal static void Appliquer(Application application, bool? impose = null, Contrastes? exemple = null)
    {
        var contrastes = exemple ?? (SystemParameters.HighContrast ? Contrastes.Windows : null);
        Contraste = contrastes is not null;
        bool sombre = Sombre = contrastes is { Fenetre: var f } ? f.R + f.G + f.B < 384 : impose ?? EstSombre();
#pragma warning disable WPF0001 // ThemeMode est livré par WPF 9+, encore marqué « à l'essai ».
        var mode = sombre ? ThemeMode.Dark : ThemeMode.Light;
        if (application.ThemeMode != mode)
            application.ThemeMode = mode;
#pragma warning restore WPF0001
        foreach (var (cle, (clair, fonce)) in Couleurs)
            application.Resources[cle] = Fige(new SolidColorBrush(contrastes is null ? Couleur(sombre ? fonce : clair) : CouleursContraste[cle](contrastes)));
        foreach (var (cle, notre) in Fluent)
            application.Resources[cle] = application.Resources[notre];
        if (contrastes is not null)
        {
            application.Resources["Degrade"] = application.Resources["DegradeAlerte"] = application.Resources["AccentPlein"];
            application.Resources["SousCourbe"] = Brushes.Transparent;
        }
        else
        {
            application.Resources["Degrade"] = Fige(new LinearGradientBrush(Couleur(Degrade.Debut), Couleur(Degrade.Fin), 0));
            application.Resources["DegradeAlerte"] = Fige(new LinearGradientBrush(Couleur(DegradeAlerte.Debut), Couleur(DegradeAlerte.Fin), 0));
            // Sous une courbe : la même couleur, qui s'efface vers le bas.
            var haut = Couleur(Degrade.Debut);
            application.Resources["SousCourbe"] = Fige(new LinearGradientBrush(Color.FromArgb(90, haut.R, haut.G, haut.B), Color.FromArgb(0, haut.R, haut.G, haut.B), 90));
        }
        foreach (Window fenetre in application.Windows)
            Habiller(fenetre);
        Change?.Invoke();
    }

    /// <summary>La barre de titre prend la couleur du menu, au lieu du blanc ou du gris de Windows.</summary>
    public static void Habiller(Window fenetre)
    {
        var poignee = new WindowInteropHelper(fenetre).Handle;
        if (poignee == 0 || fenetre.TryFindResource("Menu") is not SolidColorBrush menu || fenetre.TryFindResource("MenuTexte") is not SolidColorBrush texte)
            return;
        int fond = EnWindows(menu.Color), encre = EnWindows(texte.Color);
        // Sans effet avant Windows 11 : la barre garde alors la couleur du système.
        _ = DwmSetWindowAttribute(poignee, CouleurBarre, ref fond, sizeof(int));
        _ = DwmSetWindowAttribute(poignee, CouleurTitre, ref encre, sizeof(int));
    }

    private const int CouleurBarre = 35, CouleurTitre = 36;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint fenetre, int attribut, ref int valeur, int taille);

    private static int EnWindows(Color c) => c.R | c.G << 8 | c.B << 16;

    private static Color Couleur(string code) => (Color)ColorConverter.ConvertFromString(code);

    private static Brush Fige(Brush pinceau)
    {
        pinceau.Freeze();
        return pinceau;
    }

    private static bool EstSombre()
    {
        using var cle = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return cle?.GetValue("AppsUseLightTheme") is 0;
    }
}
