using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using NettoyeurPC.Coeur.Espace;
using NettoyeurPC.Coeur.Systeme;

namespace NettoyeurPC.App.VuesModeles;

public sealed class DossierVM(PoidsDossier dossier, long total)
{
    public string Chemin => dossier.Chemin;
    public string Nom => Path.GetFileName(dossier.Chemin) is { Length: > 0 } n ? n : dossier.Chemin;
    public string Taille => FormatTaille.Texte(dossier.Taille);
    public string Fichiers => $"{dossier.Fichiers:N0} fichiers";
    public double Part => total == 0 ? 0 : 100.0 * dossier.Taille / total;
    public bool EstDossier => Directory.Exists(dossier.Chemin);
}

public sealed class FichierVM(string chemin, long taille, DateTime? modification) : ObservableObject
{
    private bool _estCoche;
    public string Chemin => chemin;
    public long TailleOctets => taille;
    public string Taille => FormatTaille.Texte(taille);
    public DateTime? Modification => modification;

    public bool EstCoche
    {
        get => _estCoche;
        set => Changer(ref _estCoche, value);
    }
}

public sealed class GroupeVM(GroupeDoublons groupe)
{
    public string Entete => $"{groupe.Chemins.Count} copies de {FormatTaille.Texte(groupe.Taille)} · {FormatTaille.Texte(groupe.Gaspille)} récupérables";
    public ObservableCollection<FichierVM> Fichiers { get; } = new(groupe.Chemins.Select(c => new FichierVM(c, groupe.Taille, null)));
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
    public ObservableCollection<FichierVM> GrosFichiers { get; } = [];
    public ObservableCollection<GroupeVM> Doublons { get; } = [];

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
        });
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
        CocherSaufUnCommande = new Commande(() =>
        {
            foreach (var g in Doublons)
                for (int i = 0; i < g.Fichiers.Count; i++)
                    g.Fichiers[i].EstCoche = i > 0;
        }, () => Doublons.Count > 0);
        CorbeilleDoublonsCommande = new Commande(CorbeilleDoublons, () => !EnCours && Doublons.Any(g => g.Fichiers.Any(f => f.EstCoche)));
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
                Doublons.Add(new GroupeVM(g));
            Resume = groupes.Count == 0
                ? $"Aucun doublon d'au moins 1 Mo dans {racine}."
                : $"{groupes.Count} groupes de doublons, {FormatTaille.Texte(groupes.Sum(g => g.Gaspille))} récupérables en gardant un exemplaire de chaque.";
        }
        catch (OperationCanceledException) { Resume = "Recherche annulée."; }
        finally { Terminer(); }
    }

    private void CorbeilleDoublons()
    {
        foreach (var g in Doublons)
            if (g.Fichiers.All(f => f.EstCoche))
            {
                MessageBox.Show("Un groupe a tous ses exemplaires cochés : garde-en au moins un.", "Espace disque",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        var choisis = Doublons.SelectMany(g => g.Fichiers.Where(f => f.EstCoche)).ToList();
        if (EnvoyerALaCorbeille(choisis, null))
            foreach (var g in Doublons.ToList())
            {
                foreach (var f in g.Fichiers.Where(f => !File.Exists(f.Chemin)).ToList())
                    g.Fichiers.Remove(f);
                if (g.Fichiers.Count < 2)
                    Doublons.Remove(g);
            }
    }

    private bool EnvoyerALaCorbeille(List<FichierVM> fichiers, ObservableCollection<FichierVM>? liste)
    {
        long total = fichiers.Sum(f => f.TailleOctets);
        if (MessageBox.Show($"Envoyer {fichiers.Count} fichier(s) ({FormatTaille.Texte(total)}) à la Corbeille ?\n\n"
                + string.Join("\n", fichiers.Take(8).Select(f => f.Chemin)) + (fichiers.Count > 8 ? "\n…" : ""),
                "Espace disque", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return false;
        Corbeille.Envoyer(fichiers.Select(f => f.Chemin));
        int partis = fichiers.Count(f => !File.Exists(f.Chemin));
        if (liste is not null)
            foreach (var f in fichiers.Where(f => !File.Exists(f.Chemin)))
                liste.Remove(f);
        Resume = $"{partis} fichier(s) envoyé(s) à la Corbeille." + (partis < fichiers.Count ? $" {fichiers.Count - partis} ouvert(s) ou protégé(s) laissé(s)." : "")
            + " Vide la Corbeille pour récupérer réellement la place.";
        return true;
    }
}
