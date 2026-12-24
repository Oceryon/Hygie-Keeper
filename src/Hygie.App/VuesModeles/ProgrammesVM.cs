using System.Collections.ObjectModel;
using System.IO;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Suggestions;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

/// <param name="avant">La même ligne avant « Actualiser » : ce qu'on savait reste affiché le temps de le relire.</param>
public sealed class ProgrammeVM(ProgrammeInstalle programme, ProgrammeVM? avant = null) : ObservableObject
{
    private long? _taille = programme.Taille ?? avant?._taille;
    private DateTime? _ouverture = avant?._ouverture;
    private Avis _avis = avant?._avis ?? Avis.Aucun;
    private ImageSource? _image = avant?._image;
    private bool _estCoche = avant?._estCoche ?? false;

    public bool EstCoche
    {
        get => _estCoche;
        set => Cocher(ref _estCoche, value);
    }

    /// <summary>Nulle tant qu'elle n'est pas lue, ou si le programme n'en a pas : la vue montre alors un dessin neutre.</summary>
    public ImageSource? Image
    {
        get => _image;
        internal set => Changer(ref _image, value);
    }

    public DateTime? Ouverture
    {
        get => _ouverture;
        private set => Changer(ref _ouverture, value);
    }

    public Avis Avis
    {
        get => _avis;
        set
        {
            Changer(ref _avis, value);
            Signaler(nameof(RangAvis));
        }
    }

    /// <summary>Un premier clic sur la colonne met en haut ce qui mérite un regard.</summary>
    public string RangAvis => $"{(int)_avis.Niveau} {_avis.Titre}";

    public void Completer(UsageProgramme usage, Avis avis)
    {
        Ouverture = usage.Ouverture;
        Avis = avis;
        _taille = usage.Taille;
        Signaler(nameof(Taille));
        Signaler(nameof(TailleOctets));
    }

    public ProgrammeInstalle Programme => programme;
    public string Nom => programme.Nom;

    /// <summary>Ce que lit un lecteur d'écran en arrivant sur la ligne.</summary>
    public override string ToString() => Nom;

    public string Editeur => programme.Editeur ?? "";
    public string Version => programme.Version ?? "";
    public DateTime? Date => programme.DateInstallation;
    public long TailleOctets => _taille ?? 0;
    public string Taille => _taille is { } t ? FormatTaille.Texte(t) : "";
    public string Portee => programme.Portee == PorteeInstallation.Utilisateur ? "Toi" : "Tous";
}

/// <param name="programme">À dire quand la liste réunit les restes de plusieurs.</param>
public sealed class ResteVM(Reste reste, string? programme = null) : ObservableObject
{
    private bool _estCoche = true;
    public Reste Reste => reste;
    public string Chemin => reste.Chemin;
    public string Description => (programme is null ? "" : $"{programme} · ") + reste.Type switch
    {
        TypeReste.Dossier => $"{reste.Raison} · {FormatTaille.Texte(reste.Taille)} · vers la Corbeille",
        TypeReste.Raccourci => $"{reste.Raison} · vers la Corbeille",
        TypeReste.Lanceur => $"{reste.Raison} · sauvegardé avant suppression",
        _ => $"{reste.Raison} · clé de registre, sauvegardée en .reg avant suppression",
    };

    public bool EstCoche
    {
        get => _estCoche;
        set => Cocher(ref _estCoche, value);
    }
}

/// <summary>Un des endroits où un programme range ses fichiers.</summary>
public sealed class LieuOccupeVM(LieuOccupe lieu)
{
    public string Quoi => lieu.Quoi;
    public string Chemin => lieu.Chemin;
    public string Detail => lieu.Detail;
    public string Taille => FormatTaille.Texte(lieu.Taille);
    public ICommand OuvrirCommande { get; } = new Commande(() =>
    {
        var dossier = Directory.Exists(lieu.Chemin) ? lieu.Chemin : Path.GetDirectoryName(lieu.Chemin)!;
        if (Directory.Exists(dossier))
            Lancement.Ouvrir(dossier);
    });

    public override string ToString() => $"{Quoi}, {Taille}";
}

