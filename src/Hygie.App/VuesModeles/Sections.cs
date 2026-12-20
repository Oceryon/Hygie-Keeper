using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

/// <summary>Une entrée du menu de gauche.</summary>
public abstract class Section : ObservableObject
{
    private int _onglet;
    private string _compte = "";

    public abstract string Titre { get; }
    public abstract string Icone { get; }

    /// <summary>Thème du menu, posé par la fenêtre ; vide pour les pages du haut.</summary>
    public string Groupe { get; init; } = "";

    /// <summary>Noms des onglets de la page, dans l'ordre ; vide si elle n'en a pas.</summary>
    public virtual IReadOnlyList<string> Onglets => [];

    /// <summary>Onglet ouvert, retenu quand on quitte la page.</summary>
    public virtual int Onglet
    {
        get => _onglet;
        set => Changer(ref _onglet, value);
    }

    /// <summary>Nombre montré à droite du titre dans le menu ; vide, rien n'attend.</summary>
    public string Compte
    {
        get => _compte;
        set => Changer(ref _compte, value);
    }

    /// <summary>La part de ce nombre qui revient à chaque onglet, dans leur ordre ; vide, rien n'y attend.</summary>
    public IReadOnlyList<string> Comptes { get; private set; } = [];

    /// <summary>Au survol du nombre : « Réseau : 1 ». Nul, pas de bulle.</summary>
    public string? DetailCompte { get; private set; }

    /// <summary>Le nombre du menu ne dit pas où regarder : les onglets le disent, et leur somme fait celui du menu.</summary>
    protected void Compter(params (string Onglet, int Nombre)[] parts)
    {
        var nombres = new int[Onglets.Count];
        foreach (var (onglet, nombre) in parts)
            nombres[Onglets.ToList().IndexOf(onglet)] += nombre;
        Comptes = nombres.Select(n => n == 0 ? "" : $"{n}").ToList();
        DetailCompte = string.Join(", ", Onglets.Zip(Comptes).Where(o => o.Second.Length > 0).Select(o => $"{o.First} : {o.Second}")) is { Length: > 0 } detail ? detail : null;
        Signaler(nameof(Comptes));
        Signaler(nameof(DetailCompte));
        Compte = nombres.Sum() is var total && total == 0 ? "" : $"{total}";
    }

    /// <summary>Ce que fait F5 sur cette page ; nul, rien.</summary>
    public virtual ICommand? Rafraichir => null;

    /// <summary>Ce que la recherche du menu trouve en plus de la page et de ses onglets : texte, mots voisins, geste qui y mène.</summary>
    public virtual IEnumerable<(string Texte, string Alentour, Action Montrer)> Contenu => [];

    /// <summary>Appelé quand la page s'affiche (rafraîchir, démarrer un minuteur).</summary>
    public virtual void Activer() { }

    /// <summary>Appelé quand on la quitte.</summary>
    public virtual void Desactiver() { }

    /// <summary>Nom lu par les lecteurs d'écran dans le menu.</summary>
    public override string ToString() => Titre;
}

/// <summary>Une réponse de la recherche du menu.</summary>
public sealed record Destination(string Texte, string Lieu, string Icone, string Alentour, Section Section, Action Montrer)
{
    public override string ToString() => Lieu.Length == 0 ? Texte : $"{Texte}, {Lieu}";
}

public sealed class FenetrePrincipaleVM : ObservableObject
{
    private const int ReponsesMontrees = 8, PagesRetenues = 30;

    private readonly List<Section> _visitees = [];
    private Section _sectionCourante;
    private IDisposable? _silence;
    private IReadOnlyList<Destination>? _destinations;
    private string _recherche = "";
    private Destination? _choisie;
    private bool _recule;

    public bool EstAdmin { get; } = Privileges.EstAdministrateur();

    public string Droits => EstAdmin ? "Administrateur" : "Droits ordinaires";

