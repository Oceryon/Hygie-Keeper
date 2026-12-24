using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Threading;
using Hygie.Coeur.Systeme;

namespace Hygie.App;

/// <summary>Ce que le suivi détaillé tient de la fenêtre : clics, questions posées, gels, mémoire.</summary>
internal static class SuiviFenetre
{
    private static readonly TimeSpan Battement = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan BattementCache = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Gel = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan EntreDeuxEtats = TimeSpan.FromMinutes(10);

    /// <summary>Dernière chose demandée, pour nommer la commande qui en découle.</summary>
    public static string Action { get; set; } = "ouverture";

    /// <summary>Se branche une fois pour toutes : chaque écouteur se tait quand le suivi est arrêté.</summary>
    public static void Brancher(Application application)
    {
        EventManager.RegisterClassHandler(typeof(ButtonBase), ButtonBase.ClickEvent, new RoutedEventHandler(Clic), handledEventsToo: true);
        EventManager.RegisterClassHandler(typeof(MenuItem), MenuItem.ClickEvent, new RoutedEventHandler(Clic), handledEventsToo: true);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
                Suivi.NoterErreur("arrêt brutal", ex);
        };
        TaskScheduler.UnobservedTaskException += (_, e) => Suivi.NoterErreur("tâche de fond", e.Exception);

        // Ce minuteur bat dans le fil de la fenêtre : s'il prend du retard, c'est qu'elle ne répondait plus.
        // Rangée dans la zone, personne ne l'attend : il ralentit pour ne pas réveiller le processeur.
        var lenteurs = new LenteursFenetre();
        long dernier = Stopwatch.GetTimestamp(), etat = dernier;
        var minuteur = new DispatcherTimer(DispatcherPriority.Input, application.Dispatcher) { Interval = Battement };
        minuteur.Tick += (_, _) =>
        {
            var ecart = Stopwatch.GetElapsedTime(dernier);
            dernier = Stopwatch.GetTimestamp();
            var retard = ecart - minuteur.Interval;
            minuteur.Interval = Suivi.Actif && application.MainWindow?.IsVisible == true ? Battement : BattementCache;
            if (Suivi.Actif)
                lenteurs.Brancher(application.Dispatcher);
            if (retard > Gel)
                Suivi.Noter("gel", $"fenêtre sans réponse pendant {retard.TotalSeconds:0.0} s, après « {Action} »"
                    + $", {lenteurs.Expliquer(retard)}" + (ecart.TotalMinutes > 2 ? " (ou PC en veille)" : ""), Suivi.Lent);
            lenteurs.Repartir();
            if (Stopwatch.GetElapsedTime(etat) < EntreDeuxEtats)
                return;
            etat = dernier;
            Suivi.Etat();
        };
        minuteur.Start();
    }

    private static void Clic(object emetteur, RoutedEventArgs e)
    {
        // Les flèches de défilement et celle d'une liste déroulante ne sont pas des choix de l'utilisateur.
        if (!Suivi.Actif || emetteur is RepeatButton || emetteur is FrameworkElement { TemplatedParent: ComboBox } || !ReferenceEquals(emetteur, e.OriginalSource))
            return;
        Action = Nom((FrameworkElement)emetteur);
        var etat = emetteur switch
        {
            ToggleButton t => t.IsChecked == true ? " : coché" : " : décoché",
            MenuItem { IsCheckable: true } m => m.IsChecked ? " : coché" : " : décoché",
            _ => "",
        };
        Suivi.Noter("clic", $"« {Action} »{etat}");
    }

    /// <summary>Ce qui est écrit dessus, sinon le nom lu par les lecteurs d'écran, l'infobulle ou la commande.</summary>
    private static string Nom(FrameworkElement element)
    {
        var contenu = element is HeaderedItemsControl menu ? menu.Header : (element as ContentControl)?.Content;
        // Une icône est un caractère de la zone privée d'Unicode : à l'écrit, elle ne se voit pas.
        if (contenu is string { Length: > 0 } texte && !texte.All(c => c is >= '\uE000' and <= '\uF8FF'))
            return texte;
        if (!Suivi.Discret)
        {
            if (AutomationProperties.GetName(element) is { Length: > 0 } nom)
                return nom;
            if (element.ToolTip is string { Length: > 0 } bulle)
                return bulle;
        }
        var propriete = element is ToggleButton ? ToggleButton.IsCheckedProperty : ButtonBase.CommandProperty;
        return BindingOperations.GetBindingExpression(element, propriete)?.ParentBinding.Path?.Path ?? element.GetType().Name;
    }
}

/// <summary>
/// Remplace celui de WPF dans toute l'application (même nom, trouvé en premier) : la question et sa réponse
/// entrent dans le suivi, en français, et s'affichent dans la langue d'Hygie, sans que chaque page ait à y penser.
/// </summary>
internal static class MessageBox
{
    public static MessageBoxResult Show(string texte, string titre, MessageBoxButton boutons, MessageBoxImage image,
        MessageBoxResult parDefaut = MessageBoxResult.None)
    {
        Suivi.Noter("question", Suivi.Discret ? titre : $"{titre} : {texte}");
        var reponse = System.Windows.MessageBox.Show(Langue.T(texte), Langue.T(titre), boutons, image, parDefaut);
        Suivi.Noter("réponse", $"{titre} : {reponse}");
        return reponse;
    }
}