public sealed class ProgrammesVM : Section
{
    private readonly InventaireProgrammes _inventaire = new(SourcesProgrammes.Systeme());
    private ProgrammeVM? _selection;
    private string _filtre = "";
    private bool _seulementSuggeres;
    private string _resume = "";
    private string _messageRestes = "";
    private bool _occupe;
    private string _nomRestes = "";
    private bool _enSerie;
    private CancellationTokenSource? _arret;
    private string _messageOccupation = "";
    private CancellationTokenSource? _pesee;

    public override string Titre => "Programmes";
    public override string Icone => "";
    public override ICommand Rafraichir => Onglet switch { 0 => ActualiserCommande, 1 => AvantApres.ComparerCommande, 2 => Store.ActualiserCommande, 3 => Extensions.ActualiserCommande, 4 => Notifications.ActualiserCommande, _ => ClicDroit.ActualiserCommande };
    public override IReadOnlyList<string> Onglets { get; } = ["Programmes", "Avant / après", "Microsoft Store", "Extensions", "Notifications", "Clic droit"];
    public override IEnumerable<(string, string, Action)> Contenu =>
        [("Noter l'état du PC avant une installation", "avant après comparer ajouté installateur défaire indésirable instantané", () => Onglet = 1)];

    public ClicDroitVM ClicDroit { get; } = new();
    public AvantApresVM AvantApres { get; } = new();

    public ObservableCollection<ProgrammeVM> Programmes { get; } = [];
    public ICollectionView VueProgrammes { get; }
    public ObservableCollection<ResteVM> Restes { get; } = [];
    public ObservableCollection<LieuOccupeVM> Lieux { get; } = [];

    /// <summary>Onglet des applications du Microsoft Store, chargé à la première visite de la page.</summary>
    public StoreVM Store { get; } = new();

    /// <summary>Onglet des extensions de navigateur, chargé de même.</summary>
    public ExtensionsVM Extensions { get; } = new();

    /// <summary>Onglet des sites autorisés à envoyer des notifications.</summary>
    public NotificationsVM Notifications { get; } = new();

    public ICommand ActualiserCommande { get; }
    public ICommand DesinstallerCommande { get; }
    public ICommand ChercherRestesCommande { get; }
    public ICommand SupprimerRestesCommande { get; }
    public ICommand GarderCommande { get; }
    public ICommand RetirerDossierCommande { get; }
    public ICommand ArreterCommande { get; }
    public ICommand DecocherCommande { get; }
    public ICommand OuvrirDossierCommande { get; }
    public ICommand CopierNomCommande { get; }
    public ICommand ExporterCommande { get; }

    public ProgrammeVM? Selection
    {
        get => _selection;
        set => Changer(ref _selection, value);
    }

    public string Filtre
    {
        get => _filtre;
        set
        {
            if (!Changer(ref _filtre, value))
                return;
            VueProgrammes.Refresh();
            Signaler(nameof(DansLeStore));
        }
    }

    /// <summary>Ce qu'on cherche ici est parfois une application du Store, rangée dans l'onglet d'à côté.</summary>
    public string DansLeStore => _filtre.Trim().Length < 2 || TrouvesDansLeStore().Take(4).Select(a => a.Nom).ToList() is not { Count: > 0 } noms ? ""
        : $"Dans Microsoft Store : {string.Join(", ", noms.Take(3))}{(noms.Count > 3 ? "…" : "")}";

    private IEnumerable<ApplicationStoreVM> TrouvesDansLeStore() => Store.Applications.Where(a => RechercheTexte.Contient($"{a.Nom} {a.Editeur}", _filtre));

    public ICommand VoirDansLeStoreCommande => new Commande(() =>
    {
        Store.Selection = TrouvesDansLeStore().FirstOrDefault();
        Onglet = Onglets.ToList().IndexOf("Microsoft Store");
    });

    /// <summary>Le détail de la place prise par la ligne choisie ; vide, il n'est pas montré.</summary>
    public string MessageOccupation
    {
        get => _messageOccupation;
        private set => Changer(ref _messageOccupation, value);
    }

    public ICommand OccupationCommande { get; }

    public ICommand FermerOccupationCommande => new Commande(() =>
    {
        _pesee?.Cancel();
        Lieux.Clear();
        MessageOccupation = "";
    });