    public string DetailDroits => EstAdmin
        ? "Hygie est ouverte en administrateur : rien ne lui est interdit. Se change dans les Réglages."
        : "Certains nettoyages et réglages demandent l'administrateur. Les Réglages permettent de toujours ouvrir Hygie ainsi.";

    public string Version { get; } = $"Version {Produit.Version}";

    public ICommand VoirVersionCommande { get; }

    public IReadOnlyList<Section> Sections { get; }

    /// <summary>Les mêmes pages, réunies par thème.</summary>
    public System.Windows.Data.ListCollectionView Menu { get; }

    public Section SectionCourante
    {
        get => _sectionCourante;
        set
        {
            var ancienne = _sectionCourante;
            // Une liste qui se reconstruit peut annoncer « rien » : la page en cours reste.
            if (value is null || !Changer(ref _sectionCourante, value))
                return;
            long depart = System.Diagnostics.Stopwatch.GetTimestamp();
            SuiviFenetre.Action = value.Titre;
            if (!_recule)
            {
                _visitees.Add(ancienne);
                if (_visitees.Count > PagesRetenues)
                    _visitees.RemoveAt(0);
            }
            ancienne.Desactiver();
            ((AccueilVM)Sections[0]).NoterVisite(ancienne.Titre);
            _silence?.Dispose();
            // Ces deux pages manient des fichiers qu'on veut faire disparaître : leur nom n'entre pas dans le suivi.
            _silence = value is BroyeurVM or ProtectionVM ? Suivi.Taire() : null;
            value.Activer();
            Suivi.NoterDuree("page", value.Titre, depart, 0.5);
        }
    }

    /// <summary>
    /// Va à la page de ce titre, sur son premier onglet ou sur celui nommé après « › » ; ne fait rien si la page
    /// n'existe pas.
    /// </summary>
    public void Aller(string lieu)
    {
        var noms = lieu.Split(" › ");
        if (Sections.FirstOrDefault(s => s.Titre == noms[0]) is not { } section)
            return;
        section.Onglet = noms.Length < 2 ? 0 : Math.Max(0, section.Onglets.ToList().IndexOf(noms[1]));
        SectionCourante = section;
    }

    /// <summary>La page de ce type, sans y aller.</summary>
    public T Page<T>() where T : Section => Sections.OfType<T>().First();

    /// <summary>Va à la page de ce type et la rend, pour lui dire quoi montrer.</summary>
    public T Aller<T>() where T : Section
    {
        var section = Page<T>();
        SectionCourante = section;
        return section;
    }

    /// <summary>Revient à la page d'avant, comme dans un navigateur.</summary>
    public void Reculer()
    {
        if (_visitees.Count == 0)
            return;
        var avant = _visitees[^1];
        _visitees.RemoveAt(_visitees.Count - 1);
        _recule = true;
        try { SectionCourante = avant; }
        finally { _recule = false; }
    }

    // --- Recherche ---

    public ObservableCollection<Destination> Reponses { get; } = [];

    public string Recherche
    {
        get => _recherche;
        set
        {
            if (!Changer(ref _recherche, value))
                return;
            Reponses.Clear();
            if (value.Trim().Length > 0)
                foreach (var d in Destinations
                    .Select((d, i) => (Destination: d, Ordre: i, Rang: RechercheTexte.Rang(d.Texte, d.Alentour, value)))
                    .Where(x => x.Rang is not null).OrderBy(x => x.Rang).ThenBy(x => x.Ordre).Take(ReponsesMontrees))
                    Reponses.Add(d.Destination);
            Choisie = Reponses.FirstOrDefault();
            Signaler(nameof(RechercheOuverte));
            Signaler(nameof(SansReponse));
        }
    }

    public bool RechercheOuverte => _recherche.Trim().Length > 0;
    public bool SansReponse => RechercheOuverte && Reponses.Count == 0;

    public Destination? Choisie
    {
        get => _choisie;
        set => Changer(ref _choisie, value);
    }

