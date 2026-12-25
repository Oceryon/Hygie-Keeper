using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Hygie.Coeur.Espace;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed class DossierVM(PoidsDossier dossier, long total)
{
    public string Chemin => dossier.Chemin;
    public string Nom => Path.GetFileName(dossier.Chemin) is { Length: > 0 } n ? n : dossier.Chemin;
    public string Taille => FormatTaille.Texte(dossier.Taille);
    public string Fichiers => Mots.Nombre(dossier.Fichiers, "fichier");
    public double Part => total == 0 ? 0 : 100.0 * dossier.Taille / total;
    public bool EstDossier => Directory.Exists(dossier.Chemin);
    public long Octets => dossier.Taille;

    /// <summary>Lu au survol de la carte et par les lecteurs d'écran.</summary>
    public override string ToString() => $"{Nom} : {Taille}, {Part:N0} %, {Fichiers}";
}

public sealed class TypeVM(PoidsType type, long total)
{
    /// <summary>Ce que disent les lecteurs d'écran.</summary>
    public override string ToString() => $"{Nom}, {Taille}";

    public string Nom => type.Nom;
    public string Detail => string.Join(", ", type.Extensions);
    public string Taille => FormatTaille.Texte(type.Taille);
    public string Fichiers => Mots.Nombre(type.Fichiers, "fichier");
    public double Part => total == 0 ? 0 : 100.0 * type.Taille / total;
}

public class FichierVM(string chemin, long taille, DateTime? modification) : ObservableObject
{
    /// <summary>Ce que disent les lecteurs d'écran.</summary>
    public override string ToString() => $"{Path.GetFileName(Chemin)}, {Taille}";

    private bool _estCoche;
    public string Chemin => chemin;
    public long TailleOctets => taille;
    public string Taille => FormatTaille.Texte(taille);
    public DateTime? Modification => modification;

    public bool EstCoche
    {
        get => _estCoche;
        set => Cocher(ref _estCoche, value);
    }
}

public sealed class PhotoVM(Photo photo, bool meilleure) : FichierVM(photo.Chemin, photo.Taille, photo.PriseLe?.LocalDateTime)
{
    private readonly Lazy<BitmapSource?> _vignette = new(() => Lire(photo.Chemin));

    public string Detail => $"{photo.Largeur} × {photo.Hauteur} · {Taille}" + (meilleure ? " · la meilleure" : "");
    public string Dossier => Path.GetDirectoryName(Chemin) ?? "";
    public string Nom => Path.GetFileName(Chemin);

    /// <summary>Lue hors du fil de l'interface ; chargée d'un coup, pour ne pas garder le fichier ouvert.</summary>
    public BitmapSource? Vignette => _vignette.Value;

    private static BitmapSource? Lire(string chemin)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.DecodePixelHeight = 130;
            image.UriSource = new Uri(chemin);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }
}

public sealed class GroupeVM(string entete, IEnumerable<FichierVM> fichiers)
{
    public string Entete => entete;
    public ObservableCollection<FichierVM> Fichiers { get; } = new(fichiers);
}

public sealed class EspaceVM : Section
{
    private const int OngletDoublons = 4, OngletEvolution = 7, OngletRanger = 8, OngletSansJeter = 9, OngletDisque = 10, OngletPhotos = 11, OngletChanger = 12;

    private string _racine = Path.GetPathRoot(Environment.SystemDirectory)!;
    private string _resume = "Choisis un lecteur ou un dossier, puis lance l'analyse.";
    private bool _enCours;
    private CancellationTokenSource? _annulation;
    private FichierVM? _grosSelectionne;
    private IReadOnlyList<DossierVM> _carte = [];
    private bool _racineExiste = true;

    public override string Titre => "Espace disque";
    public override string Icone => "";
    public override ICommand Rafraichir => AnalyserCommande;
    public override IReadOnlyList<string> Onglets { get; } = ["Carte", "Dossiers", "Types", "Gros fichiers", "Doublons", "Photos proches", "Dossiers vides", "Ce qui a grossi", "Ranger", "Sans rien jeter", "Disque à vider", "Photos par date", "Changer de disque"];

