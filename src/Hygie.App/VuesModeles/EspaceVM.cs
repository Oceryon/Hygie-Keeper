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
    public string Fichiers => $"{dossier.Fichiers:N0} fichiers";
    public double Part => total == 0 ? 0 : 100.0 * dossier.Taille / total;
    public bool EstDossier => Directory.Exists(dossier.Chemin);
}

public sealed class TypeVM(PoidsType type, long total)
{
    public string Nom => type.Nom;
    public string Detail => string.Join(", ", type.Extensions);
    public string Taille => FormatTaille.Texte(type.Taille);
    public string Fichiers => $"{type.Fichiers:N0} fichiers";
    public double Part => total == 0 ? 0 : 100.0 * type.Taille / total;
}

public class FichierVM(string chemin, long taille, DateTime? modification) : ObservableObject
{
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
    private string _racine = Path.GetPathRoot(Environment.SystemDirectory)!;
    private string _resume = "Choisis un lecteur ou un dossier, puis lance l'analyse.";
    private bool _enCours;
    private CancellationTokenSource? _annulation;
    private FichierVM? _grosSelectionne;

    public override string Titre => "Espace disque";
    public override string Icone => "";

    public ObservableCollection<DossierVM> Dossiers { get; } = [];
    public ObservableCollection<TypeVM> Types { get; } = [];
    public ObservableCollection<FichierVM> GrosFichiers { get; } = [];
    public ObservableCollection<GroupeVM> Doublons { get; } = [];
    public ObservableCollection<GroupeVM> Photos { get; } = [];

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

