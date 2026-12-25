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
    public string? DetailCompte { get; protected set; }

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

/// <summary>Une page épinglée en haut du menu.</summary>
public sealed class EpingleVM(string lieu, string titre, string icone, FenetrePrincipaleVM fenetre)
{
    public string Lieu => lieu;
    public string Titre => titre;
    public string Icone => icone;
    public ICommand AllerCommande { get; } = new Commande(() => fenetre.Aller(lieu));
    public ICommand RetirerCommande { get; } = new Commande(() => fenetre.Epingler(lieu));
    public override string ToString() => titre;
}

public sealed class FenetrePrincipaleVM : ObservableObject
{
    private const int ReponsesMontrees = 8, PagesRetenues = 30;

    private readonly List<(Section Page, int Onglet)> _visitees = [];
    private Section _sectionCourante, _partie;
    private (Section Page, int Onglet) _lieu;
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

    // --- Affichage simple ---

    private bool _estSimple, _chezSoi;

    /// <summary>Quatre gros boutons à la place du menu.</summary>
    public bool EstSimple { get => _estSimple; private set => Changer(ref _estSimple, value); }

    /// <summary>En affichage simple, une page est ouverte : il faut de quoi en revenir.</summary>
    public bool PeutRevenir => _estSimple && !_chezSoi;

    public SimpleVM Simple { get; }

    /// <summary>Ce que montre la fenêtre : les gros boutons, ou la page ouverte.</summary>
    public object ContenuCourant => _chezSoi ? Simple : _sectionCourante;

    public ICommand RevenirCommande { get; }

    /// <param name="simple">Appliqué tout de suite, et retenu.</param>
    public void ChoisirSimple(bool simple)
    {
        if (!Demonstration.Active)
            Preferences.Modifier(p => p.AffichageSimple = simple);
        Simplifier(simple);
    }

    internal void Simplifier(bool simple)
    {
        EstSimple = simple;
        Simple.Vider();
        if (simple)
            Rentrer();
        else
            ChezSoi(false);
    }

    /// <summary>Passe par l'Accueil, caché derrière les gros boutons : c'est lui qui relit ce que la page quittée a pu changer.</summary>
    private void Rentrer()
    {
        Sections[0].Onglet = 0;
        SectionCourante = Sections[0];
        ChezSoi(true);
    }

    private void ChezSoi(bool chezSoi)
    {
        _chezSoi = chezSoi;
        Signaler(nameof(ContenuCourant));
        Signaler(nameof(PeutRevenir));
    }

    public Section SectionCourante
    {
        get => _sectionCourante;
        set
        {
            // Choisir une page, même celle d'avant, quitte les gros boutons.
            if (value is not null && _chezSoi)
                ChezSoi(false);
            // Une liste qui se reconstruit peut annoncer « rien » : la page en cours reste.
            if (value is null || !Changer(ref _sectionCourante, value))
                return;
            Entrer();
            Signaler(nameof(ContenuCourant));
        }
    }

    /// <summary>La partie d'Hygie à l'écran : la page, ou ce que montre l'onglet ouvert d'une page réunie.</summary>
    public Section PartieCourante => PartieDe(_sectionCourante);

    private static Section PartieDe(Section page) => page is PageReunie reunie ? reunie.Volet.Partie : page;

    /// <summary>Quitte la partie d'avant et ouvre celle d'à présent ; rien à faire si c'est la même.</summary>
    private void Entrer()
    {
        var avant = _lieu;
        _lieu = (_sectionCourante, _sectionCourante.Onglet);
        NoterOnglet();
        if (PartieCourante == _partie)
            return;
        long depart = System.Diagnostics.Stopwatch.GetTimestamp();
        var ancienne = _partie;
        _partie = PartieCourante;
        SuiviFenetre.Action = _partie.Titre;
        if (!_recule)
        {
            _visitees.Add(avant);
            if (_visitees.Count > PagesRetenues)
                _visitees.RemoveAt(0);
        }
        ancienne.Desactiver();
        Partie<AccueilVM>().NoterVisite(ancienne.Titre);
        _silence?.Dispose();
        // Ces pages manient des fichiers qu'on veut faire disparaître, ou rendre discrets : leur nom n'entre pas dans le suivi.
        _silence = _partie is BroyeurVM or ProtectionVM or AvantDEnvoyerVM or PreparerVM ? Suivi.Taire() : null;
        _partie.Activer();
        Suivi.NoterDuree("page", _partie.Titre, depart, 0.5);
    }

