using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NettoyeurPC.App.VuesModeles;

namespace NettoyeurPC.App.Vues;

/// <summary>
/// Les champs de mot de passe ne se lient pas (choix de WPF, pour ne pas garder le secret dans une
/// propriété) : on les lit ici, on les passe au modèle, on les vide aussitôt.
/// </summary>
public partial class ProtectionVue : UserControl
{
    public ProtectionVue() => InitializeComponent();

    private ProtectionVM Modele => (ProtectionVM)DataContext;

    private async void Definir(object sender, RoutedEventArgs e)
    {
        await Modele.DefinirAsync(Nouveau.Password, Confirmation.Password);
        Nouveau.Clear();
        Confirmation.Clear();
    }

    private async void Ouvrir(object sender, RoutedEventArgs e)
    {
        await Modele.OuvrirAsync(Saisie.Password);
        Saisie.Clear();
    }

    private void SaisieTouche(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            Ouvrir(sender, e);
    }

    private async void ChangerMotDePasse(object sender, RoutedEventArgs e)
    {
        await Modele.DefinirAsync(Changement.Password, ChangementConfirmation.Password);
        Changement.Clear();
        ChangementConfirmation.Clear();
    }
}
