using System.Windows;
using System.Windows.Controls;
using Hygie.App.VuesModeles;

namespace Hygie.App.Vues;

public partial class EspaceVue : UserControl
{
    private DossierVM? _vise;

    public EspaceVue() => InitializeComponent();

    private EspaceVM Modele => (EspaceVM)DataContext;

    /// <summary>Le menu porte sur le dossier sous la souris ; à côté, il ne s'ouvre pas.</summary>
    private void MenuDeLaCarte(object sender, ContextMenuEventArgs e)
    {
        _vise = Carte.Vise;
        e.Handled = _vise is null;
        if (_vise is { } dossier && Carte.ContextMenu?.Items[0] is MenuItem entrer)
            entrer.IsEnabled = dossier.EstDossier;
    }

    private void EntrerDansLaCarte(object sender, RoutedEventArgs e) => Modele.OuvrirDossierCommande.Execute(_vise);

    private void MontrerLaCarte(object sender, RoutedEventArgs e) => Modele.MontrerCommande.Execute(_vise);
}