    /// <summary>Toutes les parties d'Hygie, réunies ou non dans une page.</summary>
    internal IEnumerable<Section> Parties => Sections.SelectMany(s => s is PageReunie r ? r.Parties : [s]);

    /// <summary>
    /// Va à la page de ce titre, sur son premier onglet ou sur celui nommé après « › ». Une partie se trouve aussi par
    /// son propre nom, où qu'elle soit rangée. Ne fait rien si ce nom ne désigne rien.
    /// </summary>
    public void Aller(string lieu)
    {
        var noms = lieu.Split(" › ");
        if (Sections.FirstOrDefault(s => s.Titre == noms[0]) is { } section)
        {
            section.Onglet = noms.Length < 2 ? 0 : Math.Max(0, section.Onglets.ToList().IndexOf(noms[1]));
            SectionCourante = section;
        }
        else if (Reunie(noms[0]) is var (page, partie))
        {
            page.Montrer(partie, noms.Length < 2 ? null : noms[1]);
            SectionCourante = page;
        }
    }

    private (PageReunie Page, Section Partie)? Reunie(string titre) => Sections.OfType<PageReunie>()
        .SelectMany(p => p.Parties.Where(x => x.Titre == titre).Select(x => ((PageReunie, Section)?)(p, x))).FirstOrDefault();

    /// <summary>Ce lien mène-t-il quelque part, onglet compris ?</summary>
    internal bool Existe(string lieu)
    {
        var noms = lieu.Split(" › ");
        var section = Sections.FirstOrDefault(s => s.Titre == noms[0]) ?? Reunie(noms[0])?.Partie;
        return section is not null && (noms.Length == 1 || section.Onglets.Contains(noms[1]));
    }

    /// <summary>Un lieu tel que le menu le montre : « Démarrage » se lit « Programmes › Démarrage ».</summary>
    public string Nommer(string lieu)
    {
        var noms = lieu.Split(" › ");
        return Sections.Any(s => s.Titre == noms[0]) || Reunie(noms[0]) is not var (page, partie) ? lieu
            : $"{page.Titre} › {(noms.Length > 1 ? noms[1] : page.Volets.First(v => v.Partie == partie).Titre)}";
    }

    /// <summary>La partie de ce type, sans y aller.</summary>
    public T Partie<T>() where T : Section => Parties.OfType<T>().First();

    /// <summary>Va à la page de ce type et la rend, pour lui dire quoi montrer.</summary>
    public T Aller<T>() where T : Section
    {
        var partie = Partie<T>();
        var page = Sections.First(s => s == partie || s is PageReunie r && r.Parties.Contains(partie));
        (page as PageReunie)?.Montrer(partie);
        SectionCourante = page;
        return partie;
    }

    /// <summary>Revient à la page d'avant, comme dans un navigateur.</summary>
    public void Reculer()
    {
        if (PeutRevenir)
        {
            Rentrer();
            return;
        }
        if (_visitees.Count == 0 || _chezSoi)
            return;
        var (page, onglet) = _visitees[^1];
        _visitees.RemoveAt(_visitees.Count - 1);
        _recule = true;
        try
        {
            page.Onglet = onglet;
            SectionCourante = page;
        }
        finally { _recule = false; }
    }

    // --- Épingles et onglets rangés ---

    /// <summary>Au-delà, le menu d'en dessous ne tiendrait plus.</summary>
    private const int EpinglesMaximales = 8;

    private IReadOnlyList<EpingleVM> _epingles = [];

    public IReadOnlyList<EpingleVM> Epingles { get => _epingles; private set => Changer(ref _epingles, value); }
    public bool ADesEpingles => Epingles.Count > 0;
    public ICommand EpinglerCommande { get; }

