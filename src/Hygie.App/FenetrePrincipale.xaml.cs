using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Hygie.App.VuesModeles;
using Hygie.Coeur.Systeme;

namespace Hygie.App;

/// <summary>
/// La fenêtre et ses raccourcis : Ctrl+K cherche partout, Ctrl+F filtre la page, F5 la relit, Alt+Gauche et le
/// bouton « précédent » de la souris reviennent en arrière. Elle rouvre là où on l'a laissée.
/// </summary>
public partial class FenetrePrincipale : Window
{
    private FenetrePrincipaleVM Modele => (FenetrePrincipaleVM)DataContext;

    public FenetrePrincipale()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => Theme.Habiller(this);
        HabillerRecherche();
        Theme.Change += HabillerRecherche;
        PreviewKeyDown += Raccourci;
        PreviewMouseDown += (_, e) =>
        {
            // Un clic ailleurs referme les réponses ; un clic sur elles arrive ici aussi, avant de les atteindre.
            if (Modele.RechercheOuverte && !ChampRecherche.IsMouseOver && !CadreReponses.IsMouseOver)
                Modele.Recherche = "";
            if (e.ChangedButton != MouseButton.XButton1)
                return;
            Modele.Reculer();
            e.Handled = true;
        };
        Deactivated += (_, _) =>
        {
            if (Modele.RechercheOuverte)
                Modele.Recherche = "";
        };
    }

    /// <summary>Le champ est posé sur le menu, sombre dans les deux thèmes : il en prend les couleurs, pas celles des pages.</summary>
    private void HabillerRecherche()
    {
        foreach (var (cle, menu) in new[] { ("TexteDiscret", "MenuDiscret"), ("CarteSurvol", "MenuChampSurvol") })
            ChampRecherche.Resources[cle] = Application.Current.Resources[menu];
    }

    // --- Place de la fenêtre ---

    /// <summary>Reprend la place retenue, si elle est encore visible : un écran a pu être débranché.</summary>
    public void ReprendrePlace()
    {
        if (Preferences.Lire().Fenetre is not { } place || !EstVisible(place))
            return;
        WindowStartupLocation = WindowStartupLocation.Manual;
        (Left, Top) = (place.Gauche, place.Haut);
        (Width, Height) = (Math.Max(MinWidth, place.Largeur), Math.Max(MinHeight, place.Hauteur));
        if (place.Agrandie)
            WindowState = WindowState.Maximized;
    }

    /// <summary>La barre de titre doit rester attrapable.</summary>
    private static bool EstVisible(PlaceFenetre p)
    {
        var ecrans = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        return double.IsFinite(p.Gauche + p.Haut + p.Largeur + p.Hauteur) && p is { Largeur: > 0, Hauteur: > 0 }
            && p.Haut >= ecrans.Top - 8 && p.Haut + 40 <= ecrans.Bottom && p.Gauche + 120 <= ecrans.Right && p.Gauche + p.Largeur - 120 >= ecrans.Left;
    }

    public void RetenirPlace()
    {
        var b = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
        if (b.IsEmpty)
            return;
        var place = new PlaceFenetre(b.Left, b.Top, b.Width, b.Height, WindowState == WindowState.Maximized);
        try
        {
            if (Preferences.Lire().Fenetre != place)
                Preferences.Modifier(p => p.Fenetre = place);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Suivi.NoterErreur("place de la fenêtre", e); }
    }

    // --- Raccourcis ---

    private void Raccourci(object sender, KeyEventArgs e)
    {
        var touche = e.Key == Key.System ? e.SystemKey : e.Key;
        switch (Keyboard.Modifiers, touche)
        {
            case (ModifierKeys.Control, Key.K):
                ChampRecherche.Focus();
                ChampRecherche.SelectAll();
                break;
            case (ModifierKeys.Control, Key.F) when Filtre() is { } filtre:
                filtre.Focus();
                filtre.SelectAll();
                break;
            case (ModifierKeys.None, Key.F5) when Modele.SectionCourante.Rafraichir is { } rafraichir:
                if (rafraichir.CanExecute(null))
                    rafraichir.Execute(null);
                break;
            case (ModifierKeys.Alt, Key.Left) or (ModifierKeys.None, Key.BrowserBack):
                Modele.Reculer();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    /// <summary>Le champ de recherche visible de la page.</summary>
    private TextBox? Filtre() => Trouver(Contenu);

    private static TextBox? Trouver(DependencyObject racine)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(racine); i++)
        {
            var enfant = VisualTreeHelper.GetChild(racine, i);
            if (enfant is TextBox { IsVisible: true } champ && Habillage.GetRecherche(champ))
                return champ;
            if (Trouver(enfant) is { } plusBas)
                return plusBas;
        }
        return null;
    }

    private void ToucheRecherche(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down: Modele.Deplacer(1); break;
            case Key.Up: Modele.Deplacer(-1); break;
            case Key.Enter: Modele.Valider(Modele.Choisie); break;
            case Key.Escape: Modele.Recherche = ""; break;
            default: return;
        }
        e.Handled = true;
    }

    private void ReponseCliquee(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(ListeReponses, (DependencyObject)e.OriginalSource) is ListBoxItem { DataContext: Destination d })
            Modele.Valider(d);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        RetenirPlace();
        base.OnClosing(e);
    }
}