    public string Racine
    {
        get => _racine;
        set => Changer(ref _racine, value);
    }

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
        ParcourirCommande = new Commande(() =>
        {
            var dialogue = new OpenFolderDialog { Title = "Dossier ou lecteur à analyser", InitialDirectory = Racine };
            if (dialogue.ShowDialog() == true)
                Racine = dialogue.FolderName;
        }, () => !EnCours);
        AnalyserCommande = new CommandeAsynchrone(AnalyserAsync, () => !EnCours && Directory.Exists(Racine));
        RemonterCommande = new CommandeAsynchrone(async () =>
        {
            Racine = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Racine))!;
            await AnalyserAsync();
        }, () => !EnCours && Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Racine)) is not null);
        OuvrirDossierCommande = new Commande(async (object? o) =>
        {
            if (o is DossierVM { EstDossier: true } d)
            {
                Racine = d.Chemin;
                await AnalyserAsync();
            }
        }, () => !EnCours);
        ChercherDoublonsCommande = new CommandeAsynchrone(ChercherDoublonsAsync, () => !EnCours && Directory.Exists(Racine));
        AnnulerCommande = new Commande(() => _annulation?.Cancel(), () => EnCours);
        MontrerCommande = new Commande((object? o) =>
        {
            var chemin = (o as FichierVM ?? GrosSelectionne)?.Chemin;
            if (chemin is not null && File.Exists(chemin))
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{chemin}\"") { UseShellExecute = true });
        });
        CorbeilleGrosCommande = new Commande(() => EnvoyerALaCorbeille(GrosFichiers.Where(f => f.EstCoche).ToList(), GrosFichiers),
            () => !EnCours && GrosFichiers.Any(f => f.EstCoche));
        CocherSaufUnCommande = new Commande(() => CocherSaufLePremier(Doublons), () => Doublons.Count > 0);
        CorbeilleDoublonsCommande = new Commande(() => CorbeilleGroupes(Doublons), () => !EnCours && Doublons.Any(g => g.Fichiers.Any(f => f.EstCoche)));
        ChercherPhotosCommande = new CommandeAsynchrone(ChercherPhotosAsync, () => !EnCours && Directory.Exists(Racine));
        CocherPhotosCommande = new Commande(() => CocherSaufLePremier(Photos), () => Photos.Count > 0);
        CorbeillePhotosCommande = new Commande(() => CorbeilleGroupes(Photos), () => !EnCours && Photos.Any(g => g.Fichiers.Any(f => f.EstCoche)));
    }

    /// <summary>Ouvre l'analyse sur ce dossier, depuis une autre page.</summary>
    public void Examiner(string dossier)
    {
        if (EnCours)
            return;
        Racine = dossier;
        AnalyserCommande.Execute(null);
    }

    private CancellationTokenSource Demarrer()
    {
        _annulation = new CancellationTokenSource();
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
        var racine = Racine;
        var annulation = Demarrer();
        var progression = new Progress<int>(n => Resume = $"Analyse de {racine} : {n:N0} fichiers…");
        try
        {
            var resultat = await Task.Run(() => AnalyseEspace.Analyser(racine, 100, progression, annulation.Token));
            Dossiers.Clear();
            foreach (var d in resultat.Dossiers)
                Dossiers.Add(new DossierVM(d, resultat.Total));
            Types.Clear();
            foreach (var t in resultat.Types)
                Types.Add(new TypeVM(t, resultat.Total));
            GrosFichiers.Clear();
            foreach (var f in resultat.GrosFichiers)
                GrosFichiers.Add(new FichierVM(f.Chemin, f.Taille, f.Modification));
            Resume = $"{resultat.Racine} : {FormatTaille.Texte(resultat.Total)} dans {resultat.Fichiers:N0} fichiers accessibles. Double-clic sur un dossier pour y descendre.";
        }
        catch (OperationCanceledException) { Resume = "Analyse annulée."; }
        finally { Terminer(); }
    }

    private async Task ChercherDoublonsAsync()
    {
        var racine = Racine;
        var annulation = Demarrer();
        var progression = new Progress<int>(n => Resume = $"Doublons dans {racine} : {n:N0} fichiers d'au moins 1 Mo examinés…");
        try
        {
            var groupes = await Task.Run(() => AnalyseEspace.ChercherDoublons(racine, 1024 * 1024, progression, annulation.Token));
            Doublons.Clear();
            foreach (var g in groupes)
                Doublons.Add(new GroupeVM($"{g.Chemins.Count} copies de {FormatTaille.Texte(g.Taille)} · {FormatTaille.Texte(g.Gaspille)} récupérables",
                    g.Chemins.Select(c => new FichierVM(c, g.Taille, null))));
            Resume = groupes.Count == 0
                ? $"Aucun doublon d'au moins 1 Mo dans {racine}."
                : $"{groupes.Count} groupes de doublons, {FormatTaille.Texte(groupes.Sum(g => g.Gaspille))} récupérables en gardant un exemplaire de chaque.";
        }
        catch (OperationCanceledException) { Resume = "Recherche annulée."; }
        finally { Terminer(); }
    }

    private async Task ChercherPhotosAsync()
    {
        var racine = Racine;
        var annulation = Demarrer();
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
                : $"{groupes.Count} photo(s) en plusieurs versions, {FormatTaille.Texte(groupes.Sum(g => g.Recuperable))} récupérables en gardant la meilleure. Regarde avant de cocher : une retouche légère se ressemble aussi.";
        }
        catch (OperationCanceledException) { Resume = "Recherche annulée."; }
        finally { Terminer(); }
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

    private bool EnvoyerALaCorbeille(List<FichierVM> fichiers, ObservableCollection<FichierVM>? liste)
    {
        if (EnvoiCorbeille.Demander("Espace disque", fichiers.Select(f => (f.Chemin, f.TailleOctets)).ToList()) is not { } partis)
            return false;
        if (liste is not null)
            foreach (var f in fichiers.Where(f => !File.Exists(f.Chemin)))
                liste.Remove(f);
        Resume = $"{partis} fichier(s) envoyé(s) à la Corbeille." + (partis < fichiers.Count ? $" {fichiers.Count - partis} ouvert(s) ou protégé(s) laissé(s)." : "")
            + " Vide la Corbeille pour récupérer réellement la place.";
        return true;
    }
}
