using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Hygie.App;

/// <summary>
/// Ce que les styles de Styles.xaml lisent en plus des propriétés de WPF : icône d'un bouton, texte d'attente
/// d'un champ ou d'une liste vide, champ de recherche, infobulle d'un texte coupé.
/// </summary>
public static class Habillage
{
    /// <summary>Caractère de la police Segoe Fluent Icons, devant le texte du bouton. Le nom lu à voix haute reste celui du texte.</summary>
    public static readonly DependencyProperty IconeProperty =
        DependencyProperty.RegisterAttached("Icone", typeof(string), typeof(Habillage), new PropertyMetadata(""));

    public static string GetIcone(DependencyObject o) => (string)o.GetValue(IconeProperty);
    public static void SetIcone(DependencyObject o, string valeur) => o.SetValue(IconeProperty, valeur);

    // Les lecteurs d'écran le disent aussi : écrit ici, car une liaison posée dans le style ne trouve pas le préfixe « app ».
    public static readonly DependencyProperty NombreProperty = DependencyProperty.RegisterAttached("Nombre", typeof(string), typeof(Habillage),
        new PropertyMetadata("", (o, c) => System.Windows.Automation.AutomationProperties.SetItemStatus(o, c.NewValue as string ?? "")));

    /// <summary>Ce qui attend dans cet onglet ; vide, rien.</summary>
    public static string GetNombre(DependencyObject o) => (string)o.GetValue(NombreProperty);
    public static void SetNombre(DependencyObject o, string valeur) => o.SetValue(NombreProperty, valeur);

    /// <summary>La vue est l'une des parties d'une page réunie, qui porte déjà son titre. S'hérite.</summary>
    public static readonly DependencyProperty DansPageProperty = DependencyProperty.RegisterAttached("DansPage", typeof(bool), typeof(Habillage),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

    public static bool GetDansPage(DependencyObject o) => (bool)o.GetValue(DansPageProperty);
    public static void SetDansPage(DependencyObject o, bool valeur) => o.SetValue(DansPageProperty, valeur);

    /// <summary>Texte montré tant que le champ, la liste ou le tableau est vide.</summary>
    public static readonly DependencyProperty InviteProperty =
        DependencyProperty.RegisterAttached("Invite", typeof(string), typeof(Habillage), new PropertyMetadata(""));

    public static string GetInvite(DependencyObject o) => (string)o.GetValue(InviteProperty);
    public static void SetInvite(DependencyObject o, string valeur) => o.SetValue(InviteProperty, valeur);

    /// <summary>Champ de recherche de la page : une loupe, une croix pour vider, et Ctrl+F y mène.</summary>
    public static readonly DependencyProperty RechercheProperty =
        DependencyProperty.RegisterAttached("Recherche", typeof(bool), typeof(Habillage), new PropertyMetadata(false, (o, e) =>
        {
            if (o is TextBox champ && e.NewValue is true)
                champ.CommandBindings.Add(new CommandBinding(Vider, (_, _) =>
                {
                    champ.Clear();
                    champ.Focus();
                }));
        }));

    public static bool GetRecherche(DependencyObject o) => (bool)o.GetValue(RechercheProperty);
    public static void SetRecherche(DependencyObject o, bool valeur) => o.SetValue(RechercheProperty, valeur);

    public static RoutedUICommand Vider { get; } = new("Vider", "Vider", typeof(Habillage));

    /// <summary>Un texte trop long pour sa colonne se lit en entier au survol ; un texte entier n'a pas de bulle.</summary>
    public static readonly DependencyProperty BulleSiCoupeProperty =
        DependencyProperty.RegisterAttached("BulleSiCoupe", typeof(bool), typeof(Habillage), new PropertyMetadata(false, (o, e) =>
        {
            if (o is not TextBlock texte || e.NewValue is not true)
                return;
            // Sans bulle du tout, WPF ne demanderait rien au survol.
            texte.ToolTip = " ";
            texte.ToolTipOpening += (_, a) =>
            {
                var entier = new TextBlock { Text = texte.Text, FontFamily = texte.FontFamily, FontSize = texte.FontSize, FontWeight = texte.FontWeight };
                entier.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                if (entier.DesiredSize.Width <= texte.ActualWidth + 0.5)
                    a.Handled = true;
                else
                    texte.ToolTip = texte.Text;
            };
        }));

    public static bool GetBulleSiCoupe(DependencyObject o) => (bool)o.GetValue(BulleSiCoupeProperty);
    public static void SetBulleSiCoupe(DependencyObject o, bool valeur) => o.SetValue(BulleSiCoupeProperty, valeur);
}
