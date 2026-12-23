using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using Hygie.Coeur.Entretien;
using Hygie.Coeur.Reseau;
using Hygie.Coeur.Supervision;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

// --- Windows Update ---

public sealed class LigneMiseAJourVM(MiseAJourWindows m)
{
    /// <summary>Ce que disent les lecteurs d'écran.</summary>
    public override string ToString() => $"{Titre}, {Issue}";

    public string Titre => m.Titre;
    public DateTime Date => m.Date;
    public string Issue => m.Issue switch
    {
        IssueMiseAJour.Reussie => "Installée",
        IssueMiseAJour.ReussieAvecErreurs => "Installée, avec des erreurs",
        IssueMiseAJour.Echouee => "Échec",
        IssueMiseAJour.Annulee => "Annulée",
        _ => "En cours",
    };
    public bool Echec => m.Issue == IssueMiseAJour.Echouee;
    public string Explication => m.Issue == IssueMiseAJour.Echouee ? WindowsUpdate.Explication(m.Code) : "";
}

/// <summary>Windows Update : ce qui échoue encore, ce qui attend, et l'historique.</summary>
public sealed class WindowsUpdateVM : ObservableObject
{
    private string _resume = "Lecture de l'historique de Windows Update…";
    private string _reparation = "";
    private bool _aReinstaller;
    private string _attente = "Clique « Chercher ce qui attend » : Windows Update peut mettre une minute à répondre.";
    private bool _occupe;
    private readonly Fraicheur _lecture = new();

    public ObservableCollection<EchecWindowsUpdate> Echecs { get; } = [];
    public ObservableCollection<LigneMiseAJourVM> Historique { get; } = [];
    public ObservableCollection<AttenteWindowsUpdate> EnAttente { get; } = [];
    public bool AEchecs => Echecs.Count > 0;
    public ICommand ActualiserCommande { get; }
    public ICommand ChercherAttenteCommande { get; }
    public ICommand OuvrirReglagesCommande { get; } = new Commande(() => Lancement.Ouvrir("ms-settings:windowsupdate"));
    public ICommand RecuperationCommande { get; } = new Commande(() => Lancement.Ouvrir("ms-settings:recovery"));
    public ICommand ReparerCommande { get; }

    public string Resume
    {
        get => _resume;
        private set => Changer(ref _resume, value);
    }

    /// <summary>Où en est la réparation des fichiers de Windows, puis ce qu'elle a donné ; l'historique se relit sans l'effacer.</summary>
    public string Reparation
    {
        get => _reparation;
        private set => Changer(ref _reparation, value);
    }

    /// <summary>La réparation a trouvé des fichiers de Windows perdus : le bouton qui mène à la réinstallation sur place se montre.</summary>
    public bool AReinstaller
    {
        get => _aReinstaller;
        private set => Changer(ref _aReinstaller, value);
    }

    public string Attente
    {
        get => _attente;
        private set => Changer(ref _attente, value);
    }

    public WindowsUpdateVM()
    {
        ActualiserCommande = new CommandeAsynchrone(LireAsync, () => !_occupe);
        ChercherAttenteCommande = new CommandeAsynchrone(ChercherAttenteAsync, () => !_occupe && !Demonstration.Active);
        ReparerCommande = new CommandeAsynchrone(ReparerAsync);
    }

    public void ChargerSiPerime()
    {
        if (_occupe || !_lecture.Reprendre())
            return;
        if (Demonstration.Active)
        {
            var (historique, attente) = Demonstration.WindowsUpdate();
            Montrer(historique, redemarrage: false);
            MontrerAttente(attente);
        }
        else
            _ = LireAsync();
    }

