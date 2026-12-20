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

/// <summary>Un périphérique en erreur, et le catalogue de Microsoft cherché sur son identifiant.</summary>
public sealed class PanneVM(PeripheriqueEnPanne panne)
{
    public string Nom => panne.Nom;
    public string Probleme => panne.Probleme;
    public bool ACatalogue => panne.Catalogue is not null;
    public ICommand OuvrirCatalogueCommande { get; } = new Commande(() => Lancement.Ouvrir(panne.Catalogue!), () => panne.Catalogue is not null);
}

public sealed class PiloteMaterielVM : ObservableObject
{
    private string _derniere = "";
    private string _derniereDetail = "Clique « Chercher les dernières versions ».";
    private bool _enRetard;
    private bool _peutInstaller;
    private string? _page;

    /// <param name="installer">Installe la version du catalogue ; null pour une ligne qui ne s'installe pas.</param>
    public PiloteMaterielVM(PiloteMateriel pilote, Func<PiloteMaterielVM, Task>? installer = null, Func<bool>? libre = null)
    {
        Pilote = pilote;
        _page = pilote.Page?.Adresse;
        OuvrirPageCommande = new Commande(() => Lancement.Ouvrir(_page!), () => _page is not null);
        OuvrirCatalogueCommande = new Commande(() => Lancement.Ouvrir(Pilote.Catalogue!), () => Pilote.Catalogue is not null);
        InstallerCommande = new CommandeAsynchrone(() => installer!(this), () => installer is not null && PeutInstaller && (libre?.Invoke() ?? true));
    }

    public ICommand InstallerCommande { get; }

    /// <summary>La dernière version trouvée, quand elle l'a été.</summary>
    public VersionConnue? Connue { get; private set; }

    /// <summary>Le catalogue de Microsoft a une version plus récente, et Hygie sait la prendre.</summary>
    public bool PeutInstaller
    {
        get => _peutInstaller;
        private set
        {
            if (Changer(ref _peutInstaller, value))
                Signaler(nameof(MontrerCatalogue));
        }
    }

    /// <summary>Le lien vers le catalogue, sauf quand « Installer » y prend déjà le pilote.</summary>
    public bool MontrerCatalogue => ACatalogue && !PeutInstaller;

    /// <summary>Ce que l'installation a donné.</summary>
    public void Installation(InstallationPilote resultat)
    {
        DerniereDetail = resultat.Message;
        if (!resultat.Reussie)
            return;
        Derniere = resultat.Redemarrage ? "Installée : redémarre" : "Installée";
        EnRetard = false;
        PeutInstaller = false;
    }

    public PiloteMateriel Pilote { get; private set; }

    /// <summary>Après une installation, la version affichée et le conseil suivent ce que Windows utilise vraiment.</summary>
    public void Relire(PiloteMateriel lu)
    {
        Pilote = lu;
        Montrer(Connue?.Face(lu));
        Signaler("");
    }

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
    public string Installee => Pilote.Version.Length == 0 ? "Aucun pilote" : Pilote.VersionCommerciale ?? Pilote.Version;
    public string InstalleeDetail => Pilote.Version.Length == 0 ? "Windows signale ce matériel sans pilote."
        : Pilote.VersionCommerciale is { } c ? $"{c}, pilote {Pilote.Version}" : $"Pilote {Pilote.Version}";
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
        Connue = connue;
        PeutInstaller = connue is { PlusRecente: true, IdCatalogue: not null };
        if (connue is null)
        {
            Derniere = "Voir la page";
            DerniereDetail = Pilote.Catalogue is null
                ? "Aucune source lisible par un programme : la page du fabricant donne la dernière version."
                : "Le catalogue de Microsoft ne diffuse pas ce pilote : la page du fabricant donne la dernière version.";
            return;
        }
        var date = connue.Date is { } d ? $" du {d:dd/MM/yyyy}" : "";
        var installee = Pilote.VersionComparable;
        Derniere = connue.PlusRecente ? connue.Version : connue.Version == installee ? "À jour" : "Tu as plus récent";
        DerniereDetail = connue.PlusRecente ? $"Version {connue.Version}{date}, plus récente que la tienne, d'après {connue.Source}."
                + (PeutInstaller ? " « Installer » la prend dans le catalogue." : "")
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
    private bool _installeMateriel;
    private bool _occupe;
    // Windows Update met longtemps à répondre, et un pilote ne sort pas toutes les heures.
    private readonly Fraicheur _lecture = new(TimeSpan.FromHours(6));

