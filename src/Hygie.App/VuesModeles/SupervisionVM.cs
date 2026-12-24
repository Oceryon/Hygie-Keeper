using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using Hygie.Coeur.Supervision;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

/// <summary>Une ligne du journal de supervision.</summary>
public sealed class EvenementVM
{
    public EvenementVM(Evenement e, Veilleur? veilleur, bool nouveau, Action<Veilleur> regler)
    {
        Evenement = e;
        EstNouveau = nouveau;
        NomVeilleur = veilleur?.Nom ?? e.Veilleur;
        Groupe = veilleur?.Groupe ?? "";
        Page = veilleur?.Page ?? "";
        ReglerCommande = new Commande(() => regler(veilleur!), () => veilleur is not null);
        MontrerCommande = new Commande(() => EnvoiCorbeille.Montrer(e.Chemin!));
        AllerCommande = new Commande(() => FenetrePrincipaleVM.Courante?.Aller(Page));
        AMontrer = e.Chemin is not null && (File.Exists(e.Chemin) || Directory.Exists(e.Chemin));
    }

    public Evenement Evenement { get; }
    public string NomPage => FenetrePrincipaleVM.Courante?.Nommer(Page) ?? Page;
    public string Titre => Evenement.Titre;
    public string Detail => Evenement.Detail;
    public string Heure => $"{Evenement.Date:HH:mm}";
    public string Jour => Evenement.Date.Date == DateTime.Today ? "Aujourd'hui"
        : Evenement.Date.Date == DateTime.Today.AddDays(-1) ? "Hier"
        : Evenement.Date.ToString("dddd d MMMM", System.Globalization.CultureInfo.GetCultureInfo("fr-FR"));
    public string NomVeilleur { get; }
    public string Groupe { get; }
    public string Page { get; }
    public bool EstNouveau { get; }
    public bool EstAttention => Evenement.Gravite == Gravite.Attention;
    public bool EstAlerte => Evenement.Gravite == Gravite.Alerte;
    public bool AMontrer { get; }
    public bool AUnePage => Page.Length > 0;
    public ICommand MontrerCommande { get; }
    public ICommand AllerCommande { get; }
    public ICommand ReglerCommande { get; }

    /// <summary>Lu par les lecteurs d'écran.</summary>
    public override string ToString() => $"{Heure}, {Titre}. {Detail}";
}

public sealed record SeuilVM(int Valeur, string Texte);

/// <summary>Un veilleur et ses réglages ; tout s'applique à l'instant.</summary>
public sealed class VeilleurVM : ObservableObject
{
    private readonly Veilleur _veilleur;
    private ReglageVeilleur _reglage;
    private string _etat = "";
    private bool _enPanne;

    public VeilleurVM(Veilleur veilleur, Preferences preferences)
    {
        _veilleur = veilleur;
        _reglage = veilleur.Reglage(preferences);
        // Un seuil écrit à la main dans preferences.json reste proposé.
        Seuils = veilleur.Seuils.Count == 0 ? [] : [.. veilleur.Seuils.Append(_reglage.Seuil).Distinct().Order().Select(s => new SeuilVM(s, $"{s} {veilleur.Unite}"))];
        Disponible = !veilleur.NecessiteAdmin || Privileges.EstAdministrateur();
    }

    public Veilleur Veilleur => _veilleur;
    public string Nom => _veilleur.Nom;
    public string Groupe => _veilleur.Groupe;
    public string Description => _veilleur.Description;
    public bool Disponible { get; }
    public bool ADesDossiers => _veilleur.Id == Veilleur.Dossiers;
    public IReadOnlyList<SeuilVM> Seuils { get; }
    public bool AUnSeuil => Seuils.Count > 0;

    public bool Actif
    {
        get => _reglage.Actif;
        set => Regler(_reglage with { Actif = value });
    }

    public bool Notifier
    {
        get => _reglage.Notifier;
        set => Regler(_reglage with { Notifier = value });
    }

