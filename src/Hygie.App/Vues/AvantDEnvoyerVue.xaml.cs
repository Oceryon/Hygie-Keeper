using System.Windows;
using System.Windows.Controls;
using Hygie.App.VuesModeles;

namespace Hygie.App.Vues;

public partial class AvantDEnvoyerVue : UserControl
{
    public AvantDEnvoyerVue() => InitializeComponent();

    private void Survoler(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link : DragDropEffects.None;
        e.Handled = true;
    }

    private async void Deposer(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } chemins && DataContext is AvantDEnvoyerVM page)
            await page.Envoi.ExaminerAsync(chemins);
    }
}
