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
/// La fenêtre et ses raccourcis : Ctrl+K cherche partout, Ctrl+F filtre la page, F5 la relit, Ctrl+Plus et Ctrl+Moins l'agrandissent, Alt+Gauche et le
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
        SizeChanged += (_, _) => AjusterTaille();
        TailleTexte.Change += AjusterTaille;
        Closed += (_, _) => TailleTexte.Change -= AjusterTaille;
        ((FenetrePrincipaleVM)DataContext).PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FenetrePrincipaleVM.EstSimple))
                MontrerMenu();
            // La recherche finie, le menu qu'elle avait déplié se replie.
            if (e.PropertyName == nameof(FenetrePrincipaleVM.RechercheOuverte) && !Modele.RechercheOuverte)
                DeplierMenu(false);
        };
        ChampRecherche.LostKeyboardFocus += (_, _) =>
        {
            if (!Modele.RechercheOuverte)
                DeplierMenu(false);
        };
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

    // --- Taille de l'affichage ---

    private bool _reduit, _deplie;

    private void AjusterTaille()
    {
        if (Content is not FrameworkElement { ActualWidth: > 0 } || Racine.Parent is null)
            return;
        // La place offerte par la fenêtre, bordures ôtées, avant tout agrandissement.
        double largeur = Racine.ActualWidth * Racine.LayoutTransform.Value.M11, hauteur = Racine.ActualHeight * Racine.LayoutTransform.Value.M22;
        double facteur = TailleTexte.Facteur(largeur, hauteur, TailleTexte.Voulue);
        if (Math.Abs(facteur - Racine.LayoutTransform.Value.M11) > 0.001)
            Racine.LayoutTransform = facteur == 1 ? Transform.Identity : new ScaleTransform(facteur, facteur);
        _reduit = largeur / facteur < TailleTexte.LargeurMenuEntier;
        MontrerMenu();
    }

    private void DeplierMenu(bool deplie)
    {
        _deplie = deplie;
        MontrerMenu();
    }

    private void MontrerMenu()
    {
        bool reduit = _reduit && !_deplie;
        ColonneMenu.Width = new GridLength(Modele.EstSimple ? 0 : reduit ? 64 : 232);
        CadreMenu.Visibility = Modele.EstSimple ? Visibility.Collapsed : Visibility.Visible;
        Menu.Tag = reduit ? "reduit" : null;
        Loupe.Visibility = reduit ? Visibility.Visible : Visibility.Collapsed;
        Enseigne.Visibility = ZoneRecherche.Visibility = BoutonVersion.Visibility = reduit ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OuvrirRecherche(object sender, RoutedEventArgs e) => Chercher();

    private void Chercher()
    {
        DeplierMenu(true);
        // Le champ vient peut-être de reparaître : il ne prend le clavier qu'une fois placé.
        UpdateLayout();
        ChampRecherche.Focus();
        ChampRecherche.SelectAll();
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
            case (ModifierKeys.Control, Key.K) when !Modele.EstSimple:
                Chercher();
                break;
            case (ModifierKeys.Control, Key.OemPlus or Key.Add) or (ModifierKeys.Control | ModifierKeys.Shift, Key.OemPlus):
                TailleTexte.Choisir(TailleTexte.Voisine(TailleTexte.Voulue, 1));
                break;
            // Sur un clavier français, le tiret est sur la touche du 6.
            case (ModifierKeys.Control, Key.OemMinus or Key.Subtract or Key.D6):
                TailleTexte.Choisir(TailleTexte.Voisine(TailleTexte.Voulue, -1));
                break;
            case (ModifierKeys.Control, Key.D0 or Key.NumPad0):
                TailleTexte.Choisir(0);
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
