using Hygie.Coeur.Systeme;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Hygie.App.Dessins;

/// <summary>
/// Une grandeur au fil du temps, la dernière mesure à droite. Au survol, un trait donne la valeur du moment visé.
/// Une seule série, donc pas de légende : le titre est à côté.
/// </summary>
public sealed class Courbe : FrameworkElement
{
    public static readonly DependencyProperty ValeursProperty = Propriete(nameof(Valeurs), typeof(IReadOnlyList<double>), Array.Empty<double>());
    public static readonly DependencyProperty CapaciteProperty = Propriete(nameof(Capacite), typeof(int), 90);
    public static readonly DependencyProperty MaximumProperty = Propriete(nameof(Maximum), typeof(double), double.NaN);
    public static readonly DependencyProperty SecondesProperty = Propriete(nameof(Secondes), typeof(double), 2.0);
    public static readonly DependencyProperty EnOctetsProperty = Propriete(nameof(EnOctets), typeof(bool), false);

    private static readonly CultureInfo Francais = CultureInfo.GetCultureInfo("fr-FR");
    private double? _souris;

    public IReadOnlyList<double> Valeurs { get => (IReadOnlyList<double>)GetValue(ValeursProperty); set => SetValue(ValeursProperty, value); }

    /// <summary>Nombre de mesures que tient la largeur ; avant d'être pleine, la courbe avance depuis la droite.</summary>
    public int Capacite { get => (int)GetValue(CapaciteProperty); set => SetValue(CapaciteProperty, value); }

    /// <summary>Haut de l'échelle ; non fixé, la plus haute mesure montrée.</summary>
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }

    /// <summary>Temps entre deux mesures.</summary>
    public double Secondes { get => (double)GetValue(SecondesProperty); set => SetValue(SecondesProperty, value); }

    /// <summary>Des octets par seconde plutôt qu'un pourcentage.</summary>
    public bool EnOctets { get => (bool)GetValue(EnOctetsProperty); set => SetValue(EnOctetsProperty, value); }

    public Courbe()
    {
        ClipToBounds = true;
        MouseMove += (_, e) => Viser(e.GetPosition(this).X);
        MouseLeave += (_, _) => Viser(null);
    }

    private static DependencyProperty Propriete(string nom, Type type, object defaut) =>
        DependencyProperty.Register(nom, type, typeof(Courbe), new FrameworkPropertyMetadata(defaut, FrameworkPropertyMetadataOptions.AffectsRender));

    private void Viser(double? x)
    {
        _souris = x;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext d)
    {
        double l = ActualWidth, h = ActualHeight;
        // Un fond transparent, sinon la souris ne serait vue que sur le trait.
        d.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, l, h));
        var grille = new Pen((Brush)FindResource("Bordure"), 1);
        foreach (var y in (double[])[0.5, Math.Round(h / 2) + 0.5, h - 0.5])
            d.DrawLine(grille, new Point(0, y), new Point(l, y));
        var v = Valeurs;
        if (v.Count < 2 || l <= 0)
            return;

        double haut = double.IsNaN(Maximum) ? Math.Max(v.Max(), 1) * 1.15 : Maximum, pas = l / (Capacite - 1);
        Point Place(int i) => new(l - (v.Count - 1 - i) * pas, 2 + (h - 4) * (1 - Math.Clamp(v[i] / haut, 0, 1)));

        var trait = new StreamGeometry();
        using (var g = trait.Open())
        {
            g.BeginFigure(Place(0), false, false);
            for (int i = 1; i < v.Count; i++)
                g.LineTo(Place(i), true, true);
        }
        trait.Freeze();
        var surface = new StreamGeometry();
        using (var g = surface.Open())
        {
            g.BeginFigure(new Point(Place(0).X, h), true, true);
            for (int i = 0; i < v.Count; i++)
                g.LineTo(Place(i), false, false);
            g.LineTo(new Point(l, h), false, false);
        }
        surface.Freeze();
        d.DrawGeometry((Brush)FindResource("SousCourbe"), null, surface);
        d.DrawGeometry(null, new Pen((Brush)FindResource("Accent"), 2) { LineJoin = PenLineJoin.Round }, trait);

        if (_souris is not { } x)
            return;
        int vise = Math.Clamp(v.Count - 1 - (int)Math.Round((l - x) / pas), 0, v.Count - 1);
        var point = Place(vise);
        d.DrawLine(new Pen((Brush)FindResource("TexteDiscret"), 1), new Point(point.X, 0), new Point(point.X, h));
        d.DrawEllipse((Brush)FindResource("Accent"), new Pen((Brush)FindResource("Carte"), 2), point, 5, 5);
        double passe = (v.Count - 1 - vise) * Secondes;
        var texte = new FormattedText(Langue.T($"{(EnOctets ? $"{Hygie.Coeur.Systeme.FormatTaille.Texte((long)v[vise])}/s" : $"{v[vise]:N0} %")} · {(passe < 1 ? "maintenant" : $"il y a {passe:N0} s")}"),
            Francais, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, (Brush)FindResource("Texte"), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        // La bulle passe de l'autre côté du trait avant de sortir du cadre.
        double gauche = point.X + 10 + texte.Width + 16 > l ? point.X - 10 - texte.Width - 16 : point.X + 10;
        d.DrawRoundedRectangle((Brush)FindResource("CarteSurvol"), grille, new Rect(Math.Max(0, gauche), 2, texte.Width + 16, texte.Height + 8), 6, 6);
        d.DrawText(texte, new Point(Math.Max(0, gauche) + 8, 6));
    }
}
