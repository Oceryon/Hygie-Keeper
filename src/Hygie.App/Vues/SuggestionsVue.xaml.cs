using System.Windows;
using System.Windows.Controls;
using Hygie.App.VuesModeles;

namespace Hygie.App.Vues;

public partial class SuggestionsVue : UserControl
{
    public SuggestionsVue() => InitializeComponent();

    private void Carte_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SuggestionVM { EstDemandee: true } } carte)
            carte.BringIntoView();
    }
}