    private async Task PeserAsync()
    {
        var p = Selection!.Programme;
        _pesee?.Cancel();
        using var pesee = new CancellationTokenSource();
        _pesee = pesee;
        FermerRestesCommande.Execute(null);
        Lieux.Clear();
        MessageOccupation = $"Pesée de « {p.Nom} »…";
        try
        {
            var lieux = await Task.Run(() => Occupation.Peser(p, pesee.Token), pesee.Token);
            if (!pesee.IsCancellationRequested)
                Montrer(p, lieux);
        }
        // Panneau fermé, ou autre programme demandé entre-temps.
        catch (OperationCanceledException) { }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            Suivi.NoterErreur("occupation", e);
            MessageOccupation = $"Windows n'a pas laissé peser « {p.Nom} » : {e.Message.Trim()}";
        }
        finally
        {
            if (ReferenceEquals(_pesee, pesee))
                _pesee = null;
        }
    }

    internal void Montrer(ProgrammeInstalle p, IReadOnlyList<LieuOccupe> lieux)
    {
        Lieux.Clear();
        foreach (var l in lieux)
            Lieux.Add(new(l));
        MessageOccupation = lieux.Count == 0 ? $"« {p.Nom} » : Hygie n'a trouvé aucun de ses dossiers."
            : $"« {p.Nom} » occupe {FormatTaille.Texte(lieux.Sum(l => l.Taille))}."
                + (Occupation.EstClaude(p) ? " Pour faire de la place, passe par Claude lui-même, en tapant « /storage » dans une conversation : ses dossiers effacés à la main emporteraient des sessions et ta connexion." : "");
    }

    /// <summary>Ne montre que les programmes à revoir.</summary>
    public bool SeulementSuggeres
    {
        get => _seulementSuggeres;
        set
        {
            if (Changer(ref _seulementSuggeres, value))
                VueProgrammes.Refresh();
        }
    }

    public string Resume
    {
        get => _resume;
        internal set => Changer(ref _resume, value);
    }

    public ICommand FermerRestesCommande => new Commande(() =>
    {
        Restes.Clear();
        MessageRestes = "";
    });

    public string MessageRestes
    {
        get => _messageRestes;
        private set => Changer(ref _messageRestes, value);
    }

    /// <summary>Un désinstallateur est ouvert : on peut cesser de l'attendre, sans le tuer.</summary>
    public bool EnSerie
    {
        get => _enSerie;
        private set => Changer(ref _enSerie, value);
    }

    public int Coches => Programmes.Count(p => p.EstCoche);
    public bool DesCoches => Coches > 0;
    /// <summary>Le nombre annoncé est celui de la question qui suit : un désinstallateur disparu ne se lance pas.</summary>
    public string TexteDesinstaller => DesCoches && Cibles().Count is > 1 and var n ? $"Désinstaller les {n}" : "Désinstaller";

    public bool Occupe
    {
        get => _occupe;
        private set => Changer(ref _occupe, value);
    }

    public ProgrammesVM()
    {
        VueProgrammes = CollectionViewSource.GetDefaultView(Programmes);
        VueProgrammes.Filter = o => o is ProgrammeVM p && (!_seulementSuggeres || EstSuggere(p)) && RechercheTexte.Contient($"{p.Nom} {p.Editeur}", _filtre);
        ActualiserCommande = new CommandeAsynchrone(ChargerAsync, () => !Occupe);
        DesinstallerCommande = new CommandeAsynchrone(DesinstallerAsync, () => !Occupe && Cibles().Count > 0);
        ChercherRestesCommande = new CommandeAsynchrone(() => ChercherRestesAsync([Selection!.Programme]),
            () => !Occupe && Selection is { Programme: { DesinstallateurPresent: false, NonInscrit: false } });
        OccupationCommande = new CommandeAsynchrone(PeserAsync, () => Selection is not null);
        Store.Applications.CollectionChanged += (_, _) => Signaler(nameof(DansLeStore));
        SupprimerRestesCommande = new CommandeAsynchrone(SupprimerRestesAsync, () => !Occupe && Restes.Any(r => r.EstCoche));
        RetirerDossierCommande = new CommandeAsynchrone(RetirerDossierAsync, () => !Occupe);
        ArreterCommande = new Commande(() => _arret?.Cancel(), () => EnSerie);
        DecocherCommande = new Commande(() => { foreach (var p in Programmes) p.EstCoche = false; });
        GarderCommande = new Commande(Garder, () => Selection is { } p && EstSuggere(p));
        OuvrirDossierCommande = new Commande(() => Lancement.Ouvrir(Dossier(Selection)!), () => Dossier(Selection) is not null);
        CopierNomCommande = new Commande(() => PressePapiers.Copier($"{Selection!.Nom} {Selection.Version}".Trim()), () => Selection is not null);
        ExporterCommande = new Commande(Exporter, () => Programmes.Count > 0);
    }

    private static string? Dossier(ProgrammeVM? p) => p?.Programme.DossierInstallation is { Length: > 0 } d && Directory.Exists(d) ? d : null;

    /// <summary>Demandé d'une autre page pendant que la liste se lit : choisi dès qu'elle arrive.</summary>
    private bool _aMontrer;

    /// <summary>Montre ce programme, quel que soit le filtre ou l'onglet laissé en place.</summary>
    public void Montrer(string nom)
    {
        Onglet = 0;
        SeulementSuggeres = false;
        Filtre = nom;
        Selection = VueProgrammes.Cast<ProgrammeVM>().FirstOrDefault();
        _aMontrer = Selection is null && Occupe;
    }

    /// <summary>Ouvre l'onglet des extensions sur celle-ci.</summary>
    public void MontrerExtension(string id)
    {
        Onglet = Onglets.ToList().IndexOf("Extensions");
        Extensions.Choisir(id);
    }

    /// <summary>La liste telle qu'elle est affichée, filtre et tri compris, dans un fichier pour tableur.</summary>
    private void Exporter()
    {
        var dialogue = new Microsoft.Win32.SaveFileDialog
        {
            Title = Langue.T("Enregistrer la liste des programmes"), Filter = Langue.T("Tableau (*.csv)|*.csv"), FileName = $"programmes-{DateTime.Now:yyyy-MM-dd}.csv",
        };
        if (dialogue.ShowDialog() != true)
            return;
        var lignes = VueProgrammes.Cast<ProgrammeVM>().ToList();
        try
        {
            ExportCsv.Ecrire(dialogue.FileName, [.. new[] { "Nom", "Éditeur", "Version", "Installé le", "Taille", "Ouvert le", "Suggestion" }.Select(Langue.T)],
                lignes.Select(p => (IReadOnlyList<string>)[p.Nom, p.Editeur, p.Version, $"{p.Date:dd/MM/yyyy}", p.Taille, $"{p.Ouverture:dd/MM/yyyy}", Langue.T(p.Avis.Titre)]));
            Resume = $"{Mots.Nombre(lignes.Count, "ligne enregistrée")} dans {dialogue.FileName}.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Resume = $"La liste n'a pas pu être enregistrée : {e.Message.Trim()}";
        }
    }

    private static bool EstSuggere(ProgrammeVM p) => p.Avis.Niveau is NiveauAvis.Conseille or NiveauAvis.PeutEtre;

    /// <summary>L'utilisateur a tranché : plus d'avis sur ce programme.</summary>
    private void Garder()
    {
        var p = Selection!;
        try
        {
            AvisProgrammes.Garder(p.Programme);
            p.Avis = Avis.Aucun;
            VueProgrammes.Refresh();
            Resume = $"« {p.Nom} » : plus de suggestion. « Tout reproposer », page Suggestions, annule ce choix.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Resume = $"Ton choix n'a pas pu être enregistré : {e.Message.Trim()}";
        }
    }

    private readonly Fraicheur _lecture = new();

    public override void Activer()
    {
        // Première visite, ou un programme installé ou retiré entre-temps, sans passer par Hygie.
        if (!Occupe && _lecture.EstPerimee)
            _ = ChargerAsync();
        Store.ChargerSiPerime();
        Extensions.ChargerSiPerime();
        Notifications.ChargerSiPerime();
        ClicDroit.ChargerSiPerime();
        if (Onglet == 1)
            AvantApres.Charger();
    }

    public override int Onglet
    {
        get => base.Onglet;
        set
        {
            if (value == base.Onglet)
                return;
            base.Onglet = value;
            if (value == 1)
                AvantApres.Charger();
        }
    }

    private void SignalerCoches()
    {
        Signaler(nameof(Coches));
        Signaler(nameof(DesCoches));
        Signaler(nameof(TexteDesinstaller));
    }

    private async Task ChargerAsync()
    {
        _lecture.Noter();
        Occupe = true;
        try
        {
            var liste = await Task.Run(() => ProgrammesAPart.Completer(_inventaire.Lister()));
            var avant = Programmes.ToList();
            var choisi = Selection?.Programme;
            Programmes.Clear();
            foreach (var p in liste)
            {
                var ligne = new ProgrammeVM(p, avant.Find(a => RechercheRestes.MemeEntree(a.Programme, p)));
                ligne.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ProgrammeVM.EstCoche)) SignalerCoches(); };
                Programmes.Add(ligne);
            }
            SignalerCoches();
            Selection = _aMontrer ? VueProgrammes.Cast<ProgrammeVM>().FirstOrDefault()
                : choisi is null ? null : Programmes.FirstOrDefault(p => RechercheRestes.MemeEntree(p.Programme, choisi));
            _aMontrer = false;
            Resume = $"{Mots.Nombre(liste.Count, "programme installé")}.";
            _ = CompleterAsync(Programmes.ToList());
        }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            Suivi.NoterErreur("programmes", e);
            _lecture.Oublier();
            Resume = $"Windows n'a pas laissé lire les programmes : {e.Message.Trim()}";
        }
        finally { Occupe = false; }
    }

    /// <summary>Dernières ouvertures et tailles, sans retenir la liste : peser les dossiers muets prend quelques secondes.</summary>
    private async Task CompleterAsync(List<ProgrammeVM> lignes)
    {
        try
        {
            // Les icônes d'abord : une seconde, quand les tailles en demandent plusieurs.
            var images = await Task.Run(() => lignes.Select(l => l.Image ?? IconesProgrammes.Lire(l.Programme)).ToList());
            for (int i = 0; i < lignes.Count; i++)
                lignes[i].Image = images[i];
            var (usages, avis) = await Task.Run(() =>
            {
                var raccourcis = RaccourcisWindows.Lister(CancellationToken.None);
                var lus = DernierUsage.Lire(lignes.Select(l => l.Programme).ToList(), Microsoft.Win32.Registry.CurrentUser, raccourcis, CancellationToken.None).ToList();
                return (lus, AvisProgrammes.Donner(lus, ContexteAvis.Lire(raccourcis)));
            });
            // La liste a pu être relue entre-temps : l'autre passage la complétera.
            if (lignes.Count == 0 || !ReferenceEquals(Programmes.FirstOrDefault(), lignes[0]))
                return;
            for (int i = 0; i < lignes.Count; i++)
                lignes[i].Completer(usages[i].Usage, avis[i]);
            // Ces colonnes arrivent après la liste : sans cela, elle resterait triée sur des dates encore vides.
            VueProgrammes.Refresh();
            int suggeres = lignes.Count(EstSuggere);
            if (!Occupe)
                Resume = $"{Mots.Nombre(lignes.Count, "programme installé")}, {FormatTaille.Texte(lignes.Sum(l => l.TailleOctets))}."
                    + (suggeres > 0 ? $" {suggeres} à revoir." : "");
        }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            Resume = $"{Mots.Nombre(lignes.Count, "programme installé")}. Dernières ouvertures illisibles : {e.Message.Trim()}";
        }
    }

    /// <summary>Les programmes cochés, même masqués par le filtre ; sans case cochée, la ligne choisie.</summary>
    private List<ProgrammeInstalle> Cibles()
    {
        var coches = Programmes.Where(p => p.EstCoche).ToList();
        return (coches.Count > 0 ? coches : Selection is { } s ? [s] : []).Select(p => p.Programme).Where(p => p.DesinstallateurPresent).ToList();
    }

    private async Task DesinstallerAsync()
    {
        var cibles = Cibles();
        var laisses = Programmes.Where(p => p.EstCoche && !p.Programme.DesinstallateurPresent).Select(p => p.Nom).ToList();
        var question = cibles is [{ Paquet: not null } seule]
            ? $"Désinstaller « {seule.Nom} » ?\n\nWindows retire l'application et les données qu'il lui réserve, sans passer par la Corbeille. « Ce qu'il occupe » montre ce qui resterait ailleurs."
            : cibles.Count == 1
            ? $"Lancer la désinstallation de « {cibles[0].Nom} » ?\n\nSon propre désinstallateur va s'ouvrir. Une fois terminé, Hygie cherchera les restes et te les montrera avant toute suppression."
            : $"Désinstaller {Mots.Nombre(cibles.Count, "programme")}, l'un après l'autre ?\n\n{string.Join("\n", cibles.Take(12).Select(p => p.Nom))}"
                + (cibles.Count > 12 ? $"\n… et {Mots.Nombre(cibles.Count - 12, "autre")}" : "")
                + "\n\nChacun ouvre son propre désinstallateur ; le suivant attend que tu en aies fini avec lui. Hygie cherchera tous les restes à la fin.";
        if (laisses.Count > 0)
            question += $"\n\n{(laisses.Count == 1 ? "Coché, mais laissé" : "Cochés, mais laissés")} de côté : {string.Join(", ", laisses)}. "
                + $"{(laisses.Count == 1 ? "Son désinstallateur a disparu : choisis sa" : "Leur désinstallateur a disparu : choisis leur")} ligne, puis « Chercher les restes ».";
        if (MessageBox.Show(question, "Programmes", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;

        List<ProgrammeInstalle> partis = [], restes = [];
        List<string> rates = [];
        using var arret = new CancellationTokenSource();
        Restes.Clear();
        MessageRestes = "";
        _arret = arret;
        Occupe = EnSerie = true;
        try
        {
            for (int i = 0; i < cibles.Count && !arret.IsCancellationRequested; i++)
            {
                Resume = $"Désinstallation de {cibles[i].Nom}{(cibles.Count > 1 ? $" ({i + 1} sur {cibles.Count})" : "")} : réponds à sa fenêtre.";
                try { (await _inventaire.DesinstallerAsync(cibles[i], arret.Token) ? partis : restes).Add(cibles[i]); }
                catch (OperationCanceledException) { restes.Add(cibles[i]); }
                catch (Exception e) when (e is InvalidOperationException or Win32Exception)
                {
                    rates.Add($"{cibles[i].Nom} : {e.Message.Trim()}");
                }
            }
        }
        finally
        {
            _arret = null;
            Occupe = EnSerie = false;
        }

        if (rates.Count > 0)
            MessageBox.Show($"{Mots.Nombre(rates.Count, "désinstallateur n'a pas pu être lancé", "désinstallateurs n'ont pas pu être lancés")}.\n\n{string.Join("\n", rates)}",
                "Programmes", MessageBoxButton.OK, MessageBoxImage.Warning);
        await ChargerAsync();
        // Le nom d'un paquet ne suffit pas à reconnaître ses restes : « Claude » est aussi celui de dossiers de travail.
        if (partis.Where(p => p.Paquet is null).ToList() is { Count: > 0 } aFouiller)
            await ChercherRestesAsync(aFouiller);
        // Une même application web s'inscrit une fois par profil du navigateur : en retirer une laisse les autres.
        var encore = partis.Select(p => p.Nom).Distinct().Where(n => Programmes.Any(l => l.Nom.Equals(n, StringComparison.OrdinalIgnoreCase))).ToList();
        if (encore.Count > 0)
            Resume = $"{string.Join(", ", encore.Select(n => $"« {n} »"))} : une entrée est retirée, il en reste une autre du même nom dans la liste.";
        if (restes.Count > 0)
            Resume = restes.Count == 1
                ? $"« {restes[0].Nom} » est toujours installé (annulé, ou encore en cours). Actualise quand ce sera fini."
                : $"Toujours installés (annulés, ou encore en cours) : {string.Join(", ", restes.Select(p => p.Nom))}.";
    }

    private async Task ChercherRestesAsync(IReadOnlyList<ProgrammeInstalle> programmes)
    {
        Occupe = true;
        Restes.Clear();
        FermerOccupationCommande.Execute(null);
        try
        {
            var recherche = RechercheRestes.Systeme(_inventaire);
            var vus = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var programme in programmes)
                foreach (var r in await Task.Run(() => recherche.Chercher(programme)))
                    if (vus.Add(r.Chemin))
                        Restes.Add(new ResteVM(r, programmes.Count > 1 ? programme.Nom : null));
            _nomRestes = programmes.Count == 1 ? $"« {programmes[0].Nom} »" : Mots.Nombre(programmes.Count, "programme");
            MessageRestes = Restes.Count == 0
                ? $"Aucun reste trouvé pour {_nomRestes}."
                : $"Restes de {_nomRestes} : vérifie la liste, décoche ce que tu veux garder.";
        }
        catch (InvalidOperationException e)
        {
            MessageRestes = e.Message;
        }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            Suivi.NoterErreur("restes", e);
            MessageRestes = $"La recherche des restes de {(programmes.Count == 1 ? $"« {programmes[0].Nom} »" : Mots.Nombre(programmes.Count, "programme"))} s'est arrêtée : {e.Message.Trim()}"
                + (Restes.Count > 0 ? " Ceux trouvés avant sont dans la liste." : "");
        }
        finally { Occupe = false; }
    }

    /// <summary>Un programme que Windows ne connaît pas, ou dont le désinstallateur a disparu : on part de son dossier.</summary>
    private async Task RetirerDossierAsync()
    {
        var dialogue = new Microsoft.Win32.OpenFolderDialog { Title = Langue.T("Choisis le dossier du programme à retirer") };
        if (dialogue.ShowDialog() != true)
            return;
        Occupe = true;
        Restes.Clear();
        MessageRestes = "";
        ExamenDossier examen;
        try
        {
            Resume = "Examen du dossier…";
            examen = await Task.Run(() => RetraitDossier.Systeme(_inventaire).Examiner(dialogue.FolderName));
        }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            MessageRestes = $"Ce dossier n'a pas pu être examiné : {e.Message.Trim()}";
            return;
        }
        finally
        {
            Occupe = false;
            Resume = $"{Mots.Nombre(Programmes.Count, "programme installé")}.";
        }
        Montrer(examen);
    }

    internal void Montrer(ExamenDossier examen)
    {
        if (examen.Connu is { } connu)
        {
            Montrer(connu.Nom);
            MessageRestes = examen.Refus;
            return;
        }
        Restes.Clear();
        foreach (var r in examen.Surs)
            Restes.Add(new ResteVM(r));
        foreach (var r in examen.Proches)
            Restes.Add(new ResteVM(r) { EstCoche = false });
        _nomRestes = $"« {examen.Nom} »";
        MessageRestes = examen.Refus.Length > 0 ? examen.Refus
            : $"Retirer {_nomRestes} : vérifie la liste." + (examen.Proches.Count > 0 ? " Ce qui n'a été reconnu qu'à son nom est décoché." : "");
    }

    private async Task SupprimerRestesAsync()
    {
        var choisis = Restes.Where(r => r.EstCoche).Select(r => r.Reste).ToList();
        var place = Corbeille.Prevoir(choisis.Where(r => r.Type is TypeReste.Dossier or TypeReste.Raccourci).Select(r => (r.Chemin, r.Taille)));
        var refuses = choisis.Where(r => place.Refuses.Contains(r.Chemin)).ToList();
        choisis = choisis.Except(refuses).ToList();
        var refus = refuses.Count == 0 ? "" : $"Trop gros pour la Corbeille, Windows les effacerait pour de bon :\n{string.Join("\n", refuses.Select(r => r.Chemin))}\nHygie n'y touche pas.";
        if (choisis.Count == 0)
        {
            MessageBox.Show(refus, "Programmes", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (MessageBox.Show($"Retirer {Mots.Nombre(choisis.Count, "élément")} de {_nomRestes} ?\n\n"
                + "Dossiers et raccourcis partent à la Corbeille ; le reste est sauvegardé avant suppression."
                + (refus.Length > 0 ? $"\n\n{refus}" : "") + (place.ChasseAnciens ? "\n\nLa Corbeille est presque pleine : Windows en effacera les plus anciens éléments." : ""),
                "Programmes", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
            return;
        Occupe = true;
        try
        {
            var (retires, sauvegardes) = await Task.Run(() => RechercheRestes.Supprimer(choisis));
            Restes.Clear();
            MessageRestes = $"{Mots.Nombre(retires, "élément retiré")}."
                + (retires < choisis.Count ? $" {Mots.Nombre(choisis.Count - retires, "est resté", "sont restés")} en place : un fichier est ouvert, ou les droits manquent." : "")
                + (sauvegardes.Count > 0 ? $" Les sauvegardes sont dans {Sauvegardes.Dossier}." : "");
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException or InvalidOperationException
            or System.ComponentModel.Win32Exception or System.Runtime.InteropServices.COMException)
        {
            MessageRestes = $"Suppression incomplète : {e.Message} (ce qui sert à toute la machine exige les droits administrateur).";
        }
        finally { Occupe = false; }
        await ChargerAsync();
    }
}