    /// <summary>L'endroit ouvert, tel que les liens le nomment.</summary>
    internal string Lieu => _sectionCourante.Onglets.Count == 0 || _sectionCourante.Onglet == 0 ? _sectionCourante.Titre : OngletsReplies.Cle(_sectionCourante.Titre, _sectionCourante.Onglets[_sectionCourante.Onglet]);
    public bool LieuEpingle => EstEpingle(Lieu);
    public string InviteEpingle => LieuEpingle ? "Ne plus épingler cette page" : "Épingler cette page en haut du menu";

    /// <summary>« Sauvegarde › Copier » et « Sauvegarde » sont le même endroit : le premier onglet de la page.</summary>
    private string Court(string lieu) => lieu.Split(" › ") is [var page, var onglet] && Sections.FirstOrDefault(s => s.Titre == page)?.Onglets is [var premier, ..] && premier == onglet ? page : lieu;

    internal bool EstEpingle(string lieu) => Epingles.Any(e => e.Lieu == Court(lieu));

    internal void Epingler(string lieu)
    {
        lieu = Court(lieu);
        var garde = Epingles.Select(e => e.Lieu).ToList();
        if (!garde.Remove(lieu))
            garde = [.. garde, lieu];
        // La plus ancienne cède la place.
        garde = garde.TakeLast(EpinglesMaximales).ToList();
        if (!Demonstration.Active)
            Plus.Regler(p => p.Epinglees = garde);
        MontrerEpingles(garde);
    }

    private void RelireEpingles() => MontrerEpingles(Demonstration.Active ? [] : Preferences.Lire().Epinglees);

    /// <summary>Une page renommée ou retirée par une nouvelle version s'en va d'elle-même.</summary>
    private void MontrerEpingles(IReadOnlyList<string> lieux)
    {
        Epingles = lieux.Where(Existe).Distinct().Take(EpinglesMaximales).Select(l => new EpingleVM(l, l.Split(" › ")[^1], Sections.FirstOrDefault(s => s.Titre == l.Split(" › ")[0]) is { } s ? IconeDe(s, l) : "", this)).ToList();
        Signaler(nameof(ADesEpingles));
        SignalerLieu();
    }

    private static string IconeDe(Section page, string lieu) => page is PageReunie r && r.Volets.FirstOrDefault(v => lieu.EndsWith($" › {v.Titre}", StringComparison.Ordinal)) is { } volet ? volet.Partie.Icone : page.Icone;

    private void SignalerLieu()
    {
        Signaler(nameof(LieuEpingle));
        Signaler(nameof(InviteEpingle));
    }

    /// <summary>Un onglet ouvert une fois ne se rangera plus de lui-même.</summary>
    private void NoterOnglet()
    {
        SignalerLieu();
        if (Demonstration.Active || _sectionCourante.Onglets.Count == 0)
            return;
        var (page, onglet) = (_sectionCourante.Titre, _sectionCourante.Onglets[Math.Clamp(_sectionCourante.Onglet, 0, _sectionCourante.Onglets.Count - 1)]);
        if (OngletsReplies.Ouvrir(Preferences.Lire(), page, onglet))
            Plus.Regler(p => OngletsReplies.Ouvrir(p, page, onglet));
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
                    .Select((d, i) => (Destination: d, Ordre: i, Rang: RechercheTexte.Rang(Langue.T(d.Texte), Langue.Active ? $"{d.Texte} {Langue.T(d.Alentour)}" : d.Alentour, value)))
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
        // Une page réunie s'ouvre d'emblée au bon endroit : celle d'avant n'est pas relue pour rien.
        if (destination.Section is PageReunie)
            destination.Montrer();
        SectionCourante = destination.Section;
        if (destination.Section is not PageReunie)
            destination.Montrer();
    }

    /// <summary>Tout ce que la recherche peut trouver, lu à la première frappe seulement.</summary>
    internal IReadOnlyList<Destination> Destinations => _destinations ??= Sections.SelectMany(s =>
        OngletsDe(s).Prepend(new Destination(s.Titre, s.Groupe, s.Icone, s.Groupe, s, () => { })).Concat(ContenuDe(s)))
        .OrderBy(d => d.Texte == d.Section.Titre ? 0 : 1).ToList();

