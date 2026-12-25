using System.Windows;
using System.Windows.Controls;
using Hygie.App.VuesModeles;

namespace Hygie.App.Vues;

public partial class FichierQuiResisteVue : UserControl
{
    public FichierQuiResisteVue() => InitializeComponent();

    private void Survoler(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link : DragDropEffects.None;
        e.Handled = true;
    }

    private async void Deposer(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] and [var chemin, ..] && DataContext is FichierQuiResisteVM page)
            await page.Examen.ExaminerAsync(chemin);
    }
}