    public EvolutionVM Evolution { get; }
    public RangerVM Ranger { get; } = new();
    public PhotosParDateVM PhotosParDate { get; } = new();
    public DossiersDeplacesVM Deplaces { get; } = new();
    public SansJeterVM SansJeter { get; } = new();
    public DisqueAViderVM DisqueAVider { get; } = new();

    public override IEnumerable<(string, string, Action)> Contenu =>
        [("Ranger des photos par année et par mois", "trier classer images vrac date prise de vue dossier album vidéos", () => Onglet = OngletPhotos),
         ("Ranger Téléchargements et le Bureau", "trier fichiers classer ordre désordre images documents vidéos par genre année", () => Onglet = OngletRanger),
            ("Compresser un jeu ou un logiciel", "gagner place sans supprimer désinstaller compact compression jeux steam", () => Onglet = OngletSansJeter),
            ("Déplacer Documents, Images ou Téléchargements sur un autre disque", "changer emplacement dossier windows disque plein libérer place second disque", () => Onglet = OngletChanger),
            ("Mettre un gros dossier de côté", "déplacer autre disque externe archiver libérer place vidéos", () => Onglet = OngletSansJeter),
            ("Effacer ou donner un vieux disque", "clé usb vider formater comparer copie déjà sauvegardé ancien disque dur", () => Onglet = OngletDisque)];

    public override int Onglet
    {
        get => base.Onglet;
        set
        {
            base.Onglet = value;
            if (value == OngletEvolution)
                Evolution.Charger();
            else if (value == OngletRanger)
                Ranger.Ouvrir();
            else if (value == OngletPhotos)
                PhotosParDate.Ouvrir();
            else if (value == OngletChanger)
                Deplaces.Ouvrir();
            else if (value == OngletSansJeter)
                SansJeter.Ouvrir();
            else if (value == OngletDisque)
                DisqueAVider.Ouvrir();
        }
    }

    public ObservableCollection<DossierVM> Dossiers { get; } = [];
    public ObservableCollection<TypeVM> Types { get; } = [];
    public ObservableCollection<FichierVM> GrosFichiers { get; } = [];
    public ObservableCollection<GroupeVM> Doublons { get; } = [];
    public ObservableCollection<GroupeVM> Photos { get; } = [];
    public ObservableCollection<FichierVM> Vides { get; } = [];

    /// <summary>Les mêmes dossiers, pour la carte en rectangles ; remplacés d'un bloc, elle ne se redessine qu'une fois.</summary>
    public IReadOnlyList<DossierVM> Carte
    {
        get => _carte;
        private set => Changer(ref _carte, value);
    }

    public ICommand ParcourirCommande { get; }
    public ICommand AnalyserCommande { get; }
    public ICommand RemonterCommande { get; }
    public ICommand OuvrirDossierCommande { get; }
    public ICommand ChercherDoublonsCommande { get; }
    public ICommand AnnulerCommande { get; }
    public ICommand MontrerCommande { get; }
    public ICommand CorbeilleGrosCommande { get; }
    public ICommand CocherSaufUnCommande { get; }
    public ICommand CorbeilleDoublonsCommande { get; }
    public ICommand ChercherPhotosCommande { get; }
    public ICommand CocherPhotosCommande { get; }
    public ICommand CorbeillePhotosCommande { get; }
    public ICommand ChercherVidesCommande { get; }
    public ICommand CocherVidesCommande { get; }
    public ICommand CorbeilleVidesCommande { get; }

    public string Racine
    {
        get => _racine;
        set
        {
            if (Changer(ref _racine, value))
                _ = VerifierRacineAsync(value);
        }
    }

    /// <summary>Un partage réseau éteint met des secondes à répondre : jamais dans le fil de la fenêtre.</summary>
    private async Task VerifierRacineAsync(string racine)
    {
        bool existe = await Task.Run(() => Chemins.Saisi(racine) is var chemin && Path.IsPathFullyQualified(chemin) && Directory.Exists(chemin));
        if (racine != Racine)
            return;
        _racineExiste = existe;
        CommandManager.InvalidateRequerySuggested();
    }

