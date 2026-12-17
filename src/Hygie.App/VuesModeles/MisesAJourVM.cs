using Hygie.Coeur.Systeme;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using Hygie.Coeur.Programmes;

namespace Hygie.App.VuesModeles;

public sealed class MiseAJourVM(MiseAJour paquet) : ObservableObject
{
    private bool _estCoche;
    private string _etat = paquet.IdComplet ? "" : "Identifiant tronqué par winget : à mettre à jour à la main";

    public MiseAJour Paquet => paquet;
    public string Nom => paquet.Nom;
    public string Id => paquet.Id;
    public string Version => paquet.Version;
    public string Disponible => paquet.Disponible;
    public string Source => paquet.Source == "msstore" ? "Microsoft Store" : paquet.Source;
    public bool Selectionnable => paquet.IdComplet;

    public bool EstCoche
    {
        get => _estCoche;
        set => Cocher(ref _estCoche, value && Selectionnable);
    }

    /// <summary>winget demande de désinstaller d'abord l'ancienne version.</summary>
    public bool AReinstaller { get; set; }

    public string Etat
    {
        get => _etat;
        set => Changer(ref _etat, value);
    }
}

public sealed class MisesAJourVM : Section
{
    private string _resume = "";
    private bool _occupe;
    private bool _chargee;
    private bool _arreter;

    public override string Titre => "Mises à jour";
    public override string Icone => "";
    public override ICommand Rafraichir => Onglet switch { 0 => ActualiserCommande, 1 => Pilotes.ChercherCommande, _ => VersionHygie.ChercherCommande };
    public override IReadOnlyList<string> Onglets { get; } = ["Logiciels", "Pilotes", "Hygie Keeper"];

    public ObservableCollection<MiseAJourVM> Paquets { get; } = [];

    public MisesAJourPlanifieesVM Planifiees { get; } = new();
    public PilotesVM Pilotes { get; } = new();
    public VersionHygieVM VersionHygie { get; } = new();

    /// <summary>Le Store met à jour lui-même ses applications empaquetées : on ouvre sa page plutôt que de la refaire.</summary>
    public ICommand OuvrirStoreCommande { get; } = new Commande(() =>
        Lancement.Ouvrir("ms-windows-store://downloadsandupdates"));

    /// <summary>Logiciels que l'utilisateur ne veut plus voir proposés.</summary>
    public ObservableCollection<string> Ecartees { get; } = [];
    public bool AEcartees => Ecartees.Count > 0;

    public ICommand EcarterCommande { get; }
    public ICommand ReproposerCommande { get; }
    public ICommand ArreterCommande { get; }
    public ICommand SuivreCommande { get; }
    public ICommand ActualiserCommande { get; }
    public ICommand ToutCocherCommande { get; }
    public ICommand MettreAJourCommande { get; }
    public ICommand ReinstallerCommande { get; }

    /// <summary>Au moins un logiciel attend d'être réinstallé.</summary>
    public bool AReinstaller => !Occupe && Paquets.Any(p => p.AReinstaller);

    public string Resume
    {
        get => _resume;
        private set => Changer(ref _resume, value);
    }

    public bool Occupe
    {
        get => _occupe;
        private set
        {
            if (Changer(ref _occupe, value))
                Signaler(nameof(AReinstaller));
        }
    }

    private bool _installe;

    /// <summary>Des installations se suivent : on peut demander de s'arrêter après celle en cours.</summary>
    public bool Installe
    {
        get => _installe;
        private set => Changer(ref _installe, value);
    }

    public MisesAJourVM()
    {
        VeilleVersion.Change += Compter;
        Compter();
        ActualiserCommande = new CommandeAsynchrone(ChargerAsync, () => !Occupe);
        SuivreCommande = new Commande(() =>
        {
            Planifiees.Suivre(Paquets.Where(p => p.EstCoche).Select(p => p.Id).ToList(), true);
            foreach (var p in Paquets)
                p.EstCoche = false;
        }, () => Paquets.Any(p => p.EstCoche));
        EcarterCommande = new Commande(() =>
        {
            var choisis = Paquets.Where(p => p.EstCoche).ToList();
            var ids = choisis.Select(p => p.Id).ToList();
            Preferences.Modifier(p => p.MisesAJourEcartees = p.MisesAJourEcartees.Union(ids, StringComparer.OrdinalIgnoreCase).ToList());
            Planifiees.Suivre(ids, false);
            foreach (var p in choisis)
                Paquets.Remove(p);
            LireEcartees();
            Resume = $"{Mots.Nombre(choisis.Count, "logiciel ne sera plus proposé", "logiciels ne seront plus proposés")}.";
        }, () => !Occupe && Paquets.Any(p => p.EstCoche));
        ReproposerCommande = new Commande(o =>
        {
            Preferences.Modifier(p => p.MisesAJourEcartees.Remove((string)o!));
            LireEcartees();
            Resume = "« Actualiser » le fera revenir dans la liste.";
        });
        ArreterCommande = new Commande(() =>
        {
            _arreter = true;
            Resume += " Arrêt demandé après celle-ci.";
        }, () => Installe && !_arreter);
        ToutCocherCommande = new Commande(ToutCocher, () => !Occupe && Paquets.Count > 0);
        MettreAJourCommande = new CommandeAsynchrone(MettreAJourAsync, () => !Occupe && Paquets.Any(p => p.EstCoche));
        ReinstallerCommande = new CommandeAsynchrone(ReinstallerAsync, () => AReinstaller);
    }

