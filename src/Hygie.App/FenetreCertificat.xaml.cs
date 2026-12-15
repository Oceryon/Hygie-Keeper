using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Windows;
using Microsoft.Win32;
using Hygie.Coeur.Protection;

namespace Hygie.App;

/// <summary>Sauvegarde obligatoire de la clé EFS ; rend vrai seulement si la copie a été écrite et relue.</summary>
public partial class FenetreCertificat : Window
{
    private readonly X509Certificate2 _certificat;

    public FenetreCertificat(X509Certificate2 certificat)
    {
        _certificat = certificat;
        InitializeComponent();
    }

    private void Exporter(object sender, RoutedEventArgs e)
    {
        if (Saisie.Password.Length < 8 || Saisie.Password != Confirmation.Password)
        {
            Erreur.Text = Saisie.Password.Length < 8 ? "Huit caractères au moins." : "Les deux saisies ne correspondent pas.";
            return;
        }
        var dialogue = new SaveFileDialog
        {
            Title = "Copie de la clé de chiffrement", Filter = "Certificat avec sa clé|*.pfx",
            FileName = $"cle-chiffrement-{Environment.MachineName}.pfx",
        };
        if (dialogue.ShowDialog(this) != true)
            return;
        try
        {
            ChiffrementEfs.Exporter(_certificat, dialogue.FileName, Saisie.Password);
            DialogResult = true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException or CryptographicException)
        {
            Erreur.Text = ex.Message;
        }
    }
}
