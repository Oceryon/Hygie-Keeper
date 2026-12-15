using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace Hygie.App;

/// <summary>
/// Suit le réglage clair ou sombre de Windows, y compris quand il change application ouverte. Les
/// contrôles standard prennent le thème Fluent de WPF (ThemeMode) ; nos couleurs sont remplacées ici,
/// d'où DynamicResource dans toutes les vues.
/// </summary>
public static class Theme
{
    private static readonly Dictionary<string, (string Clair, string Sombre)> Couleurs = new()
    {
        ["Fond"] = ("#F4F6FA", "#171A21"),
        ["Carte"] = ("#FFFFFF", "#20242D"),
        ["CarteAlternee"] = ("#F8FAFD", "#252A34"),
        ["Menu"] = ("#16213A", "#10131A"),
        ["MenuSurvol"] = ("#22304F", "#232936"),
        ["Accent"] = ("#2F6FEB", "#3B7BF2"),
        ["AccentFonce"] = ("#2459C4", "#2F6FEB"),
        ["Texte"] = ("#1C2333", "#E8ECF4"),
        ["TexteDiscret"] = ("#5F6B7E", "#A3AEC0"),
        ["Bordure"] = ("#E1E6EF", "#363D4A"),
        ["Alerte"] = ("#B4530A", "#F2A65A"),
        ["FondAlerte"] = ("#FFF4E5", "#3A2C1B"),
        ["Reussite"] = ("#1B7F4B", "#58C48D"),
    };

    public static void Suivre(Application application)
    {
        Appliquer(application);
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
                application.Dispatcher.BeginInvoke(() => Appliquer(application));
        };
    }

    internal static void Appliquer(Application application, bool? impose = null)
    {
        bool sombre = impose ?? EstSombre();
#pragma warning disable WPF0001 // ThemeMode est livré par WPF 9+, encore marqué « à l'essai ».
        var mode = sombre ? ThemeMode.Dark : ThemeMode.Light;
        if (application.ThemeMode != mode)
            application.ThemeMode = mode;
#pragma warning restore WPF0001
        foreach (var (cle, (clair, fonce)) in Couleurs)
        {
            var pinceau = new SolidColorBrush((Color)ColorConverter.ConvertFromString(sombre ? fonce : clair));
            pinceau.Freeze();
            application.Resources[cle] = pinceau;
        }
    }

    private static bool EstSombre()
    {
        using var cle = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return cle?.GetValue("AppsUseLightTheme") is 0;
    }
}
