using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Registre;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed class ReglageVM(Reglage reglage, GestionnaireReglages gestionnaire, bool estAdmin) : ObservableObject
{
    /// <summary>Ce que disent les lecteurs d'écran.</summary>
    public override string ToString() => Nom;

    private string _etat = "";
    private bool _impose;

    public string Groupe => reglage.Groupe;
    public string Nom => reglage.Nom;
    public string Description => string.Join(" ", new[] { reglage.Description, reglage.Effet }.Where(t => t.Length > 0));
    public bool ADescription => Description.Length > 0;
    /// <summary>Une protection déjà en place avant Hygie ne se retire pas ici : la décocher affaiblirait le PC.</summary>
    public bool Modifiable => !_impose && (estAdmin || !reglage.NecessiteAdmin) && !(reglage.Groupe == CatalogueReglages.Securite && EstApplique && !gestionnaire.EstMemorise(reglage));

    public string Etat
    {
        get => _etat;
        private set => Changer(ref _etat, value);
    }

    public bool EstApplique
    {
        get => gestionnaire.EstApplique(reglage);
        set
        {
            try
            {
                if (value)
                    gestionnaire.Appliquer(reglage);
                else
                    gestionnaire.Annuler(reglage);
                Rafraichir();
            }
            catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                Rafraichir();
                Etat = $"Refusé par Windows : {e.Message.Trim()}";
            }
        }
    }

    public void Rafraichir()
    {
        Etat = gestionnaire.EstMemorise(reglage) ? "Réglé par Hygie"
            : EstApplique ? "Déjà en place" : "";
        if (!estAdmin && reglage.NecessiteAdmin && !(reglage.Groupe == CatalogueReglages.Securite && EstApplique))
            Etat = "Administrateur";
        // Ce qu'Hygie a réglé elle-même peut toujours se défaire.
        _impose = !gestionnaire.EstMemorise(reglage) && Entreprise.Impose(reglage.Id, reglage.Valeurs);
        if (_impose)
            Etat = Entreprise.Mention;
        Signaler(nameof(Modifiable));
        Signaler(nameof(EstApplique));
    }
}

public sealed class ConstatVM(Constat constat)
{
    /// <summary>Ce que disent les lecteurs d'écran.</summary>
    public override string ToString() => $"{Sujet} : {Detail}";

    public string Sujet => constat.Sujet;
    public string Detail => constat.Detail;
    public string Conseil => constat.Conseil;
    public bool AConseil => constat.Conseil.Length > 0;
    public bool EstAlerte => constat.Niveau == Niveau.Alerte;
    public bool EstBon => constat.Niveau == Niveau.Bon;
}

public sealed class ProgrammeSessionVM(string chemin)
{
    public string Chemin => chemin;
    public string Nom => Path.GetFileNameWithoutExtension(chemin);
}

public sealed class OptimisationVM : Section
{
    private const int OngletWindows = 2, OngletJeux = 3, OngletDisques = 6;

    private readonly GestionnaireReglages _gestionnaire = new(SourcesRegistre.Systeme());
    private readonly SessionDeJeu _session = new(SourcesRegistre.Systeme());
    private readonly List<ReglageVM> _reglages;
    private ModeAlimentation? _mode;
    private ProgrammeSessionVM? _programmeOuvert;
    private bool _occupe;
    private bool _arreterOneDrive = true;
    private bool _suspendreMisesAJour = true;
    private string _etatDiagnostic = "";
    private string _etatSession = "";
    private string _etatFiche = "";
    private AvisVeille _veille = new("Lecture…", ActionVeille.Aucune, "");

    public override string Titre => "Optimisation";
    public override string Icone => "\uE9F5";
    public override ICommand Rafraichir => ExaminerCommande;
    public override IReadOnlyList<string> Onglets { get; } = ["Diagnostic", "Fiche du PC", "Windows", "Jeux", "Imprimantes", "Veille", "Disques et clés"];
    public VeilleVM Veilles { get; } = new();
    public EpreuveDisqueVM Epreuve { get; } = new();
    public ImprimantesVM Imprimantes { get; } = new();