    /// <summary>winget met plusieurs secondes à répondre : la liste se lit à la première visite, pas au lancement.</summary>
    public override void Activer()
    {
        if (!_chargee)
        {
            _chargee = true;
            _ = ChargerAsync();
            Pilotes.ChargerUneFois();
        }
        Planifiees.Lire();
        LireEcartees();
    }

    private string? _demande;

    /// <summary>Coche ce logiciel, dès que winget aura répondu.</summary>
    public void Montrer(string id)
    {
        Onglet = 0;
        _demande = id;
        if (!Occupe)
            Retrouver();
    }

    private void Retrouver()
    {
        if (_demande is null)
            return;
        foreach (var p in Paquets)
            p.EstCoche |= p.Id.Equals(_demande, StringComparison.OrdinalIgnoreCase);
        _demande = null;
    }

    /// <summary>Le menu signale une nouvelle Hygie ; les autres logiciels se comptent dans la page.</summary>
    private void Compter() => Compte = VeilleVersion.Disponible is null ? "" : "1";

    private void LireEcartees()
    {
        Ecartees.Clear();
        foreach (var id in Preferences.Lire().MisesAJourEcartees.Order(StringComparer.CurrentCultureIgnoreCase))
            Ecartees.Add(id);
        Signaler(nameof(AEcartees));
    }

    private async Task ChargerAsync()
    {
        Occupe = true;
        Resume = "Interrogation de winget…";
        try
        {
            var liste = await MisesAJour.ListerProposeesAsync();
            Paquets.Clear();
            foreach (var p in liste.OrderBy(p => p.Nom, StringComparer.CurrentCultureIgnoreCase))
                Paquets.Add(new MiseAJourVM(p));
            Retrouver();
            Resume = liste.Count == 0
                ? "Tout est à jour, d'après winget."
                : $"{Mots.Nombre(liste.Count, "mise à jour disponible", "mises à jour disponibles")}. Coche ce que tu veux mettre à jour.";
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Resume = e.Message;
        }
        finally { Occupe = false; }
    }

    private void ToutCocher()
    {
        bool cocher = !Paquets.Where(p => p.Selectionnable).All(p => p.EstCoche);
        foreach (var p in Paquets)
            p.EstCoche = cocher;
    }

    private async Task MettreAJourAsync()
    {
        var choisis = Paquets.Where(p => p.EstCoche).ToList();
        if (MessageBox.Show($"Mettre à jour {Mots.Nombre(choisis.Count, "logiciel")} par winget ?\n\n"
                + "Ferme-les d'abord. Les installations se font l'une après l'autre, sans question ; "
                + "Windows peut demander l'autorisation administrateur pour certaines.",
                "Mises à jour", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        await InstallerAsync(choisis, "Mise à jour", p => MisesAJour.MettreAJourAsync(p.Id));
    }

    private async Task ReinstallerAsync()
    {
        var choisis = Paquets.Where(p => p.AReinstaller).ToList();
        if (MessageBox.Show($"Réinstaller {string.Join(", ", choisis.Select(p => p.Nom))} ?\n\n"
                + "Hygie télécharge la nouvelle version, désinstalle l'ancienne, puis installe la nouvelle. "
                + "Les réglages de ces logiciels sont en général gardés, mais leur désinstallateur en décide : "
                + "sauvegarde d'abord ce à quoi tu tiens. Ferme-les aussi.",
                "Réinstaller", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
            return;
        await InstallerAsync(choisis, "Réinstallation", p => MisesAJour.ReinstallerAsync(p.Id, etape => p.Etat = etape));
    }

    private async Task InstallerAsync(List<MiseAJourVM> choisis, string geste, Func<MiseAJourVM, Task<ResultatMiseAJour>> installer)
    {
        Occupe = Installe = true;
        _arreter = false;
        int reussies = 0, tentees = 0;
        using var passage = PassageMisesAJour.Commencer();
        // Éteindre le PC au milieu d'une installation laisse le logiciel à moitié posé : Windows pose la question.
        using var retenue = RetenueArret.Poser("Hygie met des logiciels à jour : éteindre maintenant peut en abîmer un.");
        try
        {
            for (int i = 0; i < choisis.Count && !_arreter; i++)
            {
                tentees++;
                var p = choisis[i];
                Resume = $"{geste} {i + 1} sur {choisis.Count} : {p.Nom}…";
                p.Etat = "En cours…";
                try
                {
                    var resultat = await installer(p);
                    p.AReinstaller = resultat.AReinstaller;
                    if (resultat.Reussi)
                    {
                        reussies++;
                        MisesAJour.Retenir(p.Paquet);
                        p.Etat = resultat.Code == 0 ? $"Fait : {p.Disponible}" : resultat.Message;
                        p.EstCoche = false;
                    }
                    else
                        p.Etat = $"Échec : {resultat.Message} (0x{resultat.Code:X8})";
                }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    p.Etat = $"Échec : {e.Message}";
                }
            }
            var bilan = $"{geste} : {Mots.Nombre(reussies, "faite")} sur {choisis.Count}"
                + (tentees < choisis.Count ? $", {Mots.Nombre(choisis.Count - tentees, "pas commencée", "pas commencées")}" : "")
                + (tentees > reussies ? $", {tentees - reussies} en échec" : "") + ".";
            Resume = bilan + (choisis.Any(p => p.AReinstaller) ? " « Réinstaller » règle ceux dont l'installateur a changé."
                : " « Actualiser » relit l'état réel.");
            // Cela dure souvent vingt minutes : on est passé à autre chose.
            if (Application.Current.MainWindow is not { IsActive: true })
                Notification.Afficher("Mises à jour terminées", bilan, Titre);
        }
        finally { Occupe = Installe = false; }
    }
}
