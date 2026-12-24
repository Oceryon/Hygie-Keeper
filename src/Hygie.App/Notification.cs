using System.IO;
using System.Security;
using Microsoft.Win32;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace Hygie.App;

/// <summary>
/// Notification Windows (centre de notifications) pour une application non empaquetée : son identifiant
/// d'application (AUMID) est déclaré dans le registre de l'utilisateur, sous
/// HKCU\Software\Classes\AppUserModelId\Hygie, avec le nom et l'icône à afficher. Vérifié sur Windows 11
/// le 14/12/2026 : la notification arrive bien dans l'historique de cet identifiant.
/// </summary>
public static class Notification
{
    public const string Identifiant = "Hygie";

    /// <summary>Affiche titre et texte ; une notification ratée ne doit jamais faire échouer un nettoyage.</summary>
    /// <param name="page">Page à ouvrir si on clique la notification, tant que l'application tourne.</param>
    public static bool Afficher(string titre, string texte, string? page = null)
    {
        Hygie.Coeur.Systeme.Suivi.Noter("notification", texte.Length == 0 ? titre : $"{titre} : {texte}");
        // Un essai automatique ne dérange pas la personne devant l'écran.
        if (Hygie.Coeur.Systeme.Produit.DonneesDEssai)
            return true;
        try
        {
            Declarer();
            // Le journal garde le français ; seul ce qui s'affiche se traduit.
            (titre, texte) = (Hygie.Coeur.Systeme.Langue.T(titre), Hygie.Coeur.Systeme.Langue.T(texte));
            var xml = new XmlDocument();
            xml.LoadXml("<toast><visual><binding template=\"ToastGeneric\">"
                + $"<text>{SecurityElement.Escape(titre)}</text><text>{SecurityElement.Escape(texte)}</text>"
                + "</binding></visual></toast>");
            var notification = new ToastNotification(xml);
            if (page is not null)
                notification.Activated += (_, _) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => (System.Windows.Application.Current as App)?.Ouvrir(page));
            ToastNotificationManager.CreateToastNotifier(Identifiant).Show(notification);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            return false;
        }
    }

    private static void Declarer()
    {
        using var cle = Registry.CurrentUser.CreateSubKey($@"Software\Classes\AppUserModelId\{Identifiant}");
        cle.SetValue("DisplayName", Hygie.Coeur.Systeme.Produit.Nom);
        var icone = Path.Combine(AppContext.BaseDirectory, "Ressources", "Hygie.ico");
        if (File.Exists(icone))
            cle.SetValue("IconUri", icone);
    }
}
