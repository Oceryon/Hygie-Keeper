using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Windows;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;
using Hygie.Coeur.Protection;

namespace Hygie.App;

/// <summary>Sauvegarde obligatoire de la clé EFS ; rend vrai seulement si la copie a été écrite et relue.</summary>
public partial class FenetreCertificat : Window
{
    private readonly X509Certificate2 _certificat;
    private readonly string _aChiffrer;

    /// <param name="aChiffrer">Le dossier qui attend cette clé : la copie ne peut pas y aller.</param>
    public FenetreCertificat(X509Certificate2 certificat, string aChiffrer)
    {
        (_certificat, _aChiffrer) = (certificat, aChiffrer);
        InitializeComponent();
    }

    private void Exporter(object sender, RoutedEventArgs e)
    {
        if (Saisie.Password.Length < 8 || Saisie.Password != Confirmation.Password)
        {
            Erreur.Text = Langue.T(Saisie.Password.Length < 8 ? "Huit caractères au moins." : "Les deux saisies ne correspondent pas.");
            return;
        }
        var dialogue = new SaveFileDialog
        {
            Title = Langue.T("Copie de la clé de chiffrement"), Filter = Langue.T("Certificat avec sa clé|*.pfx"),
            FileName = $"{ChiffrementEfs.PrefixeCle}{Environment.MachineName}.pfx",
        };
        if (dialogue.ShowDialog(this) != true)
            return;
        try
        {
            ChiffrementEfs.Exporter(_certificat, dialogue.FileName, Saisie.Password, _aChiffrer);
            DialogResult = true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException or CryptographicException)
        {
            Erreur.Text = Langue.T(ex.Message);
        }
    }
}