    public SeuilVM? Seuil
    {
        get => Seuils.FirstOrDefault(s => s.Valeur == _reglage.Seuil);
        set
        {
            if (value is not null)
                Regler(_reglage with { Seuil = value.Valeur });
        }
    }

    public string Etat
    {
        get => _etat;
        private set => Changer(ref _etat, value);
    }

    public bool EnPanne
    {
        get => _enPanne;
        private set => Changer(ref _enPanne, value);
    }

    private void Regler(ReglageVeilleur voulu)
    {
        if (voulu == _reglage)
            return;
        _reglage = voulu;
        Ronde.Regler(p => _veilleur.Regler(p, voulu));
        Signaler("");
        Rafraichir();
    }

    public void Relire(Preferences preferences)
    {
        _reglage = _veilleur.Reglage(preferences);
        Signaler("");
        Rafraichir();
    }

    public void Rafraichir()
    {
        var etat = Ronde.Courant?.Etat(_veilleur.Id);
        EnPanne = Actif && etat?.Panne is not null;
        Etat = !Disponible ? "Windows ne l'accorde qu'à Hygie lancée en administrateur."
            : !Actif ? ""
            : etat is null ? "Premier passage à venir."
            : etat.Panne is { } panne ? $"Illisible sur ce PC pour l'instant : {panne}"
            : $"Dernier passage {Il_y_a(DateTime.Now - etat.Dernier)}.";
    }

    private static string Il_y_a(TimeSpan d) => d.TotalSeconds < 60 ? "à l'instant" : d.TotalMinutes < 60 ? $"il y a {d.TotalMinutes:N0} min" : $"il y a {d.TotalHours:N0} h";

    public bool Contient(string texte) => RechercheTexte.ContientLu(texte, Nom, Description, Groupe);

    public override string ToString() => Nom;
}

/// <summary>Les veilleurs d'un thème, à couper ou activer d'un geste.</summary>
public sealed class ThemeVM(string nom, IReadOnlyList<VeilleurVM> veilleurs, Action<string, bool> basculer) : ObservableObject
{
    private readonly IReadOnlyList<VeilleurVM> _tous = veilleurs;
    private IReadOnlyList<VeilleurVM> _montres = veilleurs;

    public string Nom => nom;
    public ICommand ActiverCommande { get; } = new Commande(() => basculer(nom, true));
    public ICommand CouperCommande { get; } = new Commande(() => basculer(nom, false));

    /// <summary>Ceux que la recherche retient.</summary>
    public IReadOnlyList<VeilleurVM> Montres
    {
        get => _montres;
        private set
        {
            if (Changer(ref _montres, value))
                Signaler(nameof(ADesVeilleurs));
        }
    }

    public bool ADesVeilleurs => _montres.Count > 0;

    public void Chercher(string texte) => Montres = _tous.Where(v => v.Contient(texte)).ToList();

    public override string ToString() => nom;
}

public sealed record ChoixTexteVM(string Nom, string Valeur)
{
    public override string ToString() => Nom;
}

public sealed record ChoixVM(string Nom, int Valeur)
{
    public override string ToString() => Nom;
}

public sealed class SupervisionVM : Section
{
    private const int OngletEvenements = 0, OngletSemaine = 1, OngletMois = 2, OngletConnexion = 3, OngletDirect = 4, OngletVeilleurs = 5, OngletPlantages = 6, Maximum = 2000;

    private readonly DispatcherTimer _minuteur = new() { Interval = TimeSpan.FromSeconds(5) };
    private Preferences _preferences = Preferences.Lire();
    private DateTime? _vus;
    private DateTime? _aMarquer;
    private bool _affichee;
    private bool _charge;
    private bool _perime;
    private ListCollectionView _evenements = ParJour([]);
    private string _recherche = "";
    private string _rechercheVeilleurs = "";
    private string _resume = "";
    private string _etat = "";
    private ChoixVM _periode;
    private ChoixVM _gravite;
    private string _theme;
    private string? _dossierChoisi;

