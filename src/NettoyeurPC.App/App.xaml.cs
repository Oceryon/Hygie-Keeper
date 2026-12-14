using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace NettoyeurPC.App;

public partial class App : Application
{
    /// <summary>Détail complet des erreurs imprévues, pour pouvoir les diagnostiquer après coup.</summary>
    public static string FichierErreurs { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NettoyeurPC", "erreurs.log");

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += Erreur;
        base.OnStartup(e);
    }

    private static void Erreur(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FichierErreurs)!);
            File.AppendAllText(FichierErreurs, $"--- {DateTime.Now:dd/MM/yyyy HH:mm:ss}\n{e.Exception}\n\n");
        }
        catch (IOException)
        {
        }
        MessageBox.Show($"{e.Exception.Message}\n\nDétail dans {FichierErreurs}", "Erreur inattendue",
            MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
