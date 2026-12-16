using System.Windows;
using System.Windows.Controls;
using Hygie.App.VuesModeles;

namespace Hygie.App.Vues;

public partial class BroyeurVue : UserControl
{
    public BroyeurVue() => InitializeComponent();

    private static string[] Fichiers(DragEventArgs e) => e.Data.GetData(DataFormats.FileDrop) as string[] ?? [];

    private void Survoler(object sender, DragEventArgs e)
    {
        e.Effects = Fichiers(e).Length > 0 && DataContext is BroyeurVM { EnCours: false } ? DragDropEffects.Link : DragDropEffects.None;
        e.Handled = true;
    }

    private void Deposer(object sender, DragEventArgs e)
    {
        if (DataContext is not BroyeurVM { EnCours: false } broyeur)
            return;
        foreach (var chemin in Fichiers(e))
            broyeur.Ajouter(chemin);
    }
}
