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

/// <param name="avant">La même ligne avant « Actualiser » : ce qu'on savait reste affiché le temps de le relire.</param>
public sealed class ProgrammeVM(ProgrammeInstalle programme, ProgrammeVM? avant = null) : ObservableObject
{
    private long? _taille = programme.Taille ?? avant?._taille;
    private DateTime? _ouverture = avant?._ouverture;
    private Avis _avis = avant?._avis ?? Avis.Aucun;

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
    public string Editeur => programme.Editeur ?? "";
    public string Version => programme.Version ?? "";
    public DateTime? Date => programme.DateInstallation;
    public long TailleOctets => _taille ?? 0;
    public string Taille => _taille is { } t ? FormatTaille.Texte(t) : "";
    public string Portee => programme.Portee == PorteeInstallation.Utilisateur ? "Toi" : "Tous";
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
    private bool _seulementSuggeres;
    private string _resume = "";
    private string _messageRestes = "";
    private bool _occupe;
    private ProgrammeInstalle? _programmeRestes;

    public override string Titre => "Programmes";
    public override string Icone => "";
    public override ICommand Rafraichir => Onglet == 0 ? ActualiserCommande : Store.ActualiserCommande;
    public override IReadOnlyList<string> Onglets { get; } = ["Programmes", "Microsoft Store"];

    public ObservableCollection<ProgrammeVM> Programmes { get; } = [];
    public ICollectionView VueProgrammes { get; }
    public ObservableCollection<ResteVM> Restes { get; } = [];

    /// <summary>Onglet des applications du Microsoft Store, chargé à la première visite de la page.</summary>
    public StoreVM Store { get; } = new();

    public ICommand ActualiserCommande { get; }
    public ICommand DesinstallerCommande { get; }
    public ICommand ChercherRestesCommande { get; }
    public ICommand SupprimerRestesCommande { get; }
    public ICommand GarderCommande { get; }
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
            if (Changer(ref _filtre, value))
                VueProgrammes.Refresh();
        }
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
        DesinstallerCommande = new CommandeAsynchrone(DesinstallerAsync, () => !Occupe && Selection is { Programme.DesinstallateurPresent: true });
        ChercherRestesCommande = new CommandeAsynchrone(() => ChercherRestesAsync(Selection!.Programme),
            () => !Occupe && Selection is { Programme.DesinstallateurPresent: false });
        SupprimerRestesCommande = new CommandeAsynchrone(SupprimerRestesAsync, () => !Occupe && Restes.Any(r => r.EstCoche));
        GarderCommande = new Commande(Garder, () => Selection is { } p && EstSuggere(p));
        OuvrirDossierCommande = new Commande(() => Lancement.Ouvrir(Dossier(Selection)!), () => Dossier(Selection) is not null);
        CopierNomCommande = new Commande(() => PressePapiers.Copier($"{Selection!.Nom} {Selection.Version}".Trim()), () => Selection is not null);
        ExporterCommande = new Commande(Exporter, () => Programmes.Count > 0);
        _ = ChargerAsync();
    }

    private static string? Dossier(ProgrammeVM? p) => p?.Programme.DossierInstallation is { Length: > 0 } d && Directory.Exists(d) ? d : null;

    /// <summary>Montre ce programme, quel que soit le filtre ou l'onglet laissé en place.</summary>
    public void Montrer(string nom)
    {
        Onglet = 0;
        SeulementSuggeres = false;
        Filtre = nom;
        Selection = VueProgrammes.Cast<ProgrammeVM>().FirstOrDefault();
    }

    /// <summary>La liste telle qu'elle est affichée, filtre et tri compris, dans un fichier pour tableur.</summary>
    private void Exporter()
    {
        var dialogue = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Enregistrer la liste des programmes", Filter = "Tableau (*.csv)|*.csv", FileName = $"programmes-{DateTime.Now:yyyy-MM-dd}.csv",
        };
        if (dialogue.ShowDialog() != true)
            return;
        var lignes = VueProgrammes.Cast<ProgrammeVM>().ToList();
        try
        {
            ExportCsv.Ecrire(dialogue.FileName, ["Nom", "Éditeur", "Version", "Installé le", "Taille", "Ouvert le", "Suggestion"],
                lignes.Select(p => (IReadOnlyList<string>)[p.Nom, p.Editeur, p.Version, $"{p.Date:dd/MM/yyyy}", p.Taille, $"{p.Ouverture:dd/MM/yyyy}", p.Avis.Titre]));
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

    public override void Activer() => Store.ChargerUneFois();

    private async Task ChargerAsync()
    {
        Occupe = true;
        try
        {
            var liste = await Task.Run(_inventaire.Lister);
            var avant = Programmes.ToList();
            var choisi = Selection?.Programme;
            Programmes.Clear();
            foreach (var p in liste)
                Programmes.Add(new ProgrammeVM(p, avant.Find(a => RechercheRestes.MemeEntree(a.Programme, p))));
            Selection = choisi is null ? null : Programmes.FirstOrDefault(p => RechercheRestes.MemeEntree(p.Programme, choisi));
            Resume = $"{Mots.Nombre(liste.Count, "programme installé")}.";
            _ = CompleterAsync(Programmes.ToList());
        }
        finally { Occupe = false; }
    }

    /// <summary>Dernières ouvertures et tailles, sans retenir la liste : peser les dossiers muets prend quelques secondes.</summary>
    private async Task CompleterAsync(List<ProgrammeVM> lignes)
    {
        try
        {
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
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException
            or System.Runtime.InteropServices.COMException or InvalidOperationException or Win32Exception)
        {
            Resume = $"{Mots.Nombre(lignes.Count, "programme installé")}. Dernières ouvertures illisibles : {e.Message.Trim()}";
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
            for (int i = 0; i < 10 && await Task.Run(() => _inventaire.Lister().Any(p => RechercheRestes.MemeEntree(p, programme) && p.DesinstallateurPresent)); i++)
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
        if (MessageBox.Show($"Retirer {Mots.Nombre(choisis.Count, "reste")} de « {_programmeRestes?.Nom} » ?\n\n"
                + "Les dossiers partent à la Corbeille ; les clés de registre sont sauvegardées en .reg avant suppression.",
                "Programmes", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
            return;
        Occupe = true;
        try
        {
            var (retires, _) = await Task.Run(() => RechercheRestes.Supprimer(choisis));
            Restes.Clear();
            MessageRestes = $"{Mots.Nombre(retires, "reste retiré")}. Les sauvegardes sont dans {Sauvegardes.Dossier}.";
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            MessageRestes = $"Suppression incomplète : {e.Message} (les clés de la machine exigent les droits administrateur).";
        }
        finally { Occupe = false; }
        await ChargerAsync();
    }
}
