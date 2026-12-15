using System.IO;
using System.Windows;
using System.Windows.Threading;
using Hygie.App.VuesModeles;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;

namespace Hygie.App;

public partial class App : Application
{
    public const string ArgumentPage = "--page";

    private InstanceUnique? _instance;
    private ZoneNotification? _zone;
    private FenetrePrincipale? _fenetre;
    private bool _quitte;

    /// <summary>Détail complet des erreurs imprévues, pour pouvoir les diagnostiquer après coup.</summary>
    public static string FichierErreurs { get; } = Path.Combine(Produit.Donnees, "erreurs.log");

    protected override void OnStartup(StartupEventArgs e)
    {
        bool Demande(string argument) => e.Args.Contains(argument, StringComparer.OrdinalIgnoreCase);

        // L'application vit tant qu'on ne la quitte pas : la fenêtre peut se ranger dans la zone de notification.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        if (Demande(Installation.ArgumentDesinstaller))
        {
            base.OnStartup(e);
            Shutdown(Desinstallation.Executer(Demande(Installation.ArgumentSilencieux)));
            return;
        }
        if (!Produit.DonneesDEssai)
            Migrer();
        if (Demande(Migration.Argument) || Demande(Installation.ArgumentInscrire))
        {
            // Lancé par le script d'installation : la reprise de NettoyeurPC est faite, reste à se déclarer à Windows.
            if (Demande(Installation.ArgumentInscrire))
                Installation.Inscrire(Environment.ProcessPath!);
            Shutdown(0);
            return;
        }
        if (Demande(NettoyagePlanifie.Argument))
        {
            // Lancé par la tâche planifiée : pas de fenêtre, pas de question, un journal et l'historique.
            OuvrirSuivi("nettoyage-planifie");
            Shutdown(NettoyerSansFenetre());
            return;
        }
        if (Demande(NettoyagePlanifie.ArgumentMisesAJour))
        {
            OuvrirSuivi("mises-a-jour");
            MettreAJourSansFenetre();
            return;
        }
        int captures = Array.FindIndex(e.Args, a => a.Equals(Captures.Argument, StringComparison.OrdinalIgnoreCase));
        if (captures >= 0 && captures + 1 < e.Args.Length)
        {
            base.OnStartup(e);
            OuvrirSuivi("captures");
            SuiviFenetre.Brancher(this);
            Ronde.Demarrer();
            _ = Captures.ProduireAsync(this, e.Args[captures + 1], e.Args);
            return;
        }

        _instance = InstanceUnique.Prendre(e.Args);
        if (_instance is null)
        {
            Shutdown(0);
            return;
        }
        DispatcherUnhandledException += Erreur;
        OuvrirSuivi("fenetre");
        SuiviFenetre.Brancher(this);
        SessionEnding += (_, a) =>
        {
            _quitte = true;
            Suivi.Noter("session", $"Windows se ferme : {a.ReasonSessionEnding}");
        };
        base.OnStartup(e);
        Theme.Suivre(this);
        _instance.Ecouter(() => Dispatcher.BeginInvoke(() => Ouvrir()));
        Ronde.Demarrer();
        AppliquerZone();

        // La fenêtre s'ouvre ici et pas par StartupUri dans App.xaml : WPF refuse de remettre
        // StartupUri à null, ce qui faisait planter les modes sans fenêtre (--migrer, --nettoyage-auto).
        if (!Demande(Installation.ArgumentZone) || _zone is null)
        {
            int page = Array.IndexOf(e.Args, ArgumentPage);
            Ouvrir(page >= 0 && page + 1 < e.Args.Length ? e.Args[page + 1] : null);
        }
    }

    /// <summary>Ouvre le suivi détaillé, si le réglage le demande.</summary>
    public static void OuvrirSuivi(string mode)
    {
        if (Preferences.Lire().SuiviDetaille)
            Suivi.Ouvrir(mode);
    }