    /// <summary>Les batteries d'un portable ; vide sur un PC fixe, et la carte reste cachée.</summary>
    public ObservableCollection<Hygie.Coeur.Entretien.EtatBatterie> Batteries { get; } = [];
    public bool ABatterie => Batteries.Count > 0;
    public ICommand RapportBatterieCommande { get; } = new CommandeAsynchrone(async () =>
    {
        if (await Hygie.Coeur.Entretien.Batterie.RapportAsync() is { } rapport)
            Lancement.Ouvrir(rapport);
    });
    public override IEnumerable<(string, string, Action)> Contenu =>
        _reglages.Select(r => (r.Nom, $"{r.Groupe} {r.Description}", new Action(() => Onglet = r.Groupe == CatalogueReglages.Jeux ? OngletJeux : OngletWindows)))
            .Append(("Mode d'alimentation", "haute performance batterie énergie", () => Onglet = 0))
            .Append(("Vérifier une clé USB ou un disque", "fausse capacité vitesse carte sd vieux abîmé", () => Onglet = OngletDisques))
            .Append(("Session de jeu", "fermer programmes pause", () => Onglet = OngletJeux));

    public bool EstAdmin { get; } = Privileges.EstAdministrateur();
    public bool AOneDrive { get; } = SessionDeJeu.TrouverOneDrive() is not null;
    public ObservableCollection<ConstatVM> Constats { get; } = [];
    public ObservableCollection<ModeAlimentation> Modes { get; } = [];
    public ObservableCollection<ProgrammeSessionVM> ProgrammesSession { get; } = [];
    public ObservableCollection<ProgrammeSessionVM> ProgrammesOuverts { get; } = [];
    public ICollectionView ReglagesWindows { get; }
    public IReadOnlyList<ReglageVM> ReglagesJeux { get; }

    public ICommand ExaminerCommande { get; }
    public ICommand TrimCommande { get; }
    public ICommand RelancerEnAdminCommande { get; }
    public ICommand SessionCommande { get; }
    public ICommand ParcourirCommande { get; }
    public ICommand RetirerProgrammeCommande { get; }
    public ICommand VeilleCommande { get; }

    /// <summary>Le fichier de veille prolongée, et le seul geste proposé.</summary>
    public AvisVeille Veille
    {
        get => _veille;
        private set
        {
            Changer(ref _veille, value);
            Signaler(nameof(AVeilleAction));
        }
    }

    public bool AVeilleAction => Veille.Action != ActionVeille.Aucune;

    /// <summary>De quoi est fait le PC ; lu une fois, au premier passage sur la page.</summary>
    public ObservableCollection<ThemeFiche> Fiche { get; } = [];
    public ICommand CopierFicheCommande { get; }
    public string EtatFiche { get => _etatFiche; private set => Changer(ref _etatFiche, value); }

    public ModeAlimentation? Mode
    {
        get => _mode;
        set
        {
            if (value is null || value == _mode)
                return;
            if (Alimentation.Activer(value.Id))
                Changer(ref _mode, value);
            else
                EtatDiagnostic = "Windows a refusé le changement de mode d'alimentation.";
            Signaler(nameof(Mode));
        }
    }

    /// <summary>Choisir un programme dans la liste l'ajoute, puis la liste se vide.</summary>
    public ProgrammeSessionVM? ProgrammeOuvert
    {
        get => _programmeOuvert;
        set
        {
            if (value is not null)
                Ajouter(value.Chemin);
            _programmeOuvert = null;
            Application.Current.Dispatcher.BeginInvoke(() => Signaler(nameof(ProgrammeOuvert)));
        }
    }

    public bool ArreterOneDrive
    {
        get => _arreterOneDrive && AOneDrive;
        set => Changer(ref _arreterOneDrive, value);
    }

    public bool SuspendreMisesAJour
    {
        get => _suspendreMisesAJour && EstAdmin;
        set => Changer(ref _suspendreMisesAJour, value);
    }

    public string EtatDiagnostic
    {
        get => _etatDiagnostic;
        private set => Changer(ref _etatDiagnostic, value);
    }

    public string EtatSession
    {
        get => _etatSession;
        private set => Changer(ref _etatSession, value);
    }

    public bool SessionEnCours => _session.EnCours() is not null;
    public string TexteBoutonSession => SessionEnCours ? "Terminer la session" : "Commencer la session";

