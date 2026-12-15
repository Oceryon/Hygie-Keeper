using System.Collections.ObjectModel;
using System.IO;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed class ProgrammeVM(ProgrammeInstalle programme)
{
    public ProgrammeInstalle Programme => programme;
    public string Nom => programme.Nom;
    public string Editeur => programme.Editeur ?? "";
    public string Version => programme.Version ?? "";
    public DateTime? Date => programme.DateInstallation;
    public long TailleOctets => programme.Taille ?? 0;
    public string Taille => programme.Taille is { } t ? FormatTaille.Texte(t) : "";
    public string Portee => programme.Portee == PorteeInstallation.Utilisateur ? "Utilisateur" : "Tous";
    public string Etat => programme.DesinstallateurPresent ? "" : "Désinstallateur introuvable";
}

public sealed class ResteVM(Reste reste) : ObservableObject
{
    private bool _estCoche = true;
    public Reste Reste => reste;
    public string Chemin => reste.Chemin;
    public string Description => reste.Type == TypeReste.Dossier
        ? $"{reste.Raison} · {FormatTaille.Texte(reste.Taille)} · vers la Corbeille"
        : $"{reste.Raison} · clé de registre, sauvegardée en .reg avant suppression";

    public bool EstCoche
    {
        get => _estCoche;
        set => Changer(ref _estCoche, value);
    }
}

public sealed class ProgrammesVM : Section
{
    private readonly InventaireProgrammes _inventaire = new(SourcesProgrammes.Systeme());
    private ProgrammeVM? _selection;
    private string _filtre = "";
    private string _resume = "";
    private string _messageRestes = "";
    private bool _occupe;
    private ProgrammeInstalle? _programmeRestes;

    public override string Titre => "Programmes";
    public override string Icone => "";

    public ObservableCollection<ProgrammeVM> Programmes { get; } = [];
    public ICollectionView VueProgrammes { get; }
    public ObservableCollection<ResteVM> Restes { get; } = [];

    /// <summary>Onglet des applications du Microsoft Store, chargé à la première visite de la page.</summary>
    public StoreVM Store { get; } = new();

    public ICommand ActualiserCommande { get; }
    public ICommand DesinstallerCommande { get; }
    public ICommand ChercherRestesCommande { get; }
    public ICommand SupprimerRestesCommande { get; }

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
            if (Changer(ref _filtre, value))
                VueProgrammes.Refresh();
        }
    }

    public string Resume
    {
        get => _resume;
        private set => Changer(ref _resume, value);
    }

    public string MessageRestes
    {
        get => _messageRestes;
        private set => Changer(ref _messageRestes, value);
    }

    public bool Occupe
    {
        get => _occupe;
        private set => Changer(ref _occupe, value);
    }

    public ProgrammesVM()
    {
        VueProgrammes = CollectionViewSource.GetDefaultView(Programmes);
        VueProgrammes.Filter = o => o is ProgrammeVM p && (_filtre.Length == 0
            || p.Nom.Contains(_filtre, StringComparison.CurrentCultureIgnoreCase)
            || p.Editeur.Contains(_filtre, StringComparison.CurrentCultureIgnoreCase));
        ActualiserCommande = new CommandeAsynchrone(ChargerAsync, () => !Occupe);
        DesinstallerCommande = new CommandeAsynchrone(DesinstallerAsync, () => !Occupe && Selection is { Programme.DesinstallateurPresent: true });
        ChercherRestesCommande = new CommandeAsynchrone(() => ChercherRestesAsync(Selection!.Programme),
            () => !Occupe && Selection is { Programme.DesinstallateurPresent: false });
        SupprimerRestesCommande = new CommandeAsynchrone(SupprimerRestesAsync, () => !Occupe && Restes.Any(r => r.EstCoche));
        _ = ChargerAsync();
    }

    public override void Activer() => Store.ChargerUneFois();

    private async Task ChargerAsync()
    {
        Occupe = true;
        try
        {
            var liste = await Task.Run(_inventaire.Lister);
            Programmes.Clear();
            foreach (var p in liste)
                Programmes.Add(new ProgrammeVM(p));
            long total = liste.Sum(p => p.Taille ?? 0);
            Resume = $"{liste.Count} programmes installés, {FormatTaille.Texte(total)} déclarés.";
        }
        finally { Occupe = false; }
    }

    private async Task DesinstallerAsync()
    {
        var programme = Selection!.Programme;
        if (MessageBox.Show($"Lancer la désinstallation de « {programme.Nom} » ?\n\nSon propre désinstallateur va s'ouvrir. "
                + "Une fois terminé, Hygie cherchera les restes et te les montrera avant toute suppression.",
                "Programmes", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;

        Occupe = true;
        try
        {
            Resume = $"Désinstallation de {programme.Nom} en cours…";
            await InventaireProgrammes.DesinstallerAsync(programme);
            // Certains désinstallateurs rendent la main avant d'avoir fini : on laisse le temps de conclure.
            for (int i = 0; i < 10 && _inventaire.Lister().Any(p => RechercheRestes.MemeEntree(p, programme) && p.DesinstallateurPresent); i++)
                await Task.Delay(1000);
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            MessageBox.Show($"Le désinstallateur n'a pas pu être lancé.\n\n{e.Message}", "Programmes", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        finally { Occupe = false; }

        await ChargerAsync();
        if (Programmes.Any(p => RechercheRestes.MemeEntree(p.Programme, programme) && p.Programme.DesinstallateurPresent))
        {
            Resume = $"« {programme.Nom} » est toujours installé (désinstallation annulée ou encore en cours). Actualise quand elle sera finie.";
            return;
        }
        await ChercherRestesAsync(programme);
    }

    private async Task ChercherRestesAsync(ProgrammeInstalle programme)
    {
        Occupe = true;
        Restes.Clear();
        try
        {
            var recherche = new RechercheRestes(_inventaire, RechercheRestes.BasesSysteme());
            var restes = await Task.Run(() => recherche.Chercher(programme));
            foreach (var r in restes)
                Restes.Add(new ResteVM(r));
            _programmeRestes = programme;
            MessageRestes = restes.Count == 0
                ? $"Aucun reste trouvé pour « {programme.Nom} »."
                : $"Restes de « {programme.Nom} » : vérifie la liste, décoche ce que tu veux garder.";
        }
        catch (InvalidOperationException e)
        {
            MessageRestes = e.Message;
        }
        finally { Occupe = false; }
    }

    private async Task SupprimerRestesAsync()
    {
        var choisis = Restes.Where(r => r.EstCoche).Select(r => r.Reste).ToList();
        if (MessageBox.Show($"Retirer {choisis.Count} reste(s) de « {_programmeRestes?.Nom} » ?\n\n"
                + "Les dossiers partent à la Corbeille ; les clés de registre sont sauvegardées en .reg avant suppression.",
                "Programmes", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
            return;
        Occupe = true;
        try
        {
            var (retires, _) = await Task.Run(() => RechercheRestes.Supprimer(choisis));
            Restes.Clear();
            MessageRestes = $"{retires} reste(s) retiré(s). Les sauvegardes sont dans {Sauvegardes.Dossier}.";
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            MessageRestes = $"Suppression incomplète : {e.Message} (les clés de la machine exigent les droits administrateur).";
        }
        finally { Occupe = false; }
        await ChargerAsync();
    }
}
