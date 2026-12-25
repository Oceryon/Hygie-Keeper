using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Hygie.App.VuesModeles;
using Hygie.Coeur.Systeme;

namespace Hygie.App;

/// <summary>
/// Une rangée d'onglets et son bouton « Plus ». Windows n'annonce d'une rangée que ses onglets : sans cette classe, un
/// lecteur d'écran ne saurait pas que ce bouton existe.
/// </summary>
public sealed class OngletsRepliables : TabControl
{
    public OngletsRepliables()
    {
        SetResourceReference(StyleProperty, typeof(TabControl));
        Plus.Suivre(this);
    }

    internal Button? Bouton => GetTemplateChild("PART_Plus") as Button;

    protected override AutomationPeer OnCreateAutomationPeer() => new Pair(this);

    private sealed class Pair(OngletsRepliables rangee) : TabControlAutomationPeer(rangee)
    {
        protected override List<AutomationPeer> GetChildrenCore()
        {
            var enfants = base.GetChildrenCore() ?? [];
            if (rangee.Bouton is { IsVisible: true } bouton && CreatePeerForElement(bouton) is { } pair)
                enfants.Add(pair);
            return enfants;
        }
    }
}

/// <summary>
/// Le bouton « Plus » d'une rangée d'onglets : il porte ceux qu'on n'ouvre jamais, et ceux qu'on a rangés soi-même. L'onglet
/// ouvert se voit toujours, d'où qu'on y vienne.
/// </summary>
public static class Plus
{
    /// <summary>À poser une fois ; la source de données de la rangée dit de quelle page il s'agit.</summary>
    public static void Suivre(TabControl rangee) => _ = new Rangee(rangee);

    /// <summary>Ce qu'écrit le bouton : « Plus (3) » ; vide, il disparaît.</summary>
    public static readonly DependencyProperty TexteProperty = DependencyProperty.RegisterAttached("Texte", typeof(string), typeof(Plus), new PropertyMetadata(""));

    public static string GetTexte(DependencyObject o) => (string)o.GetValue(TexteProperty);
    public static void SetTexte(DependencyObject o, string valeur) => o.SetValue(TexteProperty, valeur);

    public static RoutedUICommand Ouvrir { get; } = new("Plus", "Plus", typeof(Plus));

    /// <summary>Un réglage a changé : les rangées à l'écran se relisent.</summary>
    public static event Action? Change;

    public static void Relire() => Change?.Invoke();

    /// <summary>Change un réglage des onglets, puis relit les rangées. Un fichier occupé laisse tout en l'état.</summary>
    internal static void Regler(Action<Preferences> changement)
    {
        if (Demonstration.Active)
            return;
        try { Preferences.Modifier(changement); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Suivi.NoterErreur("onglets", e); }
        Relire();
    }

    private sealed class Rangee
    {
        private readonly TabControl _rangee;
        private Section? _page;

        public Rangee(TabControl rangee)
        {
            _rangee = rangee;
            rangee.CommandBindings.Add(new CommandBinding(Ouvrir, (_, e) => MontrerPlus(e.OriginalSource as FrameworkElement ?? rangee)));
            rangee.ContextMenuOpening += ClicDroit;
            rangee.DataContextChanged += (_, _) => Attacher();
            // Les onglets d'une liste naissent au moment de se placer : les replier là évite de les voir passer.
            rangee.ItemContainerGenerator.StatusChanged += (_, _) =>
            {
                if (rangee.ItemContainerGenerator.Status == GeneratorStatus.ContainersGenerated)
                    Appliquer();
            };
            rangee.Loaded += (_, _) =>
            {
                Change -= Appliquer;
                Change += Appliquer;
                Attacher();
            };
            rangee.Unloaded += (_, _) =>
            {
                Change -= Appliquer;
                Detacher();
            };
        }

        private void Detacher()
        {
            if (_page is not null)
                _page.PropertyChanged -= PageChange;
            _page = null;
        }

        private void Attacher()
        {
            Detacher();
            _page = _rangee.DataContext as Section;
            if (_page is not null)
                _page.PropertyChanged += PageChange;
            Appliquer();
        }

        private void PageChange(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(Section.Onglet) or nameof(Section.Compte) or nameof(Section.Comptes))
                Appliquer();
        }

