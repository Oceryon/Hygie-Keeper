using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Data;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Suggestions;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed class ApplicationStoreVM(ApplicationStore application, DateTime? ouverture, Avis avis, long? taille) : ObservableObject
{
    /// <summary>Ce que disent les lecteurs d'écran.</summary>
    public override string ToString() => Nom;

    private long? _taille = taille;
    private Avis _avis = avis;

    public DateTime? Ouverture => ouverture;

    public Avis Avis
    {
        get => _avis;
        set
        {
            Changer(ref _avis, value);
            Signaler(nameof(RangAvis));
        }
    }

    public string RangAvis => $"{(int)_avis.Niveau} {_avis.Titre}";

    public ApplicationStore Application => application;
    public string Nom => application.Nom;
    public string Editeur => application.Editeur;
    public string Version => application.Version;
    public DateTime? Date => application.Date;
    public string Taille => _taille is { } t ? FormatTaille.Texte(t) : "";

    public long TailleOctets
    {
        get => _taille ?? 0;
        set
        {
            _taille = value;
            Signaler(nameof(Taille));
        }
    }
}

public sealed class StoreVM : ObservableObject
{
    private ApplicationStoreVM? _selection;
    private string _resume = "";
    private bool _occupe;
    private readonly Fraicheur _lecture = new();

    public ObservableCollection<ApplicationStoreVM> Applications { get; } = [];
    public ICommand ActualiserCommande { get; }
    public ICommand DesinstallerCommande { get; }
    public ICommand GarderCommande { get; }

    public ApplicationStoreVM? Selection
    {
        get => _selection;
        set => Changer(ref _selection, value);
    }

    public string Resume
    {
        get => _resume;
        private set => Changer(ref _resume, value);
    }

    public StoreVM()
    {
        ActualiserCommande = new CommandeAsynchrone(ChargerAsync, () => !_occupe);
        DesinstallerCommande = new CommandeAsynchrone(DesinstallerAsync, () => !_occupe && Selection is not null);
        GarderCommande = new Commande(Garder, () => Selection is { Avis.Niveau: not NiveauAvis.Aucun });
    }

    public void ChargerSiPerime()
    {
        if (_occupe || !_lecture.Reprendre())
            return;
        _ = ChargerAsync();
    }

    private void Garder()
    {
        var a = Selection!;
        try
        {
            AvisProgrammes.Garder(a.Application);
            a.Avis = Avis.Aucun;
            Resume = $"« {a.Nom} » : plus de suggestion. « Tout reproposer », page Suggestions, annule ce choix.";
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
            Resume = $"Ton choix n'a pas pu être enregistré : {e.Message.Trim()}";
        }
    }

    private async Task ChargerAsync()
    {
        _occupe = true;
        try
        {
            Resume = "Lecture des applications…";
            var tailles = Applications.Where(a => a.TailleOctets > 0).ToDictionary(a => a.Application.NomComplet, a => a.TailleOctets);
            var choisie = Selection?.Application.Famille;
            var liste = await Task.Run(() =>
            {
                var ouvertures = DernierUsage.OuverturesStore(Microsoft.Win32.Registry.CurrentUser);
                var contexte = ContexteAvis.Lire([]);
                return ApplicationsStore.Lister().Where(a => !a.HorsDuStore).Select(a =>
                {
                    DateTime? ouverture = ouvertures.TryGetValue(a.Famille, out var vue) ? vue : null;
                    return new ApplicationStoreVM(a, ouverture, AvisProgrammes.Donner(a, ouverture, contexte), tailles.TryGetValue(a.NomComplet, out var t) ? t : null);
                }).ToList();
            });
            Applications.Clear();
            foreach (var a in liste)
                Applications.Add(a);
            Selection = liste.Find(a => a.Application.Famille == choisie);
            Resume = $"{Mots.Nombre(liste.Count, "application")} du Microsoft Store.";
            foreach (var a in liste)
                if (await Task.Run(() => ApplicationsStore.Taille(a.Application)) is { } taille)
                    a.TailleOctets = taille;
            // Pesées après coup : sans cela, la liste resterait triée sur des tailles encore vides.
            CollectionViewSource.GetDefaultView(Applications).Refresh();
            Resume = $"{Mots.Nombre(liste.Count, "application")} du Microsoft Store, {FormatTaille.Texte(liste.Sum(a => a.TailleOctets))}.";
        }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            Suivi.NoterErreur("applications du Store", e);
            Resume = $"Windows n'a pas donné toute la liste : {e.Message.Trim()}";
        }
        finally
        {
            _occupe = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private async Task DesinstallerAsync()
    {
        var a = Selection!.Application;
        if (MessageBox.Show($"Désinstaller « {a.Nom} » ?\n\nWindows retire l'application et ses données locales pour ton compte. "
                + "Rien ne va à la Corbeille : pour la retrouver, il faudra la réinstaller depuis le Microsoft Store.",
                "Programmes", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
            return;
        Resume = $"Désinstallation de {a.Nom}…";
        var erreur = await ApplicationsStore.DesinstallerAsync(a);
        await ChargerAsync();
        Resume = erreur is null ? $"« {a.Nom} » est désinstallée." : $"Windows a refusé : {erreur}";
    }
}
