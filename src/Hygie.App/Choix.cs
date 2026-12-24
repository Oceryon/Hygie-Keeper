using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using Hygie.Coeur.Systeme;

namespace Hygie.App;

/// <summary>
/// Ce qu'une liste déroulante montre de chaque élément : <c>app:Choix.Par="Nom"</c>, ou <c>"."</c> quand l'élément est
/// lui-même le texte. En français, c'est un DisplayMemberPath ordinaire ; sinon, le texte et le nom lu par un lecteur
/// d'écran passent par la traduction.
/// </summary>
public static class Choix
{
    public static readonly DependencyProperty ParProperty = DependencyProperty.RegisterAttached("Par", typeof(string), typeof(Choix), new PropertyMetadata(null, Appliquer));

    public static string? GetPar(DependencyObject liste) => (string?)liste.GetValue(ParProperty);
    public static void SetPar(DependencyObject liste, string? valeur) => liste.SetValue(ParProperty, valeur);

    private static void Appliquer(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (o is not ComboBox liste || e.NewValue is not string chemin)
            return;
        chemin = chemin == "." ? "" : chemin;
        if (!Langue.Active)
        {
            liste.DisplayMemberPath = chemin;
            return;
        }
        // Le texte français reste celui de la recherche au clavier, qui irait donc au mauvais élément : elle se tait.
        TextSearch.SetTextPath(liste, chemin);
        liste.IsTextSearchEnabled = false;
        var texte = new FrameworkElementFactory(typeof(TextBlock));
        texte.SetBinding(TextBlock.TextProperty, LuExtension.Liaison(chemin));
        texte.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        liste.ItemTemplate = new DataTemplate { VisualTree = texte };
        liste.ItemContainerStyle = new Style(typeof(ComboBoxItem), liste.TryFindResource(typeof(ComboBoxItem)) as Style)
        {
            Setters = { new Setter(AutomationProperties.NameProperty, LuExtension.Liaison(chemin)) },
        };
    }
}