        private static bool Attend(Section page, int rang) => page is PageReunie r ? r.Volets[rang].Compte.Length > 0 : rang < page.Comptes.Count && page.Comptes[rang].Length > 0;

        private List<int> Replies(Section page)
        {
            if (Demonstration.Active)
                return [];
            var p = Preferences.Lire();
            return Enumerable.Range(0, page.Onglets.Count).Where(i => i != page.Onglet && OngletsReplies.EstReplie(p, page.Titre, page.Onglets, i, Attend(page, i), DateTime.Now)).ToList();
        }

        private void Appliquer()
        {
            // Une page réunie remplit sa rangée après coup : elle peut encore porter les onglets d'une autre.
            if (_page is not { } page || _rangee.Items.Count != page.Onglets.Count)
                return;
            var replies = Replies(page);
            for (int i = 0; i < page.Onglets.Count; i++)
                if (_rangee.ItemContainerGenerator.ContainerFromIndex(i) is TabItem onglet)
                    onglet.Visibility = replies.Contains(i) ? Visibility.Collapsed : Visibility.Visible;
            var texte = replies.Count == 0 ? "" : Langue.T($"Plus ({replies.Count})");
            if (texte == GetTexte(_rangee))
                return;
            SetTexte(_rangee, texte);
            // Le bouton paraît ou s'en va à la prochaine mise en place : ce qui est annoncé se relit après.
            _rangee.Dispatcher.InvokeAsync(() => UIElementAutomationPeer.FromElement(_rangee)?.ResetChildrenCache(), System.Windows.Threading.DispatcherPriority.Background);
        }

        private void MontrerPlus(FrameworkElement bouton)
        {
            if (_page is not { } page)
                return;
            var menu = new ContextMenu { PlacementTarget = bouton, Placement = PlacementMode.Bottom };
            foreach (int i in Replies(page))
                menu.Items.Add(Ligne(page.Onglets[i], () => page.Onglet = i));
            menu.Items.Add(new Separator());
            menu.Items.Add(Ligne("Toujours montrer tous les onglets", () => Regler(p => p.TousLesOnglets = true)));
            menu.IsOpen = true;
        }

        private void ClicDroit(object sender, ContextMenuEventArgs e)
        {
            if (_page is not { } page || Onglet(e.OriginalSource as DependencyObject) is not { } onglet)
                return;
            int rang = _rangee.ItemContainerGenerator.IndexFromContainer(onglet);
            if (rang < 0)
                return;
            var menu = new ContextMenu { PlacementTarget = onglet };
            if (FenetrePrincipaleVM.Courante is { } fenetre)
            {
                var lieu = OngletsReplies.Cle(page.Titre, page.Onglets[rang]);
                menu.Items.Add(Ligne(fenetre.EstEpingle(lieu) ? "Ne plus épingler" : "Épingler en haut du menu", () => fenetre.Epingler(lieu)));
            }
            // Le premier onglet est la page elle-même.
            if (rang > 0)
                menu.Items.Add(Ligne("Ranger sous « Plus »", () =>
                {
                    if (page.Onglet == rang)
                        page.Onglet = 0;
                    Regler(p => OngletsReplies.Ranger(p, page.Titre, page.Onglets[rang], true));
                }));
            if (!Demonstration.Active && Preferences.Lire().OngletsRanges.Contains(OngletsReplies.Cle(page.Titre, page.Onglets[rang])))
                menu.Items.Add(Ligne("Toujours montrer cet onglet", () => Regler(p => OngletsReplies.Ranger(p, page.Titre, page.Onglets[rang], false))));
            menu.IsOpen = true;
            e.Handled = true;
        }

        private TabItem? Onglet(DependencyObject? o)
        {
            while (o is Visual or System.Windows.Media.Media3D.Visual3D)
            {
                if (o is TabItem t && ItemsControl.ItemsControlFromItemContainer(t) == _rangee)
                    return t;
                o = VisualTreeHelper.GetParent(o);
            }
            return null;
        }

        private static MenuItem Ligne(string texte, Action geste)
        {
            var ligne = new MenuItem { Header = Langue.T(texte) };
            ligne.Click += (_, _) => geste();
            return ligne;
        }
    }
}