    private static IEnumerable<Destination> OngletsDe(Section s) => s is PageReunie r
        ? r.Volets.Select((v, i) => new Destination(v.Titre, s.Titre, v.Partie.Icone, $"{s.Titre} {v.Partie.Titre} {v.Voisins}", s, () => s.Onglet = i)).Where(d => d.Texte != s.Titre)
        : s.Onglets.Select((o, i) => new Destination(o, s.Titre, s.Icone, s.Titre, s, () => s.Onglet = i));

    private static IEnumerable<Destination> ContenuDe(Section s) => s is PageReunie r
        ? r.Parties.SelectMany(p => p.Contenu.Select(c => new Destination(c.Texte, r.Volets.First(v => v.Partie == p).Titre is var volet && volet != s.Titre ? $"{s.Titre} › {volet}" : s.Titre,
            p.Icone, $"{s.Titre} {p.Titre} {c.Alentour}", s, () => { r.Montrer(p); c.Montrer(); })))
        : s.Contenu.Select(c => new Destination(c.Texte, s.Titre, s.Icone, $"{s.Titre} {c.Alentour}", s, c.Montrer));

    public static FenetrePrincipaleVM? Courante => System.Windows.Application.Current.MainWindow?.DataContext as FenetrePrincipaleVM;

    public FenetrePrincipaleVM()
    {
        // Une partie peut offrir plusieurs onglets à sa page, ou un seul. Icônes : glyphes de la police Segoe Fluent
        // Icons, présente sur Windows 11.
        var accueil = new AccueilVM();
        var suggestions = new SuggestionsVM();
        var depannage = new DepannageVM();
        var nettoyage = new NettoyageVM();
        var programmes = new ProgrammesVM();
        var supervision = new SupervisionVM();
        var traces = new NettoyageVM("Confidentialité", "\uEA18", "Confidentialité",
            "Traces d'utilisation de Windows et des navigateurs. Jamais les mots de passe ; cookies décochés (ils déconnectent des sites) ; navigateur fermé obligatoire pour ses bases.",
            Hygie.Coeur.Confidentialite.CatalogueConfidentialite.Toutes());
        Sections =
        [
            new PageReunie(accueil.Titre, accueil.Icone, new Volet("Vue d'ensemble", accueil), new Volet("Suggestions", suggestions, 0, "conseils place gagner")),
            new PageReunie(depannage.Titre, depannage.Icone, new Volet("Un problème", depannage, 0, "panne dépannage"), new Volet("Depuis quand ?", new DepuisQuandVM(), 0, "hier avant changement mise à jour pilote date"), new Volet("Un fichier perdu", new FichierPerduVM(), 0, "effacé supprimé récupérer disparu corbeille"), new Volet("Fichiers abîmés", new FichiersAbimesVM(), 0, "corrompu illisible photo document ouvrir vérifier"),
                new Volet("Un fichier qui résiste", new FichierQuiResisteVM(), 0, "supprimer renommer ouvrir bloqué utilisé verrouillé extension"),
                new Volet("Une arnaque", new ArnaqueVM(), 0, "piraté escroquerie virus faux technicien avoir hameçonnage"),
                new Volet("Essayer le matériel", new ExamenVM(), 0, "occasion acheter pixels clavier haut-parleurs"), new Volet("Demander de l'aide", new AideVM(), 0, "forum dépanneur résumé")) { Entete = depannage.Titre },
            Reunir(nettoyage, "Ménage", new Volet("Fichiers", nettoyage, 0, "temporaires cache"), new Volet("Registre", new RegistreVM()),
                new Volet("Développement", new DeveloppementVM(), 0, "programmation projets code node_modules git docker linux wsl")),
            new EspaceVM { Groupe = "Ménage" },
            new PreparerVM { Groupe = "Ménage" },
            Reunir(programmes, "Logiciels", DeSoi(programmes, "Programmes"), DeSoi(programmes, "Avant / après"), new Volet("Démarrage", new DemarrageVM(), 0, "lancement ouverture services"),
                DeSoi(programmes, "Microsoft Store"), DeSoi(programmes, "Extensions"), new Volet("Notifications", programmes, programmes.Onglets.ToList().IndexOf("Notifications"), "sites alertes navigateur fausses pub autoriser"), DeSoi(programmes, "Clic droit")),
            new MisesAJourVM { Groupe = "Logiciels" },
            new OptimisationVM { Groupe = "Le PC" },
            Reunir(supervision, "Le PC", DeSoi(supervision, "Événements"), DeSoi(supervision, "Semaine"), DeSoi(supervision, "Mois"), DeSoi(supervision, "En direct"), DeSoi(supervision, "Connexion"),
                new Volet("Internet", new InternetVM(), 0, "débit test vitesse consommation données"), new Volet("Appareils", new AppareilsVM(), 0, "réseau maison wifi box connecté inconnu voisin"),
                new Volet("Wi-Fi", new PiecesWiFiVM(), 0, "signal faible chambre box relais répéteur canal portée lent"), DeSoi(supervision, "Veilleurs"), DeSoi(supervision, "Plantages")),
            new SauvegardeFichiersVM { Groupe = "Le PC" },
            new SecuriteVM { Groupe = "Protection" },
            new PageReunie("Vie privée", "\uE72E", new Volet("Qui regarde, qui écoute", new QuiRegardeVM(), 0, "caméra micro position"), new Volet("Traces", traces, 0, "historique cookies navigateur"),
                new Volet("Avant d'envoyer", new AvantDEnvoyerVM(), 0, "photo lieu gps métadonnées auteur envoyer"), new Volet("Broyeur", new BroyeurVM(), 0, "détruire effacer définitivement"), new Volet("Dossiers protégés", new ProtectionVM(), 0, "mot de passe cacher"),
                new Volet("Céder ce PC", new CessionVM(), 0, "donner vendre jeter effacer réinitialiser")) { Groupe = "Protection", Entete = "Vie privée" },
            new HistoriqueVM { Groupe = "Hygie" },
            new ReglagesVM { Groupe = "Hygie" },
        ];
        VoirVersionCommande = new Commande(() => Aller(VeilleVersion.Page));
        Menu = new System.Windows.Data.ListCollectionView(Sections.ToList());
        Menu.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription(nameof(Section.Groupe)));
        _sectionCourante = Sections[0];
        (_partie, _lieu) = (PartieCourante, (_sectionCourante, 0));
        foreach (var page in Sections)
            page.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(Section.Onglet) || page != _sectionCourante)
                    return;
                if (page is PageReunie)
                    Entrer();
                else
                    NoterOnglet();
            };
        if (!Demonstration.Active && OngletsReplies.Decouvrir(Preferences.Lire(), Sections.Select(s => (s.Titre, s.Onglets)), DateTime.Now))
            Plus.Regler(p => OngletsReplies.Decouvrir(p, Sections.Select(s => (s.Titre, s.Onglets)), DateTime.Now));
        EpinglerCommande = new Commande(() => Epingler(Lieu));
        RelireEpingles();
        accueil.SuggestionsComptees += n => suggestions.Compte = n == 0 ? "" : $"{n}";
        Simple = new(this, accueil);
        RevenirCommande = new Commande(Rentrer);
        (_estSimple, _chezSoi) = Preferences.Lire().AffichageSimple ? (true, true) : (false, false);
        _sectionCourante.Activer();
        Ronde.Change += CompterEvenements;
        Ronde.Vus += CompterEvenements;
        CompterEvenements();
    }

    private static PageReunie Reunir(Section tete, string groupe, params Volet[] volets) => new(tete.Titre, tete.Icone, volets) { Groupe = groupe, Entete = tete.Titre };

    private static Volet DeSoi(Section partie, string onglet) => new(onglet, partie, partie.Onglets.ToList().IndexOf(onglet));

    private int _comptage;

    private async void CompterEvenements()
    {
        var supervision = Partie<SupervisionVM>();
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