    /// <summary>Flèches haut et bas dans le champ de recherche.</summary>
    public void Deplacer(int pas)
    {
        if (Reponses.Count == 0)
            return;
        int rang = _choisie is null ? 0 : Reponses.IndexOf(_choisie) + pas;
        Choisie = Reponses[(rang + Reponses.Count) % Reponses.Count];
    }

    public void Valider(Destination? destination)
    {
        if (destination is null)
            return;
        Recherche = "";
        SectionCourante = destination.Section;
        destination.Montrer();
    }

    /// <summary>Tout ce que la recherche peut trouver, lu à la première frappe seulement.</summary>
    internal IReadOnlyList<Destination> Destinations => _destinations ??= Sections.SelectMany(s =>
        s.Onglets.Select((o, i) => new Destination(o, s.Titre, s.Icone, s.Titre, s, () => s.Onglet = i))
            .Prepend(new Destination(s.Titre, s.Groupe, s.Icone, s.Groupe, s, () => { }))
            .Concat(s.Contenu.Select(c => new Destination(c.Texte, s.Titre, s.Icone, $"{s.Titre} {c.Alentour}", s, c.Montrer))))
        .OrderBy(d => d.Texte == d.Section.Titre ? 0 : 1).ToList();

    public static FenetrePrincipaleVM? Courante => System.Windows.Application.Current.MainWindow?.DataContext as FenetrePrincipaleVM;

    public FenetrePrincipaleVM()
    {
        // Icônes : glyphes de la police Segoe Fluent Icons, présente sur Windows 11.
        Sections =
        [
            new AccueilVM(),
            new SuggestionsVM(),
            new NettoyageVM { Groupe = "Ménage" },
            new RegistreVM { Groupe = "Ménage" },
            new EspaceVM { Groupe = "Ménage" },
            new DemarrageVM { Groupe = "Logiciels" },
            new ProgrammesVM { Groupe = "Logiciels" },
            new MisesAJourVM { Groupe = "Logiciels" },
            new OptimisationVM { Groupe = "Le PC" },
            new SecuriteVM { Groupe = "Le PC" },
            new SupervisionVM { Groupe = "Le PC" },
            new InternetVM { Groupe = "Le PC" },
            new SauvegardeFichiersVM { Groupe = "Le PC" },
            new NettoyageVM("Confidentialité", "\uEA18", "Confidentialité",
                "Traces d'utilisation de Windows et des navigateurs. Jamais les mots de passe ; cookies décochés (ils déconnectent des sites) ; navigateur fermé obligatoire pour ses bases.",
                Hygie.Coeur.Confidentialite.CatalogueConfidentialite.Toutes()) { Groupe = "Vie privée" },
            new BroyeurVM { Groupe = "Vie privée" },
            new ProtectionVM { Groupe = "Vie privée" },
            new HistoriqueVM { Groupe = "Hygie" },
            new ReglagesVM { Groupe = "Hygie" },
        ];
        VoirVersionCommande = new Commande(() => Aller(VeilleVersion.Page));
        Menu = new System.Windows.Data.ListCollectionView(Sections.ToList());
        Menu.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription(nameof(Section.Groupe)));
        _sectionCourante = Sections[0];
        ((AccueilVM)Sections[0]).SuggestionsComptees += n => Sections[1].Compte = n == 0 ? "" : $"{n}";
        _sectionCourante.Activer();
        Ronde.Change += CompterEvenements;
        Ronde.Vus += CompterEvenements;
        CompterEvenements();
    }

    private int _comptage;

    private async void CompterEvenements()
    {
        var supervision = Sections.OfType<SupervisionVM>().First();
        int rang = ++_comptage;
        try
        {
            int nouveaux = Preferences.Lire().SupervisionActive ? await Task.Run(() => Ronde.Nouveaux().Count) : 0;
            // Un comptage parti plus tard a pu répondre avant : il est plus juste.
            if (rang == _comptage)
                supervision.Compte = nouveaux == 0 ? "" : nouveaux > 99 ? "99+" : $"{nouveaux}";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { supervision.Compte = ""; }
    }
}