    public override string Titre => "Supervision";
    public override string Icone => "";
    public override IReadOnlyList<string> Onglets { get; } = ["Événements", "Semaine", "Mois", "Connexion", "En direct", "Veilleurs", "Plantages"];
    public override IEnumerable<(string, string, Action)> Contenu => Veilleurs.Select(v => (v.Nom, $"{v.Groupe} {v.Description}", new Action(() => AllerRegler(v.Veilleur))))
        .Prepend(("Pourquoi c'est lent, là ?", "rame ralenti lenteur bloque fige coupable processeur", () => Onglet = OngletDirect))
        .Prepend(("Rapport du mois", "bilan résumé mensuel changé place pannes sauvegardes chose à faire", () => Onglet = OngletMois));

    public EnDirectVM EnDirect { get; } = new();
    public SemaineVM Semaine { get; } = new();
    public MoisVM Mois { get; } = new();
    public ConnexionVM Connexion { get; } = new();
    public PlantagesVM Plantages { get; } = new();

    // --- Événements ---

    public ListCollectionView EvenementsParJour { get => _evenements; private set => Changer(ref _evenements, value); }
    public IReadOnlyList<ChoixVM> Periodes { get; } = [new("Aujourd'hui", 0), new("7 jours", 7), new("30 jours", 30), new("Tout", 3650)];
    public IReadOnlyList<ChoixVM> Gravites { get; } = [new("Tout", 0), new("À regarder", 1), new("Alertes", 2)];
    public IReadOnlyList<string> Themes { get; } = ["Tous les thèmes", .. CatalogueSupervision.Tous.Select(v => v.Groupe).Distinct()];

    public ChoixVM Periode { get => _periode; set { if (Changer(ref _periode, value)) Charger(); } }
    public ChoixVM GraviteMinimale { get => _gravite; set { if (Changer(ref _gravite, value)) Charger(); } }
    public string Theme { get => _theme; set { if (Changer(ref _theme, value)) Charger(); } }
    public string Recherche { get => _recherche; set { if (Changer(ref _recherche, value)) Charger(); } }

    public string Resume { get => _resume; private set => Changer(ref _resume, value); }
    public ICommand EffacerCommande { get; }
    public ICommand OuvrirDossierCommande { get; }

    // --- Veilleurs ---

    public IReadOnlyList<VeilleurVM> Veilleurs { get; }
    public IReadOnlyList<ThemeVM> VeilleursParTheme { get; }
    public ICommand OrigineCommande { get; }

    public string RechercheVeilleurs
    {
        get => _rechercheVeilleurs;
        set
        {
            if (Changer(ref _rechercheVeilleurs, value))
                foreach (var t in VeilleursParTheme)
                    t.Chercher(value.Trim());
        }
    }

    public IReadOnlyList<ChoixVM> Durees { get; } = [new("30 jours", 30), new("90 jours", 90), new("6 mois", 180), new("1 an", 365)];

    public ChoixVM Duree
    {
        get => Durees.FirstOrDefault(d => d.Valeur == _preferences.JoursSupervision) ?? Durees[1];
        set
        {
            if (value is not null && value.Valeur != _preferences.JoursSupervision)
                Regler(p => p.JoursSupervision = value.Valeur);
        }
    }

    public ObservableCollection<string> Dossiers { get; } = [];
    public string? DossierChoisi { get => _dossierChoisi; set => Changer(ref _dossierChoisi, value); }
    public ICommand AjouterDossierCommande { get; }
    public ICommand RetirerDossierCommande { get; }

    // --- Ensemble ---

    public bool Active
    {
        get => _preferences.SupervisionActive;
        set => Regler(p => p.SupervisionActive = value);
    }

    public bool Notifications
    {
        get => _preferences.NotificationsSupervision;
        set => Regler(p => p.NotificationsSupervision = value);
    }

    public string Etat { get => _etat; private set => Changer(ref _etat, value); }

    /// <summary>Elle ne voit que tant qu'elle tourne : vrai si fermer la fenêtre, ou redémarrer, l'arrête.</summary>
    public bool Intermittente => Active && !(_preferences is { IconeZone: true, CroixRange: true } && Installation.LanceAvecWindows());

    public ICommand EnFondCommande { get; }

