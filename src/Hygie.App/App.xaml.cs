using System.IO;
using System.Windows;
using System.Windows.Threading;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;

namespace Hygie.App;

public partial class App : Application
{
    /// <summary>Détail complet des erreurs imprévues, pour pouvoir les diagnostiquer après coup.</summary>
    public static string FichierErreurs { get; } = Path.Combine(Produit.Donnees, "erreurs.log");

    protected override void OnStartup(StartupEventArgs e)
    {
        if (!Produit.DonneesDEssai)
            Migrer();
        if (e.Args.Contains(Migration.Argument, StringComparer.OrdinalIgnoreCase))
        {
            // Lancé par le script d'installation : la reprise de NettoyeurPC est faite, rien d'autre.
            Shutdown(0);
            return;
        }
        if (e.Args.Contains(NettoyagePlanifie.Argument, StringComparer.OrdinalIgnoreCase))
        {
            // Lancé par la tâche planifiée : pas de fenêtre, pas de question, un journal et l'historique.
            Shutdown(NettoyerSansFenetre());
            return;
        }
        int captures = Array.FindIndex(e.Args, a => a.Equals(Captures.Argument, StringComparison.OrdinalIgnoreCase));
        if (captures >= 0 && captures + 1 < e.Args.Length)
        {
            base.OnStartup(e);
            _ = Captures.ProduireAsync(this, e.Args[captures + 1], e.Args);
            return;
        }
        DispatcherUnhandledException += Erreur;
        base.OnStartup(e);
        Theme.Suivre(this);
        // La fenêtre s'ouvre ici et pas par StartupUri dans App.xaml : WPF refuse de remettre
        // StartupUri à null, ce qui faisait planter les modes sans fenêtre (--migrer, --nettoyage-auto).
        new FenetrePrincipale().Show();
    }

    private static int NettoyerSansFenetre()
    {
        try
        {
            using var journal = JournalNettoyage.Ouvrir();
            journal.Ecrire("# nettoyage planifié");
            var bilan = NettoyageAutomatique.Executer(CatalogueNettoyage.Toutes(), Privileges.EstAdministrateur(), journal, CancellationToken.None);
            journal.Ecrire($"# bilan : {bilan.Octets} octets, {bilan.Elements} éléments, {bilan.Ignores} laissés");
            Historique.Ajouter("Nettoyage planifié", bilan.Octets, bilan.Elements);
            var laisses = bilan.Ignores == 0 ? "" : $", {bilan.Ignores} laissés (en cours d'utilisation)";
            Notification.Afficher("Nettoyage terminé",
                $"{FormatTaille.Texte(bilan.Octets)} libérés, {bilan.Elements} éléments supprimés{laisses}.");
            return 0;
        }
        catch (Exception ex)
        {
            Journaliser(ex);
            Notification.Afficher("Nettoyage interrompu", $"Détail dans {FichierErreurs}");
            return 1;
        }
    }

    /// <summary>Reprend une installation de NettoyeurPC (ancien nom) ; une erreur ne bloque pas le démarrage.</summary>
    private static void Migrer()
    {
        try
        {
            var faits = Migration.Executer(Environment.ProcessPath!);
            if (faits.Count == 0)
                return;
            using var journal = JournalNettoyage.Ouvrir();
            journal.Ecrire("# reprise de NettoyeurPC");
            foreach (var fait in faits)
                journal.Ecrire(fait);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Journaliser(ex);
        }
    }

    internal static void Journaliser(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FichierErreurs)!);
            File.AppendAllText(FichierErreurs, $"--- {DateTime.Now:dd/MM/yyyy HH:mm:ss}\n{ex}\n\n");
        }
        catch (IOException)
        {
        }
    }

    private static void Erreur(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Journaliser(e.Exception);
        MessageBox.Show($"{e.Exception.Message}\n\nDétail dans {FichierErreurs}", "Erreur inattendue",
            MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
