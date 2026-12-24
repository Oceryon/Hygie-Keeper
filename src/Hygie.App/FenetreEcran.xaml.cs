using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Hygie.App;

/// <summary>Des pages d'une seule couleur, pour chercher à l'œil un pixel mort ou une tache. Sur l'écran où est Hygie.</summary>
public partial class FenetreEcran : Window
{
    private static readonly Brush[] Couleurs = [Brushes.White, Brushes.Black, Brushes.Red, Brushes.Lime, Brushes.Blue, Brushes.Gray];
    private int _rang;

    public FenetreEcran()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            // Agrandie, une fenêtre remplit l'écran où elle se trouve : elle part donc de celle d'Hygie.
            if (Owner is { } hygie)
            {
                var place = hygie.WindowState == WindowState.Normal ? new Rect(hygie.Left, hygie.Top, hygie.Width, hygie.Height) : hygie.RestoreBounds;
                (Left, Top) = (place.Left + 40, place.Top + 40);
            }
            WindowState = WindowState.Maximized;
            Activate();
        };
    }

    private void Clavier(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        if (e.Key == Key.Escape)
            Close();
        else if (!e.IsRepeat)
            Suivante();
    }

    private void Clic(object sender, MouseButtonEventArgs e) => Suivante();

    /// <summary>Après la dernière couleur, la fenêtre se ferme : personne ne reste coincé devant un écran noir.</summary>
    private void Suivante()
    {
        Aide.Visibility = Visibility.Collapsed;
        if (++_rang < Couleurs.Length)
            Background = Couleurs[_rang];
        else
            Close();
    }
}
