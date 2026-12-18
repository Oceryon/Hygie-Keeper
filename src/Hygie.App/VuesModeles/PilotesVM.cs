using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using Hygie.Coeur.Pilotes;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed class PiloteVM(PilotePropose pilote) : ObservableObject
{
    private bool _estCoche;
    private string _etat = pilote.EstMicroprogramme ? "Microprogramme : à mettre à jour chez le fabricant" : "";

    public PilotePropose Pilote => pilote;
    public string Titre => pilote.Titre;
    public string Modele => pilote.Modele;
    public DateTime? Date => pilote.Date;
    public string Taille => FormatTaille.Texte(pilote.Taille);
    public long TailleOctets => pilote.Taille;
    public bool Selectionnable => !pilote.EstMicroprogramme;

    public bool EstCoche
    {
        get => _estCoche;
        set => Cocher(ref _estCoche, value && Selectionnable);
    }

    public string Etat
    {
        get => _etat;
        set => Changer(ref _etat, value);
    }
}

public sealed class PiloteMaterielVM : ObservableObject
{
    private string _derniere = "";
    private string _derniereDetail = "Clique « Chercher les dernières versions ».";
    private bool _enRetard;
    private string? _page;

    public PiloteMaterielVM(PiloteMateriel pilote)
    {
        Pilote = pilote;
        _page = pilote.Page?.Adresse;
        OuvrirPageCommande = new Commande(() => Lancement.Ouvrir(_page!), () => _page is not null);
        OuvrirCatalogueCommande = new Commande(() => Lancement.Ouvrir(Pilote.Catalogue!), () => Pilote.Catalogue is not null);
    }

    public PiloteMateriel Pilote { get; }
    public string Materiel => Pilote.Materiel;
    public string Famille => Pilote.Famille switch
    {
        FamillePilote.Graphique => "Carte graphique",
        FamillePilote.Chipset => "Chipset",
        FamillePilote.Son => "Son",
        FamillePilote.Reseau => "Réseau",
        FamillePilote.WiFi => "Wi-Fi",
        FamillePilote.Bluetooth => "Bluetooth",
        FamillePilote.Stockage => "Stockage",
        _ => "Autre",
    };
    public string Installee => Pilote.VersionCommerciale ?? Pilote.Version;
    public string InstalleeDetail => Pilote.VersionCommerciale is { } c ? $"{c}, pilote {Pilote.Version}" : $"Pilote {Pilote.Version}";
    public DateTime? Date => Pilote.Date;
    public string TextePage => Pilote.Page?.Nom ?? "";
    public bool APage => Pilote.Page is not null;
    public bool ACatalogue => Pilote.Catalogue is not null;
    public ICommand OuvrirPageCommande { get; }
    public ICommand OuvrirCatalogueCommande { get; }

    public string Derniere
    {
        get => _derniere;
        private set => Changer(ref _derniere, value);
    }

    public string DerniereDetail
    {
        get => _derniereDetail;
        private set => Changer(ref _derniereDetail, value);
    }

    public bool EnRetard
    {
        get => _enRetard;
        private set => Changer(ref _enRetard, value);
    }

    public void Montrer(VersionConnue? connue)
    {
        if (connue is null)
        {
            Derniere = "Voir la page";
            DerniereDetail = Pilote.Catalogue is null
                ? "Aucune source lisible par un programme : la page du fabricant donne la dernière version."
                : "Le catalogue de Microsoft ne diffuse pas ce pilote : la page du fabricant donne la dernière version.";
            return;
        }
        var date = connue.Date is { } d ? $" du {d:dd/MM/yyyy}" : "";
        var installee = Pilote.EstNvidia ? PilotesMateriel.VersionNvidia(Pilote.Version) : Pilote.Version;
        Derniere = connue.PlusRecente ? connue.Version : connue.Version == installee ? "À jour" : "Tu as plus récent";
        DerniereDetail = connue.PlusRecente ? $"Version {connue.Version}{date}, plus récente que la tienne, d'après {connue.Source}."
            : connue.Version == installee ? $"Même version que {connue.Source}. Le site du fabricant en a parfois une plus récente."
            : $"{connue.Source} n'a que la {connue.Version}{date}, plus ancienne que la tienne.";
        EnRetard = connue.PlusRecente;
        if (connue.Page is not null && Pilote.EstNvidia)
            _page = connue.Page;
    }
}

public sealed class PilotesVM : ObservableObject
{
    private string _resume = "Windows Update n'a pas encore été interrogé.";
    private string _resumeMateriel = "Lecture des pilotes…";
    private bool _chercheVersions;
    private bool _occupe;
    private bool _charge;

    public bool EstAdmin { get; } = Privileges.EstAdministrateur();
    public ObservableCollection<PiloteVM> Pilotes { get; } = [];
    public ObservableCollection<PiloteMaterielVM> Materiel { get; } = [];
    public ICommand ChercherCommande { get; }
    public ICommand InstallerCommande { get; }
    public ICommand RelancerEnAdminCommande { get; }
    public ICommand ChercherVersionsCommande { get; }

    public string ResumeMateriel
    {
        get => _resumeMateriel;
        private set => Changer(ref _resumeMateriel, value);
    }

    public string Resume
    {
        get => _resume;
        private set => Changer(ref _resume, value);
    }