    /// <summary>Montre la fenêtre, en la créant au besoin (lancement direct dans la zone), sur la page demandée.</summary>
    public void Ouvrir(string? page = null)
    {
        if (_fenetre is null)
        {
            long depart = System.Diagnostics.Stopwatch.GetTimestamp();
            _fenetre = new FenetrePrincipale();
            MainWindow = _fenetre;
            _fenetre.Closing += FermetureDemandee;
            _fenetre.Show();
            Suivi.NoterDuree("fenêtre", "construite et affichée", depart, 2);
        }
        var modele = (FenetrePrincipaleVM)_fenetre.DataContext;
        if (!_fenetre.IsVisible)
        {
            _fenetre.Show();
            modele.SectionCourante.Activer();
        }
        if (_fenetre.WindowState == WindowState.Minimized)
            _fenetre.WindowState = WindowState.Normal;
        _fenetre.Activate();
        if (page is not null)
            modele.Aller(page);
    }

    private void FermetureDemandee(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_quitte)
            return;
        if (_zone is not null && Preferences.Lire().CroixRange)
        {
            e.Cancel = true;
            // Referme les dossiers protégés et arrête les mesures, comme un changement de page.
            ((FenetrePrincipaleVM)_fenetre!.DataContext).SectionCourante.Desactiver();
            _fenetre.Hide();
            Suivi.Noter("fenêtre", "rangée dans la zone");
            return;
        }
        // Pas d'arrêt pendant la fermeture elle-même : WPF refuse de refermer une fenêtre qui se ferme.
        _quitte = true;
        Dispatcher.BeginInvoke(() => Shutdown());
    }

    public void Quitter()
    {
        if (_quitte)
            return;
        _quitte = true;
        Shutdown();
    }

    /// <summary>Ajoute ou retire l'icône de la zone selon le réglage.</summary>
    public void AppliquerZone()
    {
        bool voulue = Preferences.Lire().IconeZone;
        if (voulue && _zone is null)
            _zone = new ZoneNotification(Ouvrir, Quitter);
        else if (!voulue)
        {
            _zone?.Dispose();
            _zone = null;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _zone?.Dispose();
        Ronde.Arreter();
        _instance?.Dispose();
        Suivi.Fermer($"code {e.ApplicationExitCode}");
        base.OnExit(e);
    }

    /// <summary>Lancé par la tâche hebdomadaire des mises à jour : winget, un journal, une notification.</summary>
    private async void MettreAJourSansFenetre()
    {
        int code = 0;
        try
        {
            var suivis = Preferences.Lire().PaquetsPlanifies;
            var bilan = await Task.Run(() => Hygie.Coeur.Programmes.MisesAJourPlanifiees.ExecuterAsync(suivis));
            Notification.Afficher("Mises à jour de la semaine", bilan.Texte);
        }
        catch (Exception ex)
        {
            Journaliser(ex);
            Notification.Afficher("Mises à jour interrompues", ex.Message);
            code = 1;
        }
        Shutdown(code);
    }

    private static int NettoyerSansFenetre()
    {
        try
        {
            using var journal = JournalNettoyage.Ouvrir();
            journal.Ecrire("# nettoyage planifié");
            var bilan = NettoyageAutomatique.Executer(CatalogueNettoyage.Toutes(), Privileges.EstAdministrateur(), journal, CancellationToken.None,
                Preferences.Lire().CasesNettoyage);
            journal.Ecrire($"# bilan : {bilan.Octets} octets, {bilan.Elements} éléments, {bilan.Ignores} laissés");
            Historique.Ajouter("Nettoyage planifié", bilan.Octets, bilan.Elements);
            // Un relevé par semaine, pour que la page Suggestions sache ce qui a grossi même si on l'ouvre rarement.
            long depart = System.Diagnostics.Stopwatch.GetTimestamp();
            try { Hygie.Coeur.Suggestions.RelevesEspace.Relever(DateTime.Now, CancellationToken.None); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Journaliser(ex); }
            Suivi.NoterDuree("relevé", "taille des dossiers", depart, 60);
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
        Suivi.NoterErreur("erreur inattendue", ex);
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
        // Un essai automatique n'a personne devant l'écran : le journal suffit.
        if (!Produit.DonneesDEssai)
            MessageBox.Show($"{e.Exception.Message}\n\nDétail dans {FichierErreurs}", "Erreur inattendue",
                MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