    public bool EstAdmin { get; } = Privileges.EstAdministrateur();
    public ObservableCollection<PiloteVM> Pilotes { get; } = [];
    public ObservableCollection<PiloteMaterielVM> Materiel { get; } = [];
    public ObservableCollection<PanneVM> Pannes { get; } = [];
    public bool APannes => Pannes.Count > 0;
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
        ChercherVersionsCommande = new CommandeAsynchrone(ChercherVersionsAsync, () => !_chercheVersions && !_installeMateriel && Materiel.Count > 0);
    }

    public async void ChargerSiPerime()
    {
        if (_occupe || _chercheVersions || _installeMateriel || !_lecture.Reprendre())
            return;
        try
        {
            if (Demonstration.Active)
                MontrerMateriel(Demonstration.PilotesMateriel(), Demonstration.Pannes());
            else
            {
                var (liste, pannes) = await Task.Run(() => (PilotesMateriel.Lire(), PilotesMateriel.EnPanne()));
                MontrerMateriel(liste, pannes);
            }
        }
        catch (Exception e) when (e is System.Management.ManagementException or COMException)
        {
            ResumeMateriel = $"Windows n'a pas donné la liste des pilotes : {e.Message.Trim()}";
        }
        CommandManager.InvalidateRequerySuggested();
        await ChercherAsync();
    }

    /// <param name="pannes">Les périphériques en erreur : ceux sans pilote rejoignent aussi la liste, le catalogue en a souvent un.</param>
    public void MontrerMateriel(IEnumerable<PiloteMateriel> pilotes, IEnumerable<PeripheriqueEnPanne>? pannes = null)
    {
        var enPanne = pannes?.ToList() ?? [];
        Materiel.Clear();
        foreach (var p in pilotes.Concat(enPanne.Where(x => x.SansPilote).Select(PilotesMateriel.SansPilote)))
            Materiel.Add(new PiloteMaterielVM(p, InstallerMaterielAsync, () => !_installeMateriel && !_chercheVersions));
        Pannes.Clear();
        foreach (var p in enPanne)
            Pannes.Add(new PanneVM(p));
        Signaler(nameof(APannes));
        var fabricants = Materiel.Count(m => m.Pilote.Version.Length > 0);
        var sans = Materiel.Count - fabricants;
        ResumeMateriel = Materiel.Count == 0
                ? "Tout ton matériel utilise des pilotes de Windows : Windows Update s'en occupe."
                : (fabricants == 0 ? "" : $"{Mots.Nombre(fabricants, "pilote")} de ton matériel ne vien{(fabricants > 1 ? "nen" : "")}t pas de Windows. ")
                  + (sans == 0 ? "" : $"{Mots.Nombre(sans, "matériel")} n'{(sans > 1 ? "ont" : "a")} aucun pilote. ")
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
            // Un pilote a pu changer depuis l'ouverture de la page, ici ou ailleurs.
            if (!Demonstration.Active)
            {
                ResumeMateriel = "Lecture des pilotes…";
                try
                {
                    var (liste, pannes) = await Task.Run(() => (PilotesMateriel.Lire(), PilotesMateriel.EnPanne()));
                    MontrerMateriel(liste, pannes);
                }
                catch (Exception e) when (e is System.Management.ManagementException or COMException) { Suivi.NoterErreur("pilotes", e); }
            }
            using var client = PilotesMateriel.Client();
            int build = Environment.OSVersion.Version.Build;
            bool windows11 = build >= 22000;
            int faites = 0, retards = 0;
            foreach (var p in Materiel)
            {
                ResumeMateriel = $"Recherche : {p.Materiel} ({++faites} sur {Materiel.Count})…";
                var connue = await PilotesMateriel.ChercherAsync(p.Pilote, client, windows11, build: build);
                p.Montrer(connue);
                retards += connue?.PlusRecente == true ? 1 : 0;
            }
            ResumeMateriel = retards == 0
                ? "Aucune version plus récente dans le catalogue de Microsoft ni chez NVIDIA. Les pages d'AMD et d'Intel en ont parfois une : ouvre-les pour comparer."
                : $"{Mots.Nombre(retards, "pilote")} {(retards > 1 ? "ont" : "a")} une version plus récente. « Installer » prend celle du catalogue de Microsoft ; "
                  + "sinon, la page du fabricant.";
        }
        finally
        {
            _chercheVersions = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>
    /// Installe la version du catalogue de Microsoft Update : point de restauration, téléchargement depuis Windows
    /// Update, contrôle de l'empreinte, puis Windows installe s'il juge le pilote valable pour ce matériel.
    /// </summary>
    private async Task InstallerMaterielAsync(PiloteMaterielVM pilote)
    {
        if (pilote.Connue is not { IdCatalogue: { } id } connue)
            return;
        if (!EstAdmin)
        {
            ResumeMateriel = "Installer un pilote demande les droits d'administrateur : « Relancer en administrateur », plus bas, puis « Chercher les dernières versions ».";
            return;
        }
        var taille = connue.Taille is { } t ? $" ({FormatTaille.Texte(t)})" : "";
        if (MessageBox.Show($"Installer la version {connue.Version}{taille} de « {pilote.Materiel} » depuis le catalogue de Microsoft Update ?\n\n"
                + "Le fichier vient des serveurs de Windows Update. Hygie vérifie qu'il est bien celui que le catalogue annonce ; Windows contrôle ensuite sa signature "
                + "et ne l'installe que s'il convient à ce matériel. Un point de restauration est créé d'abord. L'écran, le son ou le réseau peuvent se couper un instant.",
                "Pilotes", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
            return;
        _installeMateriel = true;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            ResumeMateriel = "Création d'un point de restauration…";
            if (await Task.Run(() => PointDeRestauration.Assurer("Hygie : avant l'installation d'un pilote")) is { } raison
                && MessageBox.Show($"Pas de point de restauration : {raison}\n\nInstaller quand même ? En cas de souci, le Gestionnaire de périphériques permet de revenir au pilote précédent.",
                    "Pilotes", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                ResumeMateriel = "Rien n'a été installé.";
                return;
            }
            using var client = PilotesMateriel.Client();
            client.Timeout = TimeSpan.FromMinutes(30);
            var avance = new Progress<string>(etape => ResumeMateriel = $"{pilote.Materiel} : {etape}");
            var resultat = await InstallationCatalogue.InstallerAsync(id, connue.Taille, client, avance);
            var lu = await RelireAsync(pilote.Pilote);
            resultat = InstallationCatalogue.Constater(resultat, connue.Version, pilote.Pilote.VersionComparable, lu?.VersionComparable);
            if (lu is not null)
                pilote.Relire(lu);
            pilote.Installation(resultat);
            ResumeMateriel = $"{pilote.Materiel} : {resultat.Message}";
            Suivi.Noter("pilotes du catalogue", $"{pilote.Materiel} {connue.Version} : {resultat.Message}");
        }
        finally
        {
            _installeMateriel = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private static async Task<PiloteMateriel?> RelireAsync(PiloteMateriel pilote)
    {
        try { return pilote.Retrouver(await Task.Run(PilotesMateriel.Lire)); }
        catch (Exception e) when (e is System.Management.ManagementException or COMException) { Suivi.NoterErreur("pilotes", e); return null; }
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