    private bool PeutChercher => !EnCours && _racineExiste;

    public string Resume
    {
        get => _resume;
        private set => Changer(ref _resume, value);
    }

    public bool EnCours
    {
        get => _enCours;
        private set => Changer(ref _enCours, value);
    }

    public FichierVM? GrosSelectionne
    {
        get => _grosSelectionne;
        set => Changer(ref _grosSelectionne, value);
    }

    public EspaceVM()
    {
        Evolution = new EvolutionVM(Examiner);
        ParcourirCommande = new Commande(() =>
        {
            var dialogue = new OpenFolderDialog { Title = Langue.T("Dossier ou lecteur à analyser"), InitialDirectory = _racineExiste ? Chemins.Saisi(Racine) : "" };
            if (dialogue.ShowDialog() == true)
                Racine = dialogue.FolderName;
        }, () => !EnCours);
        AnalyserCommande = new CommandeAsynchrone(AnalyserAsync, () => PeutChercher);
        RemonterCommande = new CommandeAsynchrone(async () =>
        {
            Racine = Parent(Racine)!;
            await AnalyserAsync();
        }, () => !EnCours && Parent(Racine) is not null);
        OuvrirDossierCommande = new Commande(async (object? o) =>
        {
            if (o is DossierVM { EstDossier: true } d)
            {
                Racine = d.Chemin;
                await AnalyserAsync();
            }
        }, () => !EnCours);
        ChercherDoublonsCommande = new CommandeAsynchrone(ChercherDoublonsAsync, () => PeutChercher);
        ChercherVidesCommande = new CommandeAsynchrone(ChercherVidesAsync, () => PeutChercher);
        CocherVidesCommande = new Commande(() =>
        {
            bool cocher = Vides.Any(v => !v.EstCoche);
            foreach (var v in Vides)
                v.EstCoche = cocher;
        }, () => Vides.Count > 0);
        CorbeilleVidesCommande = new CommandeAsynchrone(JeterVidesAsync, () => !EnCours && Vides.Any(v => v.EstCoche));
        AnnulerCommande = new Commande(() => _annulation?.Cancel(), () => EnCours);
        MontrerCommande = new Commande((object? o) =>
        {
            var vise = (o as DossierVM)?.Chemin ?? (o as FichierVM ?? GrosSelectionne)?.Chemin;
            if (vise is { } chemin)
                EnvoiCorbeille.Montrer(chemin);
        });
        CorbeilleGrosCommande = new Commande(() => EnvoyerALaCorbeille(GrosFichiers.Where(f => f.EstCoche).ToList(), GrosFichiers),
            () => !EnCours && GrosFichiers.Any(f => f.EstCoche));
        CocherSaufUnCommande = new Commande(() => CocherSaufLePremier(Doublons), () => Doublons.Count > 0);
        CorbeilleDoublonsCommande = new Commande(() => CorbeilleGroupes(Doublons), () => !EnCours && Doublons.Any(g => g.Fichiers.Any(f => f.EstCoche)));
        ChercherPhotosCommande = new CommandeAsynchrone(ChercherPhotosAsync, () => PeutChercher);
        CocherPhotosCommande = new Commande(() => CocherSaufLePremier(Photos), () => Photos.Count > 0);
        CorbeillePhotosCommande = new Commande(() => CorbeilleGroupes(Photos), () => !EnCours && Photos.Any(g => g.Fichiers.Any(f => f.EstCoche)));
    }

