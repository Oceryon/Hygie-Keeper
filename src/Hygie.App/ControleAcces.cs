using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Hygie.App;

/// <summary>
/// Outil de développement, avec <c>--captures … --acces</c> : parcourt la page affichée comme le ferait un lecteur
/// d'écran, puis à la touche Tab. Rend ce qui n'a pas de nom à dire et ce que le clavier n'atteint pas.
/// </summary>
internal static class ControleAcces
{
    private static readonly AutomationControlType[] ANommer =
    [
        AutomationControlType.Button, AutomationControlType.CheckBox, AutomationControlType.RadioButton, AutomationControlType.Edit, AutomationControlType.ComboBox,
        AutomationControlType.List, AutomationControlType.DataGrid, AutomationControlType.TabItem, AutomationControlType.ListItem, AutomationControlType.DataItem,
        AutomationControlType.Slider, AutomationControlType.ProgressBar, AutomationControlType.Hyperlink, AutomationControlType.Tree, AutomationControlType.TreeItem,
    ];

    public static IReadOnlyList<string> Examiner(Window fenetre, FrameworkElement page)
    {
        var defauts = new List<string>();
        Lire(UIElementAutomationPeer.CreatePeerForElement(page) ?? new FrameworkElementAutomationPeer(page), defauts);
        var atteints = Parcourir(fenetre);
        foreach (var c in Descendants(page).OfType<Control>().Where(SeManie).Where(c => !atteints.Any(a => a == c || c is ItemsControl && Ancetres(a).Contains(c))))
            defauts.Add($"hors d'atteinte de Tab : {Decrire(c)}");
        foreach (var a in atteints.Where(a => a is ItemsControl and not (Selector or MenuBase or TreeView) || a.GetType() == typeof(ContentControl) || a is UserControl or ScrollViewer))
            defauts.Add($"arrêt de Tab sans rien à y faire : {Decrire(a)}");
        return defauts.Distinct().ToList();
    }

    // --- Lecteur d'écran ---

    private static void Lire(AutomationPeer pair, List<string> defauts)
    {
        // WPF garde la liste des enfants tant qu'aucun lecteur d'écran ne l'écoute : elle daterait de la page d'avant.
        pair.ResetChildrenCache();
        var genre = pair.GetAutomationControlType();
        var nom = pair.GetName() ?? "";
        // Les barres de défilement et leurs flèches portent un nom donné par WPF, ou n'en ont pas besoin.
        if (genre == AutomationControlType.ScrollBar || pair.IsOffscreen() && genre is not (AutomationControlType.ListItem or AutomationControlType.DataItem))
            return;
        // Une suite de cartes n'est une liste que pour WPF ; ce sont ses lignes qui parlent.
        if (ANommer.Contains(genre) && (pair as UIElementAutomationPeer)?.Owner.GetType() != typeof(ItemsControl) && nom.Trim().Length == 0)
            defauts.Add($"sans nom : {genre} {(pair is UIElementAutomationPeer u ? Decrire(u.Owner) : pair.GetClassName())}");
        // Une ligne sans ToString se lirait « Hygie.App.VuesModeles.ProgrammeVM ».
        if (nom.StartsWith("Hygie.", StringComparison.Ordinal) || nom.StartsWith("System.", StringComparison.Ordinal))
            defauts.Add($"nom de code lu à voix haute : {genre} « {nom} »");
        // La police d'icônes n'a que des caractères à usage privé : rien à dire.
        if (genre is not AutomationControlType.Text && nom.Length > 0 && nom.All(c => c is >= '\uE000' and <= '\uF8FF'))
            defauts.Add($"icône pour tout nom : {genre} U+{(int)nom[0]:X4}");
        foreach (var enfant in pair.GetChildren() ?? [])
            Lire(enfant, defauts);
    }

    // --- Clavier ---

    /// <summary>Ce que la touche Tab visite, en partant du haut de la fenêtre et jusqu'à revenir au début.</summary>
    private static HashSet<DependencyObject> Parcourir(Window fenetre)
    {
        var atteints = new HashSet<DependencyObject>();
        fenetre.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        for (int i = 0; i < 3000; i++)
        {
            if (FocusManager.GetFocusedElement(fenetre) is not UIElement ici || !atteints.Add(ici))
                break;
            ici.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        }
        return atteints;
    }

    /// <summary>
    /// Un bouton, une case, un champ : visible et en service. Dans une liste ou un tableau, on entre par Tab et on se
    /// déplace aux flèches : ses lignes n'ont pas à être des arrêts.
    /// </summary>
    private static bool SeManie(Control c) => c is ButtonBase or TextBox or PasswordBox or ComboBox or Slider or ListBox or DataGrid
        && c is { IsVisible: true, IsEnabled: true, Focusable: true } && c is not (RepeatButton or DataGridColumnHeader or ListBox { Items.Count: 0 } or DataGrid { Items.Count: 0 })
        && !Ancetres(c).Any(a => a is DataGrid or ListBoxItem or ScrollBar or ComboBox or TextBox || a is Control { IsTabStop: true } and ButtonBase);

    private static IEnumerable<DependencyObject> Descendants(DependencyObject racine)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(racine); i++)
        {
            var enfant = VisualTreeHelper.GetChild(racine, i);
            yield return enfant;
            foreach (var plusBas in Descendants(enfant))
                yield return plusBas;
        }
    }

    private static IEnumerable<DependencyObject> Ancetres(DependencyObject o)
    {
        for (var a = VisualTreeHelper.GetParent(o); a is not null; a = VisualTreeHelper.GetParent(a))
            yield return a;
    }

    private static string Decrire(DependencyObject o)
    {
        var infobulle = (o as FrameworkElement)?.ToolTip as string;
        var texte = o is ContentControl { Content: string contenu } ? contenu : Descendants(o).OfType<TextBlock>().FirstOrDefault()?.Text;
        var cadre = Ancetres(o).OfType<UserControl>().FirstOrDefault()?.GetType().Name;
        return $"{o.GetType().Name} « {texte ?? infobulle} » dans {cadre}";
    }
}
