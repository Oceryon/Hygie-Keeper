using System.Collections.ObjectModel;
using System.IO;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Suggestions;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed class ProgrammeVM(ProgrammeInstalle programme) : ObservableObject
{
    private long? _taille = programme.Taille;
    private DateTime? _ouverture;

    public DateTime? Ouverture
    {
        get => _ouverture;
        private set => Changer(ref _ouverture, value);
    }

    public void Completer(UsageProgramme usage)
    {
        Ouverture = usage.Ouverture;
        _taille = usage.Taille;
        Signaler(nameof(Taille));
        Signaler(nameof(TailleOctets));
    }

    public ProgrammeInstalle Programme => programme;
    public string Nom => programme.Nom;
    public string Editeur => programme.Editeur ?? "";
    public string Version => programme.Version ?? "";
    public DateTime? Date => programme.DateInstallation;
    public long TailleOctets => _taille ?? 0;
    public string Taille => _taille is { } t ? FormatTaille.Texte(t) : "";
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
        set => Cocher(ref _estCoche, value);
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
            Resume = $"{liste.Count} programmes installés.";
            _ = CompleterAsync(Programmes.ToList());
        }
        finally { Occupe = false; }
    }

    /// <summary>Dernières ouvertures et tailles, sans retenir la liste : peser les dossiers muets prend quelques secondes.</summary>
    private async Task CompleterAsync(List<ProgrammeVM> lignes)
    {
        try
        {
            var usages = await Task.Run(() => DernierUsage.Lire(lignes.Select(l => l.Programme).ToList(), Microsoft.Win32.Registry.CurrentUser, CancellationToken.None).ToList());
            foreach (var (ligne, usage) in lignes.Zip(usages))
                ligne.Completer(usage.Usage);
            // La liste a pu être relue entre-temps : son total viendra de l'autre passage.
            if (lignes.Count > 0 && ReferenceEquals(Programmes.FirstOrDefault(), lignes[0]) && !Occupe)
                Resume = $"{lignes.Count} programmes installés, {FormatTaille.Texte(lignes.Sum(l => l.TailleOctets))}.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Resume = $"{lignes.Count} programmes installés. Dernières ouvertures illisibles : {e.Message.Trim()}";
        }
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