    private async Task LireAsync()
    {
        _occupe = true;
        try
        {
            var (historique, redemarrage, travaille) = await Task.Run(() => (WindowsUpdate.Historique(), WindowsUpdate.RedemarrageAttendu(Registry.LocalMachine), OutilsWindows.DismTravaille()));
            Montrer(historique, redemarrage);
            // Lancée avant une fermeture d'Hygie, une réparation continue sans elle : le dire évite d'en relancer une.
            if (travaille && Reparation.Length == 0)
                Reparation = OutilsWindows.DejaEnCours;
            else if (!travaille && Reparation == OutilsWindows.DejaEnCours)
                Reparation = "";
        }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            Resume = $"Windows Update n'a pas répondu : {e.Message.Trim()}";
        }
        finally
        {
            _occupe = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public void Montrer(IReadOnlyList<MiseAJourWindows> historique, bool redemarrage)
    {
        Echecs.Clear();
        foreach (var e in WindowsUpdate.Echecs(historique, Demonstration.Active ? null : WindowsUpdate.VersionDuPc(Registry.LocalMachine)))
            Echecs.Add(e);
        Historique.Clear();
        foreach (var m in historique.OrderByDescending(m => m.Date).Take(60))
            Historique.Add(new LigneMiseAJourVM(m));
        Signaler(nameof(AEchecs));
        var derniere = historique.Where(m => m.Issue == IssueMiseAJour.Reussie).Select(m => (DateTime?)m.Date).Max();
        Resume = (redemarrage ? "Windows attend un redémarrage pour finir d'installer des mises à jour. " : "")
            + (Echecs.Count == 0 ? "Aucune mise à jour n'échoue en ce moment." : $"{Mots.Nombre(Echecs.Count, "mise à jour échoue", "mises à jour échouent")} encore : voici ce que veut dire leur erreur.")
            + (derniere is { } d ? $" Dernière installation réussie le {d:dd/MM/yyyy}." : "");
    }

    private async Task ChercherAttenteAsync()
    {
        _occupe = true;
        Attente = "Windows Update cherche…";
        try
        {
            MontrerAttente(await Task.Run(WindowsUpdate.EnAttente));
        }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            Attente = $"Windows Update n'a pas répondu : {e.Message.Trim()}";
        }
        finally
        {
            _occupe = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public void MontrerAttente(IReadOnlyList<AttenteWindowsUpdate> attente)
    {
        EnAttente.Clear();
        foreach (var a in attente)
            EnAttente.Add(a);
        Attente = attente.Count == 0 ? "Rien n'attend : Windows est à jour."
            : $"{Mots.Nombre(attente.Count, "mise à jour attend", "mises à jour attendent")}. Windows Update les installe de lui-même ; « Ouvrir Windows Update » pour le faire tout de suite.";
    }

    private async Task ReparerAsync()
    {
        bool admin = Privileges.EstAdministrateur();
        if (MessageBox.Show("Réparer les fichiers de Windows ?\n\nDISM remet d'aplomb les composants de Windows depuis Windows Update, puis le vérificateur de fichiers système répare ce qui en dépend. "
                + "Compte d'une demi-heure à plus de deux heures : Hygie attend la fin, et dit les deux résultats" + (admin ? "." : " ; la fenêtre attend une touche à la fin, pour lire le résultat. Windows demande les droits d'administrateur."),
                "Windows Update", MessageBoxButton.OKCancel, MessageBoxImage.Information) != MessageBoxResult.OK)
            return;
        if (admin)
        {
            AReinstaller = false;
            await TravailLong.ExecuterAsync("Réparation des fichiers de Windows ; tu peux changer de page.", "Réparation interrompue", m => Reparation = m, async avance =>
            {
                var bilan = await OutilsWindows.ReparerWindowsAsync(avance);
                AReinstaller = bilan.AReinstaller;
                return bilan.Texte;
            });
        }
        else if (!OutilsWindows.ReparationDeWindows())
            Reparation = "Élévation refusée : rien n'a été lancé.";
    }
}

// --- Plantages ---

public sealed class GroupePlantagesVM(GroupePlantages g, string avant = "")
{
    /// <summary>Ce que disent les lecteurs d'écran.</summary>
    public override string ToString() => Programme;

    /// <summary>Ce qui a changé sur le PC juste avant le premier ; vide si l'on n'en sait rien.</summary>
    public string Avant => avant;
    public string Programme => g.Programme;
    public string Nature => g.Nature switch
    {
        NaturePlantage.NeRepondPlus => "Se fige",
        NaturePlantage.CoupureBrutale => "Coupure brutale",
        NaturePlantage.EcranBleu => "Écran bleu",
        _ => "Plante",
    };
    public int Nombre => g.Nombre;
    public DateTime Dernier => g.Dernier;
    public string Ou => g.Ou;
    public string Conseil => g.Conseil;
    public string? Chemin => g.Chemin;
    public bool EstWindows => g.EstWindows;

    public string Geste => g.Piste switch
    {
        PistePlantage.Pilotes => "Voir les pilotes",
        PistePlantage.Memoire => "Tester la mémoire",
        PistePlantage.WindowsUpdate => "Réparer Windows",
        PistePlantage.Disques => "Santé des disques",
        PistePlantage.Dossier => "Son dossier",
        _ => "",
    };
    public bool AGeste => Geste.Length > 0;
    public ICommand GesteCommande => _geste ??= new Commande(Agir);
    private ICommand? _geste;

    private void Agir()
    {
        switch (g.Piste)
        {
            case PistePlantage.Pilotes:
                FenetrePrincipaleVM.Courante?.Aller("Mises à jour › Pilotes");
                break;
            case PistePlantage.WindowsUpdate:
                FenetrePrincipaleVM.Courante?.Aller("Mises à jour › Windows Update");
                break;
            case PistePlantage.Disques:
                FenetrePrincipaleVM.Courante?.Aller("Supervision › En direct");
                break;
            case PistePlantage.Memoire:
                if (MessageBox.Show("Tester la mémoire ?\n\nL'outil de Windows propose de redémarrer pour la tester (une dizaine de minutes), puis montre le résultat à l'ouverture de session. Enregistre ton travail avant.",
                        "Plantages", MessageBoxButton.OKCancel, MessageBoxImage.Information) == MessageBoxResult.OK)
                    Lancement.Ouvrir(OutilsWindows.Chemin("mdsched.exe"));
                break;
            case PistePlantage.Dossier when g.Chemin is { } chemin && System.IO.File.Exists(chemin):
                Lancement.Ordinaire(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"/select,\"{chemin}\"");
                break;
        }
    }
}

/// <summary>Les plantages des trente derniers jours, regroupés par programme.</summary>
public sealed class PlantagesVM : ObservableObject
{
    public const int Jours = 30;
    private string _resume = "Lecture des journaux de Windows…";
    private bool _occupe;
    private readonly Fraicheur _lecture = new();

    public ObservableCollection<GroupePlantagesVM> Groupes { get; } = [];

    /// <summary>Les services et pilotes qui échouent à presque chaque démarrage.</summary>
    public ObservableCollection<ServiceEnEchec> Services { get; } = [];
    public bool ADesServices => Services.Count > 0;
    public ICommand VoirDemarrageCommande { get; } = new Commande(() => FenetrePrincipaleVM.Courante?.Aller<DemarrageVM>());
    public ICommand ActualiserCommande { get; }
    public ICommand FiabiliteCommande { get; } = new Commande(() => Lancement.Ordinaire(OutilsWindows.Chemin("perfmon.exe"), "/rel"));

    public string Resume
    {
        get => _resume;
        private set => Changer(ref _resume, value);
    }

    public PlantagesVM() => ActualiserCommande = new CommandeAsynchrone(LireAsync, () => !_occupe);

    public void ChargerSiPerime()
    {
        if (_occupe || !_lecture.Reprendre())
            return;
        if (Demonstration.Active)
            Montrer(Demonstration.Plantages(), Demonstration.JournalPlantages(), Demonstration.Services());
        else
            _ = LireAsync();
    }

    private async Task LireAsync()
    {
        _occupe = true;
        try
        {
            var (plantages, journal, services) = await Task.Run(() =>
            {
                var depuis = DateTime.Now.AddDays(-Jours);
                IReadOnlyList<Evenement> lignes = [];
                try { lignes = Ronde.Journal.Lire(depuis.AddDays(-7)); }
                // Sans lui, les plantages se lisent quand même.
                catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { Suivi.NoterErreur("plantages", e); }
                return (Plantages.Lire(depuis), lignes, ServicesEnEchec.Lire(DateTime.Now.AddDays(-90)));
            });
            Montrer(plantages, journal, services);
        }
        catch (Exception e) when (e is System.Diagnostics.Eventing.Reader.EventLogException or UnauthorizedAccessException)
        {
            Resume = $"Windows n'a pas donné ses journaux : {e.Message.Trim()}";
        }
        finally
        {
            _occupe = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public void Montrer(IReadOnlyList<Plantage> plantages, IReadOnlyList<Evenement> journal, IReadOnlyList<ServiceEnEchec> services)
    {
        Services.Clear();
        foreach (var s in services)
            Services.Add(s);
        Signaler(nameof(ADesServices));
        var depuis = DateTime.Now.AddDays(-Jours);
        var groupes = Plantages.Regrouper(plantages);
        Groupes.Clear();
        foreach (var g in groupes)
            Groupes.Add(new GroupePlantagesVM(g, AvantPlantages.Dire(g, depuis, journal)));
        int programmes = groupes.Where(g => !g.EstWindows).Sum(g => g.Nombre), windows = groupes.Where(g => g.EstWindows).Sum(g => g.Nombre);
        Resume = plantages.Count == 0 ? $"Aucun plantage en {Jours} jours."
            : $"En {Jours} jours : " + string.Join(", ", new[]
                {
                    programmes > 0 ? Mots.Nombre(programmes, "plantage") + " de programme" + (programmes > 1 ? "s" : "") : null,
                    windows > 0 ? Mots.Nombre(windows, "arrêt brutal", "arrêts brutaux") + " de Windows" : null,
                }.OfType<string>()) + ". Le plus fréquent en tête, avec ce qui l'explique le plus souvent.";
    }
}

// --- Réseau : partages, Assistance à distance, Wi-Fi ---

public sealed class PartageVM(Partage partage, Func<PartageVM, Task> retirer) : ObservableObject
{
    /// <summary>Ce que disent les lecteurs d'écran.</summary>
    public override string ToString() => Nom;

    private string _etat = "";
    public Partage Partage => partage;
    public string Nom => partage.Nom;
    public string Chemin => partage.Imprimante ? "Imprimante" : partage.Chemin;
    public ICommand Retirer => _retirer ??= new CommandeAsynchrone(() => retirer(this));
    private ICommand? _retirer;

    public string Etat
    {
        get => _etat;
        set => Changer(ref _etat, value);
    }
}

public sealed class WiFiVM(WiFiEnregistre reseau, Func<WiFiVM, Task> oublier, Func<WiFiVM, Task> aLaDemande) : ObservableObject
{
    /// <summary>Ce que disent les lecteurs d'écran.</summary>
    public override string ToString() => Nom;

    private string _etat = "";
    private WiFiEnregistre _reseau = reseau;
    private AvisWiFi _avis = WiFi.Juger(reseau, DateTime.Now);
    private bool _oublie;
    private ICommand? _oublier, _aLaDemande;

    public WiFiEnregistre Reseau => _reseau;
    public string Nom => _reseau.Nom;
    public string Securite => _reseau.Securite;
    public string Connexion => _reseau.Automatique ? "Automatique" : "À la demande";
    public DateTime? DernierAcces => _reseau.DernierAcces;
    public string Avis => _etat.Length > 0 ? _etat : _avis.Texte;
    public bool Alerte => _avis.Niveau == NiveauWiFi.Alerte && !_oublie;
    public bool Automatique => _reseau.Automatique && !_oublie;
    public ICommand Oublier => _oublier ??= new CommandeAsynchrone(() => oublier(this), () => !_oublie);
    public ICommand ALaDemande => _aLaDemande ??= new CommandeAsynchrone(() => aLaDemande(this), () => Automatique);

    public void NoterOublie(string etat)
    {
        _oublie = true;
        Etat = etat;
        Signaler(nameof(Automatique));
    }

    /// <summary>Le PC ne s'y connecte plus seul : l'avis se refait, un réseau ouvert n'est plus une alerte.</summary>
    public void NoterALaDemande()
    {
        _reseau = _reseau with { Automatique = false };
        _avis = WiFi.Juger(_reseau, DateTime.Now);
        Etat = "";
        Signaler("");
    }

    public string Etat
    {
        get => _etat;
        set
        {
            if (Changer(ref _etat, value))
            {
                Signaler(nameof(Avis));
                Signaler(nameof(Alerte));
            }
        }
    }
}

/// <summary>Ce que le PC ouvre au réseau, et les réseaux Wi-Fi qu'il a retenus.</summary>
public sealed class ReseauVM : ObservableObject
{
    private string _resumePartages = "Lecture…";
    private string _resumeWiFi = "Lecture…";
    private bool _assistance;
    private readonly Fraicheur _lecture = new();

    public bool EstAdmin { get; } = Privileges.EstAdministrateur();
    public ObservableCollection<PartageVM> Partages { get; } = [];
    public ObservableCollection<WiFiVM> Reseaux { get; } = [];
    public ICommand ActualiserCommande { get; }
    public ICommand FermerAssistanceCommande { get; }

    public string ResumePartages
    {
        get => _resumePartages;
        private set => Changer(ref _resumePartages, value);
    }

    public string ResumeWiFi
    {
        get => _resumeWiFi;
        private set => Changer(ref _resumeWiFi, value);
    }

    public bool Assistance
    {
        get => _assistance;
        private set => Changer(ref _assistance, value);
    }

    public ReseauVM()
    {
        ActualiserCommande = new CommandeAsynchrone(LireAsync);
        FermerAssistanceCommande = new Commande(FermerAssistance, () => Assistance && EstAdmin && !Demonstration.Active);
    }

    public void ChargerSiPerime()
    {
        if (!_lecture.Reprendre())
            return;
        if (Demonstration.Active)
        {
            var (ouvertures, reseaux) = Demonstration.Reseau();
            Montrer(ouvertures, reseaux);
        }
        else
            _ = LireAsync();
    }

    private async Task LireAsync()
    {
        // L'un peut échouer sans l'autre : chaque moitié de la page dit la sienne.
        try { Montrer(await Task.Run(Hygie.Coeur.Reseau.Partages.Lire)); }
        catch (Exception e) when (ErreurWindows.Est(e)) { ResumePartages = $"Windows n'a pas répondu : {e.Message.Trim()}"; }
        try { Montrer(await Task.Run(WiFi.Lire)); }
        catch (Exception e) when (ErreurWindows.Est(e)) { ResumeWiFi = $"Windows n'a pas répondu : {e.Message.Trim()}"; }
    }

    public void Montrer(OuverturesReseau ouvertures, IReadOnlyList<WiFiEnregistre> reseaux)
    {
        Montrer(ouvertures);
        Montrer(reseaux);
    }

    private void Montrer(OuverturesReseau ouvertures)
    {
        Partages.Clear();
        foreach (var p in ouvertures.Partages)
            Partages.Add(new PartageVM(p, RetirerAsync));
        Assistance = ouvertures.AssistanceADistance;
        ResumePartages = (ouvertures.Partages.Count == 0 ? "Ce PC ne partage aucun dossier ni aucune imprimante sur le réseau."
                : $"{Mots.Nombre(ouvertures.Partages.Count, "partage")} : les autres appareils du réseau peuvent y accéder, selon les droits donnés. Ne plus partager ne touche pas aux fichiers.")
            + (ouvertures.Administratifs > 0 ? $" Les {Mots.Nombre(ouvertures.Administratifs, "partage administratif", "partages administratifs")} (C$, ADMIN$…) sont créés par Windows et réservés aux administrateurs : ils restent." : "")
            + (Assistance ? " L'Assistance à distance est autorisée : quelqu'un que tu invites peut prendre la main sur ce PC. Si tu ne t'en sers pas, ferme-la." : " L'Assistance à distance est fermée.");
        CommandManager.InvalidateRequerySuggested();
    }

    private void Montrer(IReadOnlyList<WiFiEnregistre> reseaux)
    {
        Reseaux.Clear();
        foreach (var w in reseaux)
            Reseaux.Add(new WiFiVM(w, OublierAsync, ALaDemandeAsync));
        ResumerWiFi();
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>Les réseaux Wi-Fi en alerte : ils comptent dans le nombre de la page Sécurité.</summary>
    public int Alertes => Reseaux.Count(r => r.Alerte);

    public event Action? AlertesChangees;

    private void ResumerWiFi()
    {
        int alertes = Alertes;
        ResumeWiFi = Reseaux.Count == 0 ? "Aucun réseau Wi-Fi mémorisé."
            : $"{Mots.Nombre(Reseaux.Count, "réseau mémorisé", "réseaux mémorisés")}" + (alertes > 0 ? $", dont {Mots.Nombre(alertes, "à risque", "à risque")}." : ", aucun à risque.")
              + " « À la demande » : le PC ne s'y connecte plus seul, le réseau reste mémorisé. « Oublier » efface aussi son mot de passe : il faudra le retaper. Hygie ne lit jamais ces mots de passe."
              + (EstAdmin || Reseaux.All(r => r.DernierAcces is not null) ? "" : " Les dates de dernière connexion demandent les droits d'administrateur.");
        AlertesChangees?.Invoke();
    }

    private async Task ALaDemandeAsync(WiFiVM reseau)
    {
        if (Demonstration.Active)
            return;
        var raison = await WiFi.ALaDemandeAsync(reseau.Reseau);
        if (raison is null)
        {
            reseau.NoterALaDemande();
            ResumerWiFi();
        }
        else
            reseau.Etat = EstAdmin ? raison : "Refusé : relance Hygie en administrateur.";
        Suivi.Noter("réseau", raison is null ? "Un réseau Wi-Fi passé à la demande." : $"Wi-Fi à la demande : {raison}");
        CommandManager.InvalidateRequerySuggested();
    }

    private async Task RetirerAsync(PartageVM partage)
    {
        if (!EstAdmin)
        {
            partage.Etat = "Droits d'administrateur nécessaires.";
            return;
        }
        if (Demonstration.Active || MessageBox.Show($"Ne plus partager « {partage.Nom} » sur le réseau ?\n\nLe dossier et son contenu ne changent pas ; les autres appareils n'y auront plus accès.",
                "Réseau", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        var raison = await Task.Run(() => Hygie.Coeur.Reseau.Partages.Retirer(partage.Partage));
        partage.Etat = raison ?? "Plus partagé.";
        Suivi.Noter("réseau", $"Partage {partage.Nom} : {partage.Etat}");
    }

    private void FermerAssistance()
    {
        if (MessageBox.Show("Fermer l'Assistance à distance ?\n\nPlus personne ne pourra être invité à prendre la main sur ce PC. Elle se rouvre dans Paramètres, Système, Assistance à distance.",
                "Réseau", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        try
        {
            Hygie.Coeur.Reseau.Partages.FermerAssistance(Registry.LocalMachine);
            Assistance = false;
            ResumePartages = ResumePartages.Replace(" L'Assistance à distance est autorisée : quelqu'un que tu invites peut prendre la main sur ce PC. Si tu ne t'en sers pas, ferme-la.",
                " L'Assistance à distance est fermée.");
            Suivi.Noter("réseau", "Assistance à distance fermée.");
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
        {
            ResumePartages = $"Windows a refusé : {e.Message.Trim()}";
        }
    }

    private async Task OublierAsync(WiFiVM reseau)
    {
        if (Demonstration.Active || MessageBox.Show($"Oublier le réseau « {reseau.Nom} » ?\n\nWindows efface aussi son mot de passe enregistré : il faudra le retaper pour s'y reconnecter.",
                "Wi-Fi", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        var raison = await Task.Run(() => WiFi.Oublier(reseau.Reseau));
        if (raison is null)
        {
            reseau.NoterOublie("Oublié.");
            ResumerWiFi();
        }
        else
            reseau.Etat = raison;
        CommandManager.InvalidateRequerySuggested();
        Suivi.Noter("réseau", raison is null ? "Un réseau Wi-Fi oublié." : $"Wi-Fi : {raison}");
    }
}

// --- Imprimantes ---

public sealed class ImprimanteVM(Imprimante imprimante, Func<ImprimanteVM, Task> retirer) : ObservableObject
{
    /// <summary>Ce que disent les lecteurs d'écran.</summary>
    public override string ToString() => $"{Nom}, {Etat}";

    private string _etat = "";
    private ICommand? _retirer;

    public Imprimante Imprimante => imprimante;
    public string Nom => imprimante.Nom + (imprimante.ParDefaut ? " (par défaut)" : "");
    public string Genre => imprimante.Virtuelle ? "Virtuelle" : imprimante.Reseau ? "Réseau" : "Locale";
    public string File => imprimante.Documents == 0 ? "Vide"
        : $"{Mots.Nombre(imprimante.Documents, "document")}" + (imprimante.EnErreur > 0 ? $", {imprimante.EnErreur} en erreur" : "")
          + (imprimante.PlusAncien is { } d ? $", depuis le {d:dd/MM HH:mm}" : "");
    public bool Bloquee => imprimante.Bloquee(DateTime.Now);
    public string Etat => _etat.Length > 0 ? _etat : imprimante.HorsLigne ? "Hors ligne" : Bloquee ? "File bloquée" : "Prête";
    public ICommand Retirer => _retirer ??= new CommandeAsynchrone(() => retirer(this));

    public void Noter(string etat)
    {
        _etat = etat;
        Signaler(nameof(Etat));
    }
}

/// <summary>Les imprimantes, et le remède à une impression bloquée.</summary>
public sealed class ImprimantesVM : ObservableObject
{
    private string _resume = "Lecture des imprimantes…";
    private bool _occupe;
    private readonly Fraicheur _lecture = new();

    public bool EstAdmin { get; } = Privileges.EstAdministrateur();
    public ObservableCollection<ImprimanteVM> Liste { get; } = [];
    public ICommand ActualiserCommande { get; }
    public ICommand DebloquerCommande { get; }
    public ICommand ParametresCommande { get; } = new Commande(() => Lancement.Ouvrir("ms-settings:printers"));

    public string Resume
    {
        get => _resume;
        private set => Changer(ref _resume, value);
    }

    public ImprimantesVM()
    {
        ActualiserCommande = new CommandeAsynchrone(LireAsync, () => !_occupe);
        DebloquerCommande = new CommandeAsynchrone(DebloquerAsync, () => !_occupe && EstAdmin && !Demonstration.Active);
    }

    public void ChargerSiPerime()
    {
        if (_occupe || !_lecture.Reprendre())
            return;
        if (Demonstration.Active)
            Montrer(Demonstration.Imprimantes());
        else
            _ = LireAsync();
    }

    private async Task LireAsync()
    {
        _occupe = true;
        try
        {
            Montrer(await Task.Run(Imprimantes.Lire));
        }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            Resume = $"Windows n'a pas répondu : {e.Message.Trim()}";
        }
        finally
        {
            _occupe = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public void Montrer(IReadOnlyList<Imprimante> imprimantes)
    {
        Liste.Clear();
        foreach (var i in imprimantes)
            Liste.Add(new ImprimanteVM(i, RetirerAsync));
        int bloquees = Liste.Count(i => i.Bloquee), reelles = imprimantes.Count(i => !i.Virtuelle);
        Resume = (reelles == 0 ? "Aucune imprimante sur papier : seulement les imprimantes virtuelles de Windows (PDF, XPS)." : $"{Mots.Nombre(reelles, "imprimante")} sur papier.")
            + (bloquees > 0 ? $" {Mots.Nombre(bloquees, "file bloquée", "files bloquées")} : « Débloquer l'impression » arrête le service d'impression, vide les files et le relance."
                : " Si un document reste « en attente » sans jamais partir, « Débloquer l'impression » règle presque toujours le problème.")
            + " Une imprimante qui n'existe plus se retire d'un clic.";
    }

    private async Task DebloquerAsync()
    {
        if (MessageBox.Show("Débloquer l'impression ?\n\nLe service d'impression s'arrête, tous les documents en attente sont effacés, puis il redémarre. Il faudra relancer l'impression de ce qui n'était pas sorti.",
                "Imprimantes", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        _occupe = true;
        try
        {
            Resume = "Arrêt du service d'impression…";
            var (effaces, erreur) = await Imprimantes.DebloquerAsync();
            Suivi.Noter("imprimantes", erreur ?? $"Impression débloquée, {effaces} fichier(s) de file effacé(s).");
            if (erreur is not null)
            {
                Resume = erreur;
                return;
            }
            var bilan = $"Impression débloquée : {Mots.Nombre(effaces, "document effacé", "documents effacés")} de la file.";
            try
            {
                Montrer(await Task.Run(Imprimantes.Lire));
                Resume = $"{bilan} {Resume}";
            }
            catch (Exception e) when (ErreurWindows.Est(e)) { Resume = $"{bilan} La liste n'a pas pu être relue : {e.Message.Trim()}"; }
        }
        finally
        {
            _occupe = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private async Task RetirerAsync(ImprimanteVM imprimante)
    {
        if (Demonstration.Active || MessageBox.Show($"Retirer l'imprimante « {imprimante.Imprimante.Nom} » de Windows ?\n\nSes documents en attente sont perdus. Si elle existe encore, Windows la retrouvera dans Paramètres, Imprimantes.",
                "Imprimantes", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        var raison = await Task.Run(() => Imprimantes.Retirer(imprimante.Imprimante));
        imprimante.Noter(raison is null ? "Retirée" : EstAdmin ? raison : "Refusé : droits d'administrateur nécessaires");
        Suivi.Noter("imprimantes", raison ?? "Une imprimante retirée.");
    }
}
