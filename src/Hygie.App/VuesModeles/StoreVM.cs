using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed class ApplicationStoreVM(ApplicationStore application) : ObservableObject
{
    private long? _taille;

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
    private bool _charge;

    public ObservableCollection<ApplicationStoreVM> Applications { get; } = [];
    public ICommand ActualiserCommande { get; }
    public ICommand DesinstallerCommande { get; }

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
    }

    public void ChargerUneFois()
    {
        if (_charge)
            return;
        _charge = true;
        _ = ChargerAsync();
    }

    private async Task ChargerAsync()
    {
        _occupe = true;
        try
        {
            Resume = "Lecture des applications…";
            var liste = (await Task.Run(ApplicationsStore.Lister)).Select(a => new ApplicationStoreVM(a)).ToList();
            Applications.Clear();
            foreach (var a in liste)
                Applications.Add(a);
            Resume = $"{liste.Count} applications du Microsoft Store.";
            foreach (var a in liste)
                if (await Task.Run(() => ApplicationsStore.Taille(a.Application)) is { } taille)
                    a.TailleOctets = taille;
            Resume = $"{liste.Count} applications du Microsoft Store, {FormatTaille.Texte(liste.Sum(a => a.TailleOctets))}.";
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