    public OptimisationVM()
    {
        _reglages = CatalogueReglages.Tous.Where(r => r.Groupe != CatalogueReglages.Securite).Select(r => new ReglageVM(r, _gestionnaire, EstAdmin)).ToList();
        ReglagesWindows = new ListCollectionView(_reglages.Where(r => r.Groupe != CatalogueReglages.Jeux).ToList());
        ReglagesWindows.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ReglageVM.Groupe)));
        ReglagesJeux = _reglages.Where(r => r.Groupe == CatalogueReglages.Jeux).ToList();

        ExaminerCommande = new CommandeAsynchrone(ExaminerAsync, () => !_occupe);
        TrimCommande = new CommandeAsynchrone(TrimAsync, () => !_occupe);
        RelancerEnAdminCommande = new Commande(Elevation.Relancer, () => !EstAdmin);
        SessionCommande = new CommandeAsynchrone(BasculerSessionAsync, () => !_occupe);
        ParcourirCommande = new Commande(() =>
        {
            var dialogue = new Microsoft.Win32.OpenFileDialog { Filter = Langue.T("Programmes|*.exe"), Title = Langue.T("Programme à fermer pendant le jeu") };
            if (dialogue.ShowDialog() == true)
                Ajouter(dialogue.FileName);
        });
        CopierFicheCommande = new Commande(() => EtatFiche = PressePapiers.Copier(FichePc.EnTexte(Fiche))
            ? "Copiée. Elle ne contient ni numéro de série, ni nom d'utilisateur, ni adresse."
            : "Le presse-papiers est occupé par un autre programme : réessaie.", () => Fiche.Count > 0);
        VeilleCommande = new CommandeAsynchrone(AppliquerVeilleAsync, () => !_occupe && EstAdmin && AVeilleAction);
        RetirerProgrammeCommande = new Commande(o =>
        {
            Preferences.Modifier(p => p.ProgrammesSession.Remove(((ProgrammeSessionVM)o!).Chemin));
            LireSession();
        });
    }

    public override int Onglet
    {
        get => base.Onglet;
        set
        {
            base.Onglet = value;
            OuvrirDisques();
        }
    }

    /// <summary>Une clé vient souvent d'être branchée : la liste se relit à chaque passage.</summary>
    private void OuvrirDisques()
    {
        if (Onglet == OngletDisques)
            Epreuve.Ouvrir();
    }

    public override void Activer()
    {
        OuvrirDisques();
        foreach (var r in _reglages)
            r.Rafraichir();
        Modes.Clear();
        foreach (var m in Alimentation.Lister())
            Modes.Add(m);
        var actif = Alimentation.Actif();
        _mode = Modes.FirstOrDefault(m => m.Id == actif);
        Signaler(nameof(Mode));
        LireSession();
        _ = LireVeilleAsync();
        _ = LireBatterieAsync();
        Imprimantes.ChargerSiPerime();
        Veilles.ChargerSiPerime();
        _ = ExaminerAsync();
        if (Fiche.Count == 0)
            _ = LireFicheAsync();
    }

    private bool _batterieLue;

    private async Task LireBatterieAsync()
    {
        if (_batterieLue)
            return;
        _batterieLue = true;
        IReadOnlyList<Hygie.Coeur.Entretien.EtatBatterie> liste;
        try
        {
            liste = Demonstration.Active ? Demonstration.Batteries()
                : await Task.Run(Hygie.Coeur.Entretien.Batterie.Presente) ? await Hygie.Coeur.Entretien.Batterie.LireAsync() : [];
        }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            // Le rapport de Windows demande parfois plus d'une minute sur un PC chargé : à refaire à la prochaine visite.
            Suivi.NoterErreur("batterie", e);
            _batterieLue = false;
            return;
        }
        Batteries.Clear();
        foreach (var b in liste)
            Batteries.Add(b);
        Signaler(nameof(ABatterie));
    }

    private async Task LireVeilleAsync()
    {
        try
        {
            Veille = VeilleProlongee.Juger(Demonstration.Active
                ? new EtatVeille(true, false, false, 12_800L * 1024 * 1024)
                : await Task.Run(VeilleProlongee.Lire));
        }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            Suivi.NoterErreur("veille prolongée", e);
            Veille = new($"Windows n'a pas répondu : {e.Message.Trim()}", ActionVeille.Aucune, "");
        }
    }

    private async Task AppliquerVeilleAsync()
    {
        var action = Veille.Action;
        if (action == ActionVeille.Desactiver && MessageBox.Show("Couper la veille prolongée ? Le fichier hiberfil.sys est effacé et sa place rendue. "
                + "« Réactiver » le recrée à tout moment.", "Veille prolongée", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        _occupe = true;
        try
        {
            var refus = await VeilleProlongee.AppliquerAsync(action);
            await LireVeilleAsync();
            if (refus is not null)
                EtatDiagnostic = $"Windows a refusé : {refus}";
        }
        catch (Exception e) when (e is TimeoutException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            EtatDiagnostic = $"powercfg n'a pas abouti : {e.Message.Trim()}";
        }
        finally
        {
            _occupe = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private async Task LireFicheAsync()
    {
        EtatFiche = "Lecture…";
        try
        {
            var fiche = Demonstration.Active ? Demonstration.Fiche() : await Task.Run(FichePc.Lire);
            Fiche.Clear();
            foreach (var theme in fiche)
                Fiche.Add(theme);
            EtatFiche = "";
        }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            Suivi.NoterErreur("fiche du PC", e);
            EtatFiche = $"La fiche n'a pas pu être lue : {e.Message.Trim()}";
        }
        CommandManager.InvalidateRequerySuggested();
    }

    private async Task ExaminerAsync()
    {
        if (_occupe)
            return;
        _occupe = true;
        try
        {
            // En démonstration, rien du vrai PC : ces images peuvent être publiées.
            var constats = Demonstration.Active ? Demonstration.Constats() : await Task.Run(() => Diagnostic.Examiner(DateTime.Now));
            Constats.Clear();
            foreach (var c in constats)
                Constats.Add(new ConstatVM(c));
        }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            Suivi.NoterErreur("diagnostic", e);
            EtatDiagnostic = $"Examen incomplet : {e.Message.Trim()}";
        }
        finally
        {
            _occupe = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>« defrag /L » n'envoie que le TRIM : aucune défragmentation. Windows demande l'autorisation une fois.</summary>
    private async Task TrimAsync()
    {
        var lecteurs = await Task.Run(Diagnostic.LecteursSsd);
        if (lecteurs.Count == 0)
        {
            EtatDiagnostic = "Aucun SSD trouvé.";
            return;
        }
        _occupe = true;
        EtatDiagnostic = "TRIM en cours…";
        try
        {
            using var defrag = Process.Start(new ProcessStartInfo(OutilsWindows.Chemin("defrag.exe"), string.Join(" ", lecteurs) + " /L")
            {
                UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden,
            })!;
            await defrag.WaitForExitAsync();
            EtatDiagnostic = defrag.ExitCode == 0 ? $"TRIM relancé sur {string.Join(", ", lecteurs)}." : $"Windows a répondu par le code {defrag.ExitCode}.";
        }
        catch (Win32Exception e)
        {
            EtatDiagnostic = e.NativeErrorCode == 1223 ? "TRIM annulé." : e.Message;
        }
        finally { _occupe = false; }
        await ExaminerAsync();
    }

    private void Ajouter(string chemin)
    {
        if (Path.GetFileNameWithoutExtension(chemin).Equals("Hygie", StringComparison.OrdinalIgnoreCase))
            return;
        Preferences.Modifier(p =>
        {
            if (!p.ProgrammesSession.Contains(chemin, StringComparer.OrdinalIgnoreCase))
                p.ProgrammesSession.Add(chemin);
        });
        LireSession();
    }

    private void LireSession()
    {
        var choisis = Preferences.Lire().ProgrammesSession;
        ProgrammesSession.Clear();
        foreach (var c in choisis)
            ProgrammesSession.Add(new ProgrammeSessionVM(c));
        ProgrammesOuverts.Clear();
        foreach (var c in SessionDeJeu.Ouverts().Except(choisis, StringComparer.OrdinalIgnoreCase))
            ProgrammesOuverts.Add(new ProgrammeSessionVM(c));
        if (_session.EnCours() is { } e)
            EtatSession = $"Session en cours depuis le {e.Debut:dd/MM à HH:mm}.";
        Signaler(nameof(SessionEnCours));
        Signaler(nameof(TexteBoutonSession));
    }

    private async Task BasculerSessionAsync()
    {
        bool terminer = SessionEnCours;
        var programmes = ProgrammesSession.Select(p => p.Chemin).ToList();
        if (!terminer && programmes.Count > 0
            && MessageBox.Show("Ces programmes seront priés de se fermer, puis rouverts à la fin :\n\n" + string.Join("\n", ProgrammesSession.Select(p => "• " + p.Nom))
                + "\n\nEnregistre ton travail d'abord.", "Session de jeu", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        _occupe = true;
        bool oneDrive = ArreterOneDrive, misesAJour = SuspendreMisesAJour;
        EtatSession = terminer ? "Rétablissement…" : "Préparation…";
        try
        {
            var remarques = await Task.Run(() => terminer ? _session.Terminer() : _session.Commencer(programmes, oneDrive, misesAJour));
            LireSession();
            EtatSession = (terminer ? "Session terminée" : "Session commencée")
                + (remarques.Count > 0 ? ". " + string.Join(" ", remarques) : terminer ? ", tout est rétabli." : ". Bon jeu !");
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException or Win32Exception
            or System.Runtime.InteropServices.COMException)
        {
            EtatSession = e.Message;
        }
        finally { _occupe = false; }
    }
}