    private static string? Parent(string dossier) => Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Chemins.Saisi(dossier)));

    /// <summary>Ouvre l'analyse sur ce dossier, depuis une autre page.</summary>
    public void Examiner(string dossier)
    {
        if (EnCours)
            return;
        Racine = dossier;
        Onglet = 0;
        AnalyserCommande.Execute(null);
    }

    private CancellationTokenSource Demarrer()
    {
        _annulation = new CancellationTokenSource();
        Racine = Chemins.Saisi(Racine);
        EnCours = true;
        CommandManager.InvalidateRequerySuggested();
        return _annulation;
    }

    private void Terminer()
    {
        EnCours = false;
        _annulation = null;
        CommandManager.InvalidateRequerySuggested();
    }

    private async Task AnalyserAsync()
    {
        var annulation = Demarrer();
        var racine = Racine;
        var progression = new Progress<int>(n => Resume = $"Analyse de {racine} : {Mots.Nombre(n, "fichier")}…");
        try
        {
            var resultat = await Task.Run(() => AnalyseEspace.Analyser(racine, 100, progression, annulation.Token));
            Montrer(resultat);
        }
        catch (OperationCanceledException) { Resume = "Analyse annulée."; }
        finally { Terminer(); }
    }

    internal void Montrer(ResultatEspace resultat)
    {
        Dossiers.Clear();
        foreach (var d in resultat.Dossiers)
            Dossiers.Add(new DossierVM(d, resultat.Total));
        Carte = Dossiers.ToList();
        Types.Clear();
        foreach (var t in resultat.Types)
            Types.Add(new TypeVM(t, resultat.Total));
        GrosFichiers.Clear();
        foreach (var f in resultat.GrosFichiers)
            GrosFichiers.Add(new FichierVM(f.Chemin, f.Taille, f.Modification));
        Resume = $"{resultat.Racine} : {FormatTaille.Texte(resultat.Total)} dans {Mots.Nombre(resultat.Fichiers, "fichier accessible")}.";
    }

    /// <summary>Un exemplaire en trop, pour un programme, est un fichier attendu à sa place.</summary>
    private const string HorsPerimetre = " Windows, les programmes et leurs données ne sont pas regardés : ils gardent exprès plusieurs exemplaires.";

    private async Task ChercherDoublonsAsync()
    {
        var annulation = Demarrer();
        var racine = Racine;
        Onglet = OngletDoublons;
        var progression = new Progress<int>(n => Resume = $"Doublons dans {racine} : {Mots.Nombre(n, "fichier")} d'au moins 1 Mo, examen en cours…");
        try
        {
            var groupes = await Task.Run(() => AnalyseEspace.ChercherDoublons(racine, 1024 * 1024, progression, annulation.Token));
            Doublons.Clear();
            foreach (var g in groupes)
                Doublons.Add(new GroupeVM($"{g.Chemins.Count} copies de {FormatTaille.Texte(g.Taille)} · {FormatTaille.Texte(g.Gaspille)} récupérables",
                    g.Chemins.Select(c => new FichierVM(c, g.Taille, null))));
            Resume = groupes.Count == 0
                ? $"Aucun doublon d'au moins 1 Mo dans {racine}."
                : $"{Mots.Nombre(groupes.Count, "groupe", "groupes")} de doublons, {FormatTaille.Texte(groupes.Sum(g => g.Gaspille))} récupérables en gardant un exemplaire de chaque.";
            Resume += HorsPerimetre;
        }
        catch (OperationCanceledException) { Resume = "Recherche annulée."; }
        finally { Terminer(); }
    }

    private async Task ChercherPhotosAsync()
    {
        var annulation = Demarrer();
        var racine = Racine;
        var progression = new Progress<int>(n => Resume = $"Photos dans {racine} : {n:N0} lues…");
        Resume = $"Photos dans {racine}…";
        try
        {
            var groupes = await Task.Run(() => PhotosProches.ChercherAsync(racine, progression, annulation.Token));
            Photos.Clear();
            foreach (var g in groupes)
                Photos.Add(new GroupeVM($"{g.Photos.Count} versions · {FormatTaille.Texte(g.Recuperable)} récupérables",
                    g.Photos.Select((p, i) => new PhotoVM(p, i == 0))));
            Resume = groupes.Count == 0
                ? $"Aucune photo en plusieurs versions dans {racine}."
                : $"{Mots.Nombre(groupes.Count, "photo", "photos")} en plusieurs versions, {FormatTaille.Texte(groupes.Sum(g => g.Recuperable))} récupérables en gardant la meilleure. Regarde avant de cocher : une retouche légère se ressemble aussi.";
            Resume += HorsPerimetre;
        }
        catch (OperationCanceledException) { Resume = "Recherche annulée."; }
        finally { Terminer(); }
    }

    private async Task ChercherVidesAsync()
    {
        var annulation = Demarrer();
        var racine = Racine;
        var progression = new Progress<int>(n => Resume = $"Dossiers vides dans {racine} : {n:N0} dossiers vus…");
        Resume = $"Dossiers vides dans {racine}…";
        try
        {
            var vides = await Task.Run(() => DossiersVides.Chercher(racine, progression, annulation.Token));
            Vides.Clear();
            foreach (var v in vides)
                Vides.Add(new FichierVM(v, 0, null));
            Resume = vides.Count == 0
                ? $"Aucun dossier vide à retirer dans {racine}. Ceux de Windows, des programmes et des données d'application ne sont pas regardés."
                : $"{Mots.Nombre(vides.Count, "dossier")} sans aucun fichier. Les retirer range, sans libérer de place ; un logiciel recrée le sien s'il en a besoin.";
        }
        catch (OperationCanceledException) { Resume = "Recherche annulée."; }
        finally { Terminer(); }
    }

    private async Task JeterVidesAsync()
    {
        var choisis = Vides.Where(v => v.EstCoche).ToList();
        var encoreVides = await Task.Run(() => choisis.Where(v => DossiersVides.EstVide(v.Chemin)).Select(v => v.Chemin).ToHashSet());
        if (encoreVides.Count == 0)
        {
            Resume = "Ces dossiers ont disparu ou ne sont plus vides : rien n'a été retiré. Cherche de nouveau.";
            return;
        }
        if (EnvoyerALaCorbeille(choisis.Where(v => encoreVides.Contains(v.Chemin)).ToList(), null, "dossier"))
            foreach (var v in choisis.Where(v => !Directory.Exists(v.Chemin)))
                Vides.Remove(v);
    }

    private static void CocherSaufLePremier(IEnumerable<GroupeVM> groupes)
    {
        foreach (var g in groupes)
            for (int i = 0; i < g.Fichiers.Count; i++)
                g.Fichiers[i].EstCoche = i > 0;
    }

    private void CorbeilleGroupes(ObservableCollection<GroupeVM> groupes)
    {
        foreach (var g in groupes)
            if (g.Fichiers.All(f => f.EstCoche))
            {
                MessageBox.Show("Un groupe a tous ses exemplaires cochés : garde-en au moins un.", "Espace disque",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        var choisis = groupes.SelectMany(g => g.Fichiers.Where(f => f.EstCoche)).ToList();
        if (EnvoyerALaCorbeille(choisis, null))
            foreach (var g in groupes.ToList())
            {
                foreach (var f in g.Fichiers.Where(f => !File.Exists(f.Chemin)).ToList())
                    g.Fichiers.Remove(f);
                if (g.Fichiers.Count < 2)
                    groupes.Remove(g);
            }
    }

    private bool EnvoyerALaCorbeille(List<FichierVM> fichiers, ObservableCollection<FichierVM>? liste, string nature = "fichier")
    {
        if (EnvoiCorbeille.Demander("Espace disque", fichiers.Select(f => (f.Chemin, f.TailleOctets)).ToList()) is not { } partis)
            return false;
        if (liste is not null)
            foreach (var f in fichiers.Where(f => !File.Exists(f.Chemin)))
                liste.Remove(f);
        Resume = $"{Mots.Nombre(partis, $"{nature} envoyé")} à la Corbeille." + (partis < fichiers.Count ? $" {Mots.Nombre(fichiers.Count - partis, "ouvert ou protégé, laissé en place", "ouverts ou protégés, laissés en place")}." : "")
            + " Vide la Corbeille pour récupérer réellement la place.";
        return true;
    }
}
