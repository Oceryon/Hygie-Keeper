using Hygie.Coeur.Systeme;
using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Hygie.App.VuesModeles;
using Hygie.Coeur.Espace;

namespace Hygie.App.Dessins;

/// <summary>
/// La carte du disque : un rectangle par dossier, grand comme sa part. Un clic y descend, le survol dit tout.
/// Une seule teinte, plus soutenue pour les plus lourds ; l'onglet Dossiers donne les mêmes chiffres en liste.
/// </summary>
public sealed class CarteDisque : FrameworkElement
{
    private const double Ecart = 1.5, Arrondi = 6;
    private static readonly CultureInfo Francais = CultureInfo.GetCultureInfo("fr-FR");

    public static readonly DependencyProperty ElementsProperty = DependencyProperty.Register(nameof(Elements), typeof(IReadOnlyList<DossierVM>), typeof(CarteDisque),
        new FrameworkPropertyMetadata(Array.Empty<DossierVM>(), FrameworkPropertyMetadataOptions.AffectsRender, (o, _) => ((CarteDisque)o).Disposer()));

    public static readonly DependencyProperty OuvrirProperty = DependencyProperty.Register(nameof(Ouvrir), typeof(ICommand), typeof(CarteDisque));

    private readonly ToolTip _bulle = new() { Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse };
    private IReadOnlyList<Case> _cases = [];
    private int _survol = -1;

    public IReadOnlyList<DossierVM> Elements { get => (IReadOnlyList<DossierVM>)GetValue(ElementsProperty); set => SetValue(ElementsProperty, value); }

    /// <summary>Reçoit le dossier cliqué.</summary>
    public ICommand? Ouvrir { get => (ICommand?)GetValue(OuvrirProperty); set => SetValue(OuvrirProperty, value); }

    /// <summary>Dossier sous la souris au clic droit, pour le menu.</summary>
    public DossierVM? Vise { get; private set; }

    public CarteDisque()
    {
        ToolTip = _bulle;
        ToolTipService.SetInitialShowDelay(this, 250);
        ToolTipService.SetBetweenShowDelay(this, 0);
        MouseMove += (_, e) => Survoler(Sous(e.GetPosition(this)));
        MouseLeave += (_, _) => Survoler(-1);
        MouseLeftButtonUp += (_, e) =>
        {
            if (Sous(e.GetPosition(this)) is >= 0 and var rang && Ouvrir?.CanExecute(Elements[rang]) == true)
                Ouvrir.Execute(Elements[rang]);
        };
        PreviewMouseRightButtonDown += (_, e) => Vise = Sous(e.GetPosition(this)) is >= 0 and var rang ? Elements[rang] : null;
        // Le contour du dossier survolé et les couleurs suivent le thème.
        Loaded += (_, _) => Theme.Change += InvalidateVisual;
        Unloaded += (_, _) => Theme.Change -= InvalidateVisual;
    }

    private void Disposer()
    {
        _cases = CarteEspace.Disposer(Elements.Select(e => (double)e.Octets).ToList(), ActualWidth, ActualHeight);
        _survol = -1;
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        Disposer();
        InvalidateVisual();
    }

    private int Sous(Point p)
    {
        foreach (var c in _cases)
            if (p.X >= c.X && p.X < c.X + c.Largeur && p.Y >= c.Y && p.Y < c.Y + c.Hauteur)
                return c.Rang;
        return -1;
    }

    private void Survoler(int rang)
    {
        if (rang == _survol)
            return;
        _survol = rang;
        Cursor = rang >= 0 && Elements[rang].EstDossier ? Cursors.Hand : Cursors.Arrow;
        _bulle.Content = rang < 0 ? null : Elements[rang].ToString();
        _bulle.Visibility = rang < 0 ? Visibility.Collapsed : Visibility.Visible;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext d)
    {
        d.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        if (_cases.Count == 0)
            return;
        double plusLourd = Elements.Max(e => e.Part);
        var pale = ((SolidColorBrush)FindResource("AccentDoux")).Color;
        var plein = ((SolidColorBrush)FindResource("AccentPlein")).Color;
        double points = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        foreach (var c in _cases)
        {
            var cadre = new Rect(c.X + Ecart, c.Y + Ecart, Math.Max(0, c.Largeur - 2 * Ecart), Math.Max(0, c.Hauteur - 2 * Ecart));
            if (cadre.Width < 1 || cadre.Height < 1)
                continue;
            var e = Elements[c.Rang];
            var teinte = Melange(pale, plein, plusLourd == 0 ? 0 : Math.Sqrt(e.Part / plusLourd));
            var fond = new SolidColorBrush(teinte);
            double rond = Math.Min(Arrondi, Math.Min(cadre.Width, cadre.Height) / 4);
            d.DrawRoundedRectangle(fond, c.Rang == _survol || Theme.Contraste ? new Pen((Brush)FindResource("Texte"), c.Rang == _survol ? 2 : 1) : null, cadre, rond, rond);
            if (cadre.Width < 54 || cadre.Height < 24)
                continue;
            var encre = Luminance(teinte) > 0.36 ? Brushes.Black : Brushes.White;
            d.PushClip(new RectangleGeometry(cadre));
            var nom = Ecrire(Langue.Nom(e.Nom), 13, FontWeights.SemiBold, encre, cadre.Width - 16, points);
            d.DrawText(nom, new Point(cadre.X + 8, cadre.Y + 5));
            if (cadre.Height >= 44)
                d.DrawText(Ecrire(Langue.T(e.Taille), 12, FontWeights.Normal, encre, cadre.Width - 16, points), new Point(cadre.X + 8, cadre.Y + 23));
            d.Pop();
        }
    }

    private static FormattedText Ecrire(string texte, double taille, FontWeight graisse, Brush encre, double largeur, double points) =>
        new(texte, Francais, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, graisse, FontStretches.Normal), taille, encre, points)
        {
            MaxTextWidth = Math.Max(1, largeur), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis,
        };

    private static Color Melange(Color a, Color b, double part) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * part), (byte)(a.G + (b.G - a.G) * part), (byte)(a.B + (b.B - a.B) * part));

    /// <summary>Luminance relative des règles d'accessibilité du web : au-dessus de 0,36, le noir se lit mieux que le blanc.</summary>
    private static double Luminance(Color c)
    {
        static double Voie(byte v) => v / 255.0 is var x && x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
        return 0.2126 * Voie(c.R) + 0.7152 * Voie(c.G) + 0.0722 * Voie(c.B);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Lecteur(this);

    private sealed class Lecteur(CarteDisque carte) : FrameworkElementAutomationPeer(carte)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;
        protected override string GetNameCore() => Langue.T("Carte des dossiers. " + string.Join(" ; ", carte.Elements.Take(10)));
    }
}
