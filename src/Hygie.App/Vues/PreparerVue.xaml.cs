using System.Windows;
using System.Windows.Controls;
using Hygie.App.VuesModeles;

namespace Hygie.App.Vues;

public partial class PreparerVue : UserControl
{
    public PreparerVue() => InitializeComponent();

    private void Survoler(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link : DragDropEffects.None;
        e.Handled = true;
    }

    private void Deposer(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } chemins && DataContext is PreparerVM page)
            page.Travail.Ajouter(chemins);
    }
}
