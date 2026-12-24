using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Hygie.Coeur.Entretien;
using Hygie.Coeur.Systeme;

namespace Hygie.App;

/// <summary>Chaque touche se colore quand elle envoie quelque chose. Les touches ne quittent pas cette fenêtre, et rien n'est retenu.</summary>
public partial class FenetreClavier : Window
{
    private const int ToucheBasse = 0x100, ToucheHaute = 0x101, ToucheSysteme = 0x104, ToucheSystemeHaute = 0x105, Unite = 44, RepetitionsPourSortir = 25;

    private readonly Dictionary<int, Border> _touches = [];
    private readonly Dictionary<string, Border> _souris = [];
    private readonly HashSet<object> _vues = [];
    private int _echap;

    public FenetreClavier()
    {
        InitializeComponent();
        (Clavier.Width, Clavier.Height) = (ClavierEssai.Largeur * Unite, ClavierEssai.Hauteur * Unite);
        foreach (var t in ClavierEssai.Touches)
        {
            var dessin = Dessiner(Langue.T(ClavierEssai.Libelle(t)), t.Largeur * Unite - 4, t.Hauteur * Unite - 4);
            Canvas.SetLeft(dessin, t.X * Unite);
            Canvas.SetTop(dessin, t.Y * Unite);
            Clavier.Children.Add(dessin);
            _touches[t.Code] = dessin;
        }
        foreach (var bouton in new[] { "Clic gauche", "Clic du milieu", "Clic droit", "Molette vers le haut", "Molette vers le bas" })
        {
            var dessin = Dessiner(Langue.T(bouton), double.NaN, 34);
            dessin.Margin = new(0, 0, 8, 0);
            Souris.Children.Add(dessin);
            _souris[bouton] = dessin;
        }
        PreviewMouseDown += (_, e) => Voir(e.ChangedButton switch { MouseButton.Left => "Clic gauche", MouseButton.Middle => "Clic du milieu", MouseButton.Right => "Clic droit", _ => "" });
        PreviewMouseWheel += (_, e) => Voir(e.Delta > 0 ? "Molette vers le haut" : "Molette vers le bas");
        // Avant WPF : sinon Tab changerait de bouton, Alt + F4 fermerait, et la touche ne se verrait pas.
        ComponentDispatcher.ThreadFilterMessage += Filtrer;
        Closed += (_, _) => ComponentDispatcher.ThreadFilterMessage -= Filtrer;
        Compter();
    }

    private static Border Dessiner(string nom, double largeur, double hauteur)
    {
        var texte = new TextBlock { Text = nom, FontSize = nom.Length > 2 ? 11 : 15, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        texte.SetResourceReference(TextBlock.ForegroundProperty, "TexteDiscret");
        var cadre = new Border { Width = largeur, Height = hauteur, CornerRadius = new(6), BorderThickness = new(1), Padding = new(double.IsNaN(largeur) ? 12 : 2, 0, double.IsNaN(largeur) ? 12 : 2, 0), Child = texte };
        cadre.SetResourceReference(Border.BackgroundProperty, "Carte");
        cadre.SetResourceReference(Border.BorderBrushProperty, "Bordure");
        AutomationProperties.SetName(cadre, nom);
        return cadre;
    }

    private void Filtrer(ref MSG message, ref bool traite)
    {
        if (!IsActive || message.message is not (ToucheBasse or ToucheHaute or ToucheSysteme or ToucheSystemeHaute))
            return;
        traite = true;
        long l = message.lParam;
        int code = ClavierEssai.DuMessage(l);
        // Impr. écran ne s'annonce qu'en remontant.
        if (_touches.TryGetValue(code, out var touche))
            Colorer(code, touche);
        bool enfoncee = message.message is ToucheBasse or ToucheSysteme;
        _echap = code == ClavierEssai.Echap && enfoncee && ClavierEssai.EstRepetee(l) ? _echap + 1 : 0;
        if (_echap >= RepetitionsPourSortir)
            Close();
    }

    private void Voir(string bouton)
    {
        if (_souris.TryGetValue(bouton, out var dessin))
            Colorer(bouton, dessin);
    }

    private void Colorer(object cle, Border dessin)
    {
        if (!_vues.Add(cle))
            return;
        dessin.SetResourceReference(Border.BackgroundProperty, "AccentPlein");
        ((TextBlock)dessin.Child).SetResourceReference(TextBlock.ForegroundProperty, "SurAccent");
        Compter();
    }

    private void Compter() => Compte.Text = Langue.T($"{Mots.Nombre(_vues.OfType<int>().Count(), "touche vue", "touches vues")} sur les {ClavierEssai.Touches.Count} d'un clavier complet.");

    private void Terminer(object sender, RoutedEventArgs e) => Close();
}
