using System.IO;
using System.Windows;
using System.Windows.Threading;
using Hygie.App.VuesModeles;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Systeme;

namespace Hygie.App;

public partial class App : Application
{
    private InstanceUnique? _instance;
    private ZoneNotification? _zone;
    private FenetrePrincipale? _fenetre;
    private bool _quitte;

    /// <summary>Détail complet des erreurs imprévues, pour pouvoir les diagnostiquer après coup.</summary>
    public static string FichierErreurs { get; } = Path.Combine(Produit.Donnees, "erreurs.log");

    protected override void OnStartup(StartupEventArgs e)
    {
        Blindage.Poser();
        var arguments = OuvertureAdministrateur.Recevoir(e.Args, out bool parTache);
        bool Demande(string argument) => arguments.Contains(argument, StringComparer.OrdinalIgnoreCase);

        // Les phrases se font en français, nombres et dates compris, quel que soit Windows : la traduction part de là.
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
        int langue = Array.IndexOf(arguments, Captures.ArgumentLangue);
        Langue.ChoisirCode(langue >= 0 && langue + 1 < arguments.Length ? arguments[langue + 1] : Demande(Captures.Argument) ? "fr" : Preferences.Lire().Langue,
            Demonstration.Active ? code => System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream($"Hygie.Langues.demonstration-{code}.json") : null);

        // Dessiner par la carte graphique charge son pilote pour de bon : 60 Mo et mille descripteurs de plus, gardés même
        // fenêtre fermée. Ces pages ne bougent pas : le processeur les dessine aussi vite (mesuré le 16/12/2026).
        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;

        // L'application vit tant qu'on ne la quitte pas : la fenêtre peut se ranger dans la zone de notification.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        if (Demande(Installation.ArgumentDesinstaller))
        {
            base.OnStartup(e);
            // Dans Program Files, rien ne s'efface sans ces droits : demandés avant la question, pas au milieu.
            if (OuvertureAdministrateur.DossierSur(Environment.ProcessPath!) && !Privileges.EstAdministrateur())
            {
                Shutdown(Elevation.Executer(string.Join(' ', e.Args)) ?? 2);
                return;
            }
            Shutdown(Desinstallation.Executer(Demande(Installation.ArgumentSilencieux)));
            return;
        }
        if (Demande(OuvertureAdministrateur.ArgumentActiver) || Demande(OuvertureAdministrateur.ArgumentRetirer))
        {
            Shutdown(ReglerAdministrateur(Demande(OuvertureAdministrateur.ArgumentActiver), arguments.FirstOrDefault(a => a.StartsWith("S-1-", StringComparison.Ordinal))));
            return;
        }
        if (Demande(Installation.ArgumentQuitter))
        {
            Shutdown(InstanceUnique.FaireQuitter(TimeSpan.FromSeconds(15)) ? 0 : 1);
            return;
        }
        if (Demande(Installation.ArgumentInscrire))
        {
            // Lancé par l'installateur, pour se déclarer à Windows.
            Installation.Inscrire(Environment.ProcessPath!);
            Installation.Rattacher(Environment.ProcessPath!);
            Installation.PoserRaccourci(Environment.ProcessPath!);
            Shutdown(0);
            return;
        }
        if (Privileges.EstAdministrateur())
            try { DossierDonnees.Ancrer(Produit.Donnees); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(ex.Message, Produit.Nom, MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(1);
                return;
            }
        if (Demande(NettoyagePlanifie.Argument))
        {
            // Lancé par la tâche planifiée : pas de fenêtre, pas de question, un journal et l'historique.
            OuvrirSuivi("nettoyage-planifie");
            Shutdown(NettoyerSansFenetre());
            return;
        }
        if (Demande(Hygie.Coeur.Sauvegarde.PassageSauvegarde.Argument))
        {
            OuvrirSuivi("sauvegarde");
            Shutdown(SauvegarderSansFenetre());
            return;
        }
        if (Demande(NettoyagePlanifie.ArgumentMisesAJour))
        {
            OuvrirSuivi("mises-a-jour");
            MettreAJourSansFenetre();
            return;
        }
        int captures = Array.FindIndex(arguments, a => a.Equals(Captures.Argument, StringComparison.OrdinalIgnoreCase));
        if (captures >= 0 && captures + 1 < arguments.Length)
        {
            base.OnStartup(e);
            OuvrirSuivi("captures");
            SuiviFenetre.Brancher(this);
            // Sans dossier d'essai, la démonstration écrirait dans les vraies données : elle s'arrête en le disant.
            if (Demande(Demonstration.Argument) && !Produit.DonneesDEssai)
            {
                Directory.CreateDirectory(arguments[captures + 1]);
                File.WriteAllText(Path.Combine(arguments[captures + 1], "rapport.txt"),
                    $"La démonstration exige la variable {Produit.VariableDonnees} : rien n'a été produit.\n");
                Shutdown(2);
                return;
            }
            // Un vrai veilleur noterait de vrais noms au milieu du PC inventé.
            if (Demande(Demonstration.Argument))
                Demonstration.Preparer();
            else
                Ronde.Demarrer();
            _ = Captures.ProduireAsync(this, arguments[captures + 1], arguments);
            return;
        }

        _instance = InstanceUnique.Prendre(arguments);
        if (_instance is null)
        {
            Shutdown(0);
            return;
        }
        // L'Hygie ouverte par la tâche attend que celle-ci ait rendu la place.
        if (!parTache && !Produit.DonneesDEssai && !Privileges.EstAdministrateur()
            && OuvertureAdministrateur.Ouvrir(Environment.ProcessPath!, [OuvertureAdministrateur.ArgumentApres, $"{Environment.ProcessId}", .. arguments]))
        {
            Shutdown(0);
            return;
        }
        if (!Produit.DonneesDEssai && Privileges.EstAdministrateur())
            _ = Task.Run(() => Sceaux.Ranger(Sauvegardes.Dossier));
        // Planifiés avant la v1.15.1, les passages hebdomadaires n'ont pas encore ces droits : Windows en demanderait à chaque logiciel.
        if (!Produit.DonneesDEssai && OuvertureAdministrateur.Accordee)
            _ = Task.Run(() =>
            {
                OuvertureAdministrateur.Renforcer(Environment.ProcessPath!);
                NettoyagePlanifie.Accorder(Environment.ProcessPath!, eleve: true);
            });
        DispatcherUnhandledException += Erreur;
        OuvrirSuivi("fenetre");
        SuiviFenetre.Brancher(this);
        SessionEnding += (_, a) =>
        {
            if (RetenueArret.EnCours)
            {
                a.Cancel = true;
                return;
            }
            _quitte = true;
            Suivi.Noter("session", $"Windows se ferme : {a.ReasonSessionEnding}");
        };
        base.OnStartup(e);
        Theme.Suivre(this);
        TailleTexte.Suivre(Dispatcher);
        _instance.Ecouter(() => Dispatcher.BeginInvoke(() => Ouvrir()), () => Dispatcher.BeginInvoke(QuitterSurDemande));
        Ronde.Demarrer();
        // Un essai automatique ne demande rien à Internet.
        if (!Produit.DonneesDEssai)
        {
            VeilleVersion.Demarrer();
            VeilleLogiciels.Demarrer();
            VeilleFailles.Demarrer();
            AnnonceRapport.Demarrer();
            VeilleFamille.Demarrer();
            VeilleWindows.Demarrer();
            VeilleGaranties.Demarrer();
        }
        AppliquerZone();

        // La fenêtre s'ouvre ici et pas par StartupUri dans App.xaml : WPF refuse de remettre
        // StartupUri à null, ce qui faisait planter les modes sans fenêtre (--inscrire, --nettoyage-auto).
        if (!Demande(Installation.ArgumentZone) || _zone is null)
        {
            int page = Array.IndexOf(arguments, OuvertureAdministrateur.ArgumentPage);
            Ouvrir(page >= 0 && page + 1 < arguments.Length ? arguments[page + 1] : null);
        }
    }

    /// <summary>Lancé en administrateur par les Réglages ou l'installation, pour ce seul geste.</summary>
    private static int ReglerAdministrateur(bool activer, string? compte)
    {
        try
        {
            if (activer)
                OuvertureAdministrateur.Activer(Environment.ProcessPath!, compte);
            else
                OuvertureAdministrateur.Retirer(Environment.ProcessPath!);
            return 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or IOException)
        {
            Journaliser(ex);
            return 1;
        }
    }

    /// <summary>Ouvre le suivi détaillé, si le réglage le demande.</summary>
    public static void OuvrirSuivi(string mode)
    {
        if (Preferences.Lire().SuiviDetaille)
            Suivi.Ouvrir(mode);
    }

    public bool FenetreVisible => _fenetre is { IsVisible: true };

    /// <summary>Montre la fenêtre, en la créant au besoin (lancement direct dans la zone), sur la page demandée.</summary>
    public void Ouvrir(string? page = null)
    {
        if (_fenetre is null)
        {
            long depart = System.Diagnostics.Stopwatch.GetTimestamp();
            _fenetre = new FenetrePrincipale();
            MainWindow = _fenetre;
            _fenetre.Closing += FermetureDemandee;
            _fenetre.ReprendrePlace();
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
            _ = AllegerAsync();
            return;
        }
        if (!AccepterDeFermer())
        {
            e.Cancel = true;
            return;
        }
        // Pas d'arrêt pendant la fermeture elle-même : WPF refuse de refermer une fenêtre qui se ferme.
        _quitte = true;
        Dispatcher.BeginInvoke(() => Shutdown());
    }

    /// <summary>Rangée pour de bon, Hygie rend à Windows la mémoire que les pages ont laissée derrière elles.</summary>
    private async Task AllegerAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(20));
        if (_quitte || _fenetre?.IsVisible != false)
            return;
        await Task.Run(() => GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true));
        Suivi.Etat();
    }

    /// <summary>Demandé par l'installation d'une nouvelle version. Un travail en cours passe avant : l'installateur le dira.</summary>
    private void QuitterSurDemande()
    {
        if (RetenueArret.EnCours || Hygie.Coeur.Programmes.PassageMisesAJour.EnCours || CommandeAsynchrone.UneEnCours || System.Windows.Interop.ComponentDispatcher.IsThreadModal)
        {
            Suivi.Noter("session", "fermeture demandée, refusée : un travail est en cours");
            return;
        }
        Suivi.Noter("session", "fermeture demandée par l'installation");
        (_fenetre?.DataContext as FenetrePrincipaleVM)?.SectionCourante.Desactiver();
        _fenetre?.RetenirPlace();
        Quitter();
    }

    /// <summary>Un nettoyage, une copie ou une installation en route s'arrêterait net : l'utilisateur en décide.</summary>
    /// <param name="commandes">Celles qui sont ouvertes sans travailler, à ne pas compter.</param>
    internal static bool AccepterDeFermer(int commandes = 0)
    {
        if (Produit.DonneesDEssai || !RetenueArret.EnCours && CommandeAsynchrone.Ouvertes <= commandes)
            return true;
        bool oui = MessageBox.Show("Hygie travaille encore. Fermer maintenant arrête ce travail là où il en est.\n\nFermer quand même ?",
            Produit.Nom, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
        Suivi.Noter("session", $"fermeture pendant un travail : {(oui ? "acceptée" : "refusée")}");
        return oui;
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
            _zone = new ZoneNotification(Ouvrir, () =>
            {
                if (AccepterDeFermer())
                    Quitter();
            });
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
        VeilleVersion.Arreter();
        VeilleLogiciels.Arreter();
        VeilleFailles.Arreter();
        AnnonceRapport.Arreter();
        VeilleFamille.Arreter();
        VeilleWindows.Arreter();
        VeilleGaranties.Arreter();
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
            var p = Preferences.Lire();
            if (p.AttendreCalme && !await Task.Run(AttendreCalme))
            {
                Shutdown(0);
                return;
            }
            var avant = await Task.Run(() => Hygie.Coeur.Supervision.AvantApres.Observer(DateTime.Now, automatique: true).Etat);
            var bilan = await Task.Run(() => MisesAJourPlanifiees.ExecuterAsync(ChoixSuivi.Lire(p), ouvert: p.LaisserOuverts ? ProgrammesOuverts.Est : null, echecs: p.EchecsPlanifies));
            Preferences.Modifier(x => x.EchecsPlanifies = p.EchecsPlanifies);
            if (bilan.Faites.Count > 0)
                VuesModeles.AvantApresVM.Garder(avant);
            // Un passage quotidien qui n'a rien fait n'a rien à dire.
            if (bilan.Faites.Count + bilan.Echouees.Count > 0 || NettoyagePlanifie.Lire(NettoyagePlanifie.NomMisesAJour) is not { Quotidien: true })
                Notification.Afficher("Mises à jour planifiées", bilan.Texte + (bilan.Faites.Count > 0 ? await VuesModeles.AvantApresVM.DireAjoutsAsync() : ""));
        }
        catch (Exception ex)
        {
            Journaliser(ex);
            Notification.Afficher("Mises à jour interrompues", ex.Message);
            code = 1;
        }
        Shutdown(code);
    }

    /// <summary>Faux si un installateur d'Hygie a demandé la place pendant l'attente.</summary>
    private static bool AttendreCalme()
    {
        using var place = InstanceUnique.DemandeDePlace();
        var libre = Hygie.Coeur.Surveillance.PcLibre.Attendre(TimeSpan.FromHours(4), pause => !place.WaitOne(pause));
        if (!libre)
            Suivi.Noter("mises à jour", "passage abandonné : un installateur demande la place");
        return libre;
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
            var laisses = bilan.Ignores == 0 ? "" : $", {Mots.Nombre(bilan.Ignores, "laissé")} (en cours d'utilisation)";
            Notification.Afficher("Nettoyage terminé",
                $"{FormatTaille.Texte(bilan.Octets)} libérés, {Mots.Nombre(bilan.Elements, "élément supprimé")}{laisses}.");
            // Un relevé par semaine, pour que la page Suggestions sache ce qui a grossi même si on l'ouvre rarement. Après
            // l'annonce, et borné : sur un disque lent plein de petits fichiers, peser les dossiers prend des minutes.
            if (Hygie.Coeur.Suggestions.RelevesEspace.DejaPris(DateTime.Now))
                return 0;
            long depart = System.Diagnostics.Stopwatch.GetTimestamp();
            using (var limite = new CancellationTokenSource(TimeSpan.FromMinutes(10)))
                try { Hygie.Coeur.Suggestions.RelevesEspace.Relever(DateTime.Now, limite.Token); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Journaliser(ex); }
                catch (OperationCanceledException) { Suivi.Noter("relevé", "abandonné après dix minutes"); }
            Suivi.NoterDuree("relevé", "taille des dossiers", depart, 60);
            return 0;
        }
        catch (Exception ex)
        {
            Journaliser(ex);
            Notification.Afficher("Nettoyage interrompu", $"Détail dans {FichierErreurs}");
            return 1;
        }
    }

    /// <summary>Lancé toutes les heures par la tâche : ne copie que si c'est l'heure et que le disque est là, sans fenêtre.</summary>
    private static int SauvegarderSansFenetre()
    {
        try
        {
            var maintenant = DateTime.Now;
            // L'un après l'autre : un second endroit absent ou plein n'empêche pas le premier, ni l'inverse.
            var codes = Preferences.Lire().Sauvegardes.Where(s => s.EstDue(maintenant)).Select(s => SauvegarderVers(s, maintenant)).ToList();
            if (VeilleFamille.Passer() is { } annonce)
                Notification.Afficher("Un PC de la maison a besoin de toi", annonce, Hygie.Coeur.Sauvegarde.PcDeLaFamille.Page);
            return codes.Count == 0 ? 0 : codes.Max();
        }
        catch (Exception ex)
        {
            Journaliser(ex);
            return 1;
        }
    }

    private static int SauvegarderVers(Hygie.Coeur.Sauvegarde.ReglageSauvegarde reglage, DateTime maintenant)
    {
        var (nom, jours) = Preferences.Lire().Sauvegarde?.Volume == reglage.Volume
            ? ("Sauvegarde", Hygie.Coeur.Sauvegarde.PassageSauvegarde.JoursAvantRappel) : ("Seconde sauvegarde", Hygie.Coeur.Sauvegarde.PassageSauvegarde.JoursAvantRappelSecond);
        var issue = Hygie.Coeur.Sauvegarde.PassageSauvegarde.Passer(reglage, maintenant, null, CancellationToken.None);
        if (Hygie.Coeur.Sauvegarde.PassageSauvegarde.Annonce(reglage, issue, maintenant, jours) is { } texte)
        {
            Notification.Afficher(issue.Bilan is null ? $"{nom} en retard" : nom, texte, Hygie.Coeur.Sauvegarde.CopieSauvegarde.Page);
            if (issue.Bilan is null or { Arret: not null } or { Doute: not null })
                Preferences.Modifier(p => { if (Hygie.Coeur.Sauvegarde.PassageSauvegarde.De(p, reglage.Volume) is { } s) s.DernierRappel = maintenant; });
        }
        // Le disque est là, la copie vient d'être faite : le bon moment pour en relire une part, une fois par mois.
        if (issue.Bilan is { Arret: null } && Hygie.Coeur.Sauvegarde.PassageSauvegarde.De(Preferences.Lire(), reglage.Volume) is { } apres && apres.ControleDu(maintenant)
            && Hygie.Coeur.Sauvegarde.PassageSauvegarde.Controler(apres, maintenant, 512L << 20, null, CancellationToken.None).Bilan is { Bon: false } controle)
            Notification.Afficher($"{nom} à regarder", controle.Texte, Hygie.Coeur.Sauvegarde.CopieSauvegarde.Page);
        return issue.Bilan is { Arret: null } || issue.Bilan is null ? 0 : 1;
    }

    internal static void Journaliser(Exception ex)
    {
        Suivi.NoterErreur("erreur inattendue", ex);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FichierErreurs)!);
            DossierDonnees.Ajouter(FichierErreurs, $"--- {DateTime.Now:dd/MM/yyyy HH:mm:ss}\n{ex}\n\n");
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