    public override int Onglet
    {
        get => base.Onglet;
        set
        {
            if (value == base.Onglet)
                return;
            base.Onglet = value;
            if (_affichee)
                MontrerOnglet();
        }
    }

    public SupervisionVM()
    {
        _periode = Periodes[1];
        _gravite = Gravites[0];
        _theme = Themes[0];
        Veilleurs = CatalogueSupervision.Tous.Where(v => v.EstMontre(_preferences)).Select(v => new VeilleurVM(v, _preferences)).ToList();
        VeilleursParTheme = Veilleurs.GroupBy(v => v.Groupe).Select(g => new ThemeVM(g.Key, g.ToList(), BasculerGroupe)).ToList();

        EffacerCommande = new Commande(Effacer, () => EvenementsParJour.Count > 0);
        OuvrirDossierCommande = new Commande(() =>
        {
            Directory.CreateDirectory(Ronde.Journal.Dossier);
            Lancement.Ouvrir(Ronde.Journal.Dossier);
        });
        OrigineCommande = new Commande(RemettreOrigine, () => _preferences.Veilleurs.Count > 0);
        AjouterDossierCommande = new Commande(AjouterDossier);
        RetirerDossierCommande = new Commande(() =>
        {
            var dossier = DossierChoisi!;
            Regler(p => p.DossiersSurveilles.Remove(dossier));
        }, () => DossierChoisi is not null);
        EnFondCommande = new Commande(TournerEnFond);

        _minuteur.Tick += (_, _) => Battre();
        Ronde.Change += () =>
        {
            _perime = true;
            if (_affichee)
                Relire();
        };
    }

    public override void Activer()
    {
        _affichee = true;
        // Ce qui est arrivé depuis la dernière visite reste marqué pendant toute celle-ci.
        _vus = Preferences.Lire().EvenementsVus;
        _perime = true;
        Relire();
        _minuteur.Start();
        MontrerOnglet();
    }

    public override void Desactiver()
    {
        _affichee = false;
        _minuteur.Stop();
        EnDirect.Desactiver();
    }

    private void MontrerOnglet()
    {
        if (Onglet == OngletDirect)
            EnDirect.Activer();
        else
            EnDirect.Desactiver();
        if (Onglet == OngletSemaine)
            Semaine.Charger();
        else if (Onglet == OngletMois)
            Mois.Charger();
        else if (Onglet == OngletConnexion)
            Connexion.Charger();
        else if (Onglet == OngletPlantages)
            Plantages.ChargerSiPerime();
        Battre();
    }

    /// <summary>Les réglages ont pu changer ailleurs : menu de la zone, page Réglages.</summary>
    private void Relire()
    {
        _preferences = Preferences.Lire();
        Dossiers.Clear();
        foreach (var d in _preferences.DossiersSurveilles)
            Dossiers.Add(d);
        foreach (var v in Veilleurs)
            v.Relire(_preferences);
        Signaler("");
        Battre();
    }

    private void Battre()
    {
        if (Onglet == OngletEvenements && _perime)
            Charger();
        MarquerVus();
        foreach (var v in Veilleurs)
            v.Rafraichir();
        int actifs = Veilleurs.Count(v => v.Actif && v.Disponible), pannes = Veilleurs.Count(v => v.EnPanne);
        Etat = !Active ? "Supervision en pause : rien n'est regardé, rien n'est noté."
            : $"{Mots.Nombre(actifs, "veilleur")} sur {Veilleurs.Count}" + (pannes == 0 ? "." : $", dont {pannes} sans réponse sur ce PC.");
    }

    private static ListCollectionView ParJour(List<EvenementVM> evenements)
    {
        var vue = new ListCollectionView(evenements);
        vue.GroupDescriptions.Add(new PropertyGroupDescription(nameof(EvenementVM.Jour)));
        return vue;
    }