    public PilotesVM()
    {
        ChercherCommande = new CommandeAsynchrone(ChercherAsync, () => !_occupe);
        InstallerCommande = new CommandeAsynchrone(InstallerAsync, () => !_occupe && EstAdmin && Pilotes.Any(p => p.EstCoche));
        RelancerEnAdminCommande = new Commande(Elevation.Relancer, () => !EstAdmin);
        ChercherVersionsCommande = new CommandeAsynchrone(ChercherVersionsAsync, () => !_chercheVersions && Materiel.Count > 0);
    }

    public async void ChargerUneFois()
    {
        if (_charge)
            return;
        _charge = true;
        try
        {
            MontrerMateriel(Demonstration.Active ? Demonstration.PilotesMateriel() : await Task.Run(PilotesMateriel.Lire));
        }
        catch (Exception e) when (e is System.Management.ManagementException or COMException)
        {
            ResumeMateriel = $"Windows n'a pas donné la liste des pilotes : {e.Message.Trim()}";
        }
        CommandManager.InvalidateRequerySuggested();
        await ChercherAsync();
    }

    public void MontrerMateriel(IEnumerable<PiloteMateriel> pilotes)
    {
        Materiel.Clear();
        foreach (var p in pilotes)
            Materiel.Add(new PiloteMaterielVM(p));
        ResumeMateriel = Materiel.Count == 0
                ? "Tout ton matériel utilise des pilotes de Windows : Windows Update s'en occupe."
                : $"{Mots.Nombre(Materiel.Count, "pilote")} de ton matériel ne vien{(Materiel.Count > 1 ? "nen" : "")}t pas de Windows. "
                  + "« Chercher les dernières versions » demande au catalogue de Microsoft Update (l'identifiant de chaque matériel, comme Windows Update) "
                  + "et à NVIDIA (le nom de la carte). AMD, Intel et les fabricants de cartes mères refusent qu'un programme lise leur site : "
                  + "leur page s'ouvre d'un clic, et une version plus récente que celle du catalogue y est souvent.";
    }

    private async Task ChercherAsync()
    {
        _occupe = true;
        Resume = "Windows Update cherche des pilotes…";
        try
        {
            var liste = await Task.Run(PilotesWindowsUpdate.Lister);
            Pilotes.Clear();
            foreach (var p in liste)
                Pilotes.Add(new PiloteVM(p));
            Resume = liste.Count == 0
                ? "Windows Update ne propose aucun pilote."
                : $"{Mots.Nombre(liste.Count, "pilote proposé")} par Windows Update. Un pilote qui marche n'a pas besoin d'être remplacé : coche ceux d'un matériel qui pose problème.";
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            Resume = $"Windows Update n'a pas répondu : {e.Message.Trim()}";
        }
        finally
        {
            _occupe = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private async Task ChercherVersionsAsync()
    {
        _chercheVersions = true;
        try
        {
            using var client = PilotesMateriel.Client();
            bool windows11 = Environment.OSVersion.Version.Build >= 22000;
            int faites = 0, retards = 0;
            foreach (var p in Materiel)
            {
                ResumeMateriel = $"Recherche : {p.Materiel} ({++faites} sur {Materiel.Count})…";
                var connue = await PilotesMateriel.ChercherAsync(p.Pilote, client, windows11);
                p.Montrer(connue);
                retards += connue?.PlusRecente == true ? 1 : 0;
            }
            ResumeMateriel = retards == 0
                ? "Aucune version plus récente dans le catalogue de Microsoft ni chez NVIDIA. Les pages d'AMD et d'Intel en ont parfois une : ouvre-les pour comparer."
                : $"{Mots.Nombre(retards, "pilote")} {(retards > 1 ? "ont" : "a")} une version plus récente. Prends-la sur la page du fabricant, ou dans le catalogue de Microsoft "
                  + "(fichier .cab : clic droit sur le .inf extrait, « Installer »).";
        }
        finally
        {
            _chercheVersions = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private async Task InstallerAsync()
    {
        var choisis = Pilotes.Where(p => p.EstCoche).ToList();
        if (MessageBox.Show($"Installer {Mots.Nombre(choisis.Count, "pilote")} depuis Windows Update ?\n\n" + string.Join("\n", choisis.Select(p => "• " + p.Titre))
                + "\n\nUn point de restauration est créé d'abord. Installer vaut acceptation des conditions du fabricant, quand il y en a. "
                + "L'écran, le son ou le réseau peuvent se couper un instant.",
                "Pilotes", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
            return;
        _occupe = true;
        try
        {
            Resume = "Création d'un point de restauration…";
            if (await Task.Run(() => PointDeRestauration.Assurer("Hygie : avant l'installation de pilotes")) is { } raison
                && MessageBox.Show($"Pas de point de restauration : {raison}\n\nInstaller quand même ? En cas de souci, le Gestionnaire de périphériques permet de revenir au pilote précédent.",
                    "Pilotes", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                Resume = "Rien n'a été installé.";
                return;
            }
            var progression = new Progress<string>(t => Resume = t);
            var ids = choisis.Select(p => p.Pilote.Id).ToList();
            var bilan = await Task.Run(() => PilotesWindowsUpdate.Installer(ids, progression));
            foreach (var r in bilan.Resultats)
                foreach (var p in choisis.Where(p => p.Pilote.Id == r.Id))
                {
                    p.Etat = r.Message;
                    p.EstCoche = false;
                }
            Resume = $"{Mots.Nombre(bilan.Resultats.Count(r => r.Reussi), "pilote installé")} sur {choisis.Count}."
                + (bilan.RedemarrageNecessaire ? " Redémarre Windows pour terminer." : "");
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            Resume = $"Installation interrompue : {e.Message.Trim()}";
        }
        finally { _occupe = false; }
    }
}
