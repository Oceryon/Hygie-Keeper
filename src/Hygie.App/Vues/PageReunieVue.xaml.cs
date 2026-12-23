using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using Hygie.App.VuesModeles;

namespace Hygie.App.Vues;

/// <summary>
/// La rangée d'onglets d'une page réunie. Le choix passe par ici plutôt que par une liaison : la même vue sert à toutes
/// ces pages, et changer sa liste d'onglets remettrait au premier celui que la page avait retenu.
/// </summary>
public partial class PageReunieVue : UserControl
{
    private PageReunie? _page;
    private bool _remplit;

    public PageReunieVue()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Suivre(DataContext as PageReunie);
        Loaded += (_, _) => Suivre(DataContext as PageReunie);
        Unloaded += (_, _) => Suivre(null);
    }

    private void Suivre(PageReunie? page)
    {
        if (_page == page)
            return;
        if (_page is not null)
            _page.PropertyChanged -= OngletChange;
        _page = page;
        if (page is null)
            return;
        page.PropertyChanged += OngletChange;
        _remplit = true;
        Rangee.ItemsSource = page.Volets;
        Rangee.SelectedIndex = page.Onglet;
        _remplit = false;
    }

    private void OngletChange(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PageReunie.Onglet))
            Rangee.SelectedIndex = _page!.Onglet;
    }

    /// <summary>Les listes des pages lèvent le même événement, qui remonte jusqu'ici.</summary>
    private void Changer(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource == Rangee && !_remplit && _page is not null)
            _page.Onglet = Rangee.SelectedIndex;
    }
}