    // Sans tâche rendue : une erreur imprévue remonte à l'application au lieu de se perdre.
    private async void Charger()
    {
        if (_charge)
        {
            _perime = true;
            return;
        }
        _charge = true;
        try
        {
            do
            {
                _perime = false;
                var lecture = DateTime.Now;
                var depuis = DateTime.Today.AddDays(-Periode.Valeur);
                var lus = await Task.Run(() => Ronde.Journal.Lire(depuis));
                var noms = CatalogueSupervision.Tous.ToDictionary(v => v.Id);
                var retenus = lus.Select(e => new EvenementVM(e, noms.GetValueOrDefault(e.Veilleur), e.Date > (_vus ?? DateTime.MinValue), AllerRegler))
                    .Where(e => (int)e.Evenement.Gravite >= GraviteMinimale.Valeur && (Theme == Themes[0] || e.Groupe == Theme)
                        && RechercheTexte.ContientLu(Recherche, e.Titre, e.Detail, e.NomVeilleur)).ToList();
                EvenementsParJour = ParJour(retenus.Take(Maximum).ToList());
                Resume = Resumer(retenus, lus.Count);
                _aMarquer = lecture;
            }
            while (_perime);
            MarquerVus();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Resume = $"Journal illisible pour l'instant : {e.Message}";
        }
        finally { _charge = false; }
    }

    /// <summary>Vus seulement si la fenêtre est devant : une page laissée ouverte et réduite ne montre rien à personne.</summary>
    private void MarquerVus()
    {
        if (_aMarquer is not { } date || !_affichee || Onglet != OngletEvenements || Application.Current.MainWindow?.IsActive != true)
            return;
        _aMarquer = null;
        Ronde.MarquerVus(date);
    }

    private string Resumer(List<EvenementVM> retenus, int lus)
    {
        if (lus == 0)
            return Active ? "Rien sur cette période. Au premier lancement, chaque veilleur prend ses repères : il ne dira que ce qui change ensuite." : "Rien sur cette période.";
        if (retenus.Count == 0)
            return "Rien ne correspond à ce filtre.";
        int nouveaux = retenus.Count(e => e.EstNouveau);
        return $"{Mots.Nombre(retenus.Count, "événement")}" + (nouveaux == 0 || _vus is null ? "" : $", dont {nouveaux} depuis ta dernière visite")
            + (retenus.Count > Maximum ? $". Les {Maximum} plus récents sont affichés." : ".");
    }

    private void AllerRegler(Veilleur veilleur)
    {
        RechercheVeilleurs = veilleur.Nom;
        Onglet = OngletVeilleurs;
    }

    private void Effacer()
    {
        if (MessageBox.Show("Effacer tout le journal de supervision ? Il n'ira pas à la Corbeille. Les veilleurs gardent leurs repères et continuent.",
                Titre, MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        Ronde.Journal.Effacer();
        Charger();
    }

    private void RemettreOrigine()
    {
        if (MessageBox.Show("Remettre chaque veilleur à son réglage d'origine ? Tes dossiers surveillés restent.", Titre,
                MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
            Regler(p =>
            {
                foreach (var v in CatalogueSupervision.Tous)
                    v.Regler(p, v.DOrigine);
            });
    }

    private void BasculerGroupe(string groupe, bool actif) => Regler(p =>
    {
        foreach (var v in CatalogueSupervision.Tous.Where(v => v.Groupe == groupe && v.EstMontre(p)))
            v.Regler(p, v.Reglage(p) with { Actif = actif });
    });

    private void AjouterDossier()
    {
        var dialogue = new Microsoft.Win32.OpenFolderDialog { Title = Langue.T("Dossier dont tu veux voir tout ce qui bouge") };
        if (dialogue.ShowDialog() != true || _preferences.DossiersSurveilles.Any(d => Chemins.Egaux(d, dialogue.FolderName)))
            return;
        Regler(p => p.DossiersSurveilles.Add(dialogue.FolderName));
    }

    private void TournerEnFond()
    {
        Installation.LancerAvecWindows(true, Environment.ProcessPath!);
        Regler(p => (p.IconeZone, p.CroixRange) = (true, true));
        ((App)Application.Current).AppliquerZone();
    }

    private void Regler(Action<Preferences> changement)
    {
        Ronde.Regler(changement);
        Relire();
    }
}
