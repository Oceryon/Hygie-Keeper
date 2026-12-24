using Hygie.Coeur.Systeme;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Securite;

namespace Hygie.App.VuesModeles;

public sealed class MiseAJourVM(MiseAJour paquet) : ObservableObject
{
    /// <summary>Ce que disent les lecteurs d'écran.</summary>
    public override string ToString() => $"{Nom}, {Disponible}";

    private bool _estCoche;
    private string _etat = paquet.Empechement;

    public MiseAJour Paquet => paquet;
    public string Nom => paquet.Nom;
    public string Id => paquet.Id;
    public string Version => paquet.Version;
    public string Disponible => paquet.Disponible;
    public string Source => paquet.Source == "msstore" ? "Microsoft Store" : paquet.Source;
    public bool Selectionnable => paquet.ADemander;

    public bool EstCoche
    {
        get => _estCoche;
        set => Cocher(ref _estCoche, value && Selectionnable);
    }

    private LogicielTouche? _touche;

    /// <summary>Les failles connues que cette mise à jour ferme, d'après la base de la page Sécurité.</summary>
    public string Faille => _touche is not { } t ? "" : t.Corrigees(Disponible) is var n && n == 0 ? ""
        : $"Corrige {(n == t.Failles.Count ? Mots.Nombre(n, "faille connue", "failles connues") : $"{n} des {t.Failles.Count} failles connues")}{(t.Exploite ? ", dont une que des attaquants utilisent" : "")}";
    public bool EstUrgente => _touche?.Exploite == true && Faille.Length > 0;

    internal void Rapprocher(IReadOnlyList<LogicielTouche> touches)
    {
        _touche = touches.FirstOrDefault(t => paquet.Designe(t.Nom));
        Signaler("");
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
    private bool _echec;
    private readonly Fraicheur _lecture = new();
    private readonly System.Windows.Threading.DispatcherTimer _minuteur = new() { Interval = TimeSpan.FromMinutes(5) };
    private bool _arreter;

    public override string Titre => "Mises à jour";
    public override string Icone => "";
    public override ICommand Rafraichir => Onglet switch { 0 => ActualiserCommande, 1 => Pilotes.ChercherCommande, 2 => VersionHygie.ChercherCommande, 3 => AnciensPilotes.ChercherCommande, 5 => VersionWindows.ActualiserCommande, _ => WindowsUpdate.ActualiserCommande };
    public override IReadOnlyList<string> Onglets { get; } = ["Logiciels", "Pilotes", "Hygie Keeper", "Anciens pilotes", "Windows Update", "Version de Windows"];

    public ObservableCollection<MiseAJourVM> Paquets { get; } = [];

    public MisesAJourPlanifieesVM Planifiees { get; } = new();
    public PilotesVM Pilotes { get; } = new();
    public VersionHygieVM VersionHygie { get; } = new();
    public AnciensPilotesVM AnciensPilotes { get; } = new();
    public WindowsUpdateVM WindowsUpdate { get; } = new();
    public VersionWindowsVM VersionWindows { get; } = new();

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
    public ICommand CocherCorrectifsCommande { get; }
    public bool ADesCorrectifs => Paquets.Any(p => p.Selectionnable && p.Faille.Length > 0);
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
        // La page peut rester à l'écran des heures. Rien ne se relit sous un geste en cours, question comprise.
        _minuteur.Tick += (_, _) =>
        {
            if (CommandeAsynchrone.Ouvertes == 0)
                Relire();
        };
        VeilleLogiciels.Change += CompterTout;
        CompterTout();
        ActualiserCommande = new CommandeAsynchrone(ChargerAsync, () => !Occupe);
        SuivreCommande = new Commande(() =>
        {
            Planifiees.Suivre(Paquets.Where(p => p.EstCoche).Select(p => p.Id).ToList(), !Planifiees.Tout);
            foreach (var p in Paquets)
                p.EstCoche = false;
        }, () => Paquets.Any(p => p.EstCoche));
        EcarterCommande = new Commande(() =>
        {
            var choisis = Paquets.Where(p => p.EstCoche).ToList();
            var ids = choisis.Select(p => p.Id).ToList();
            Preferences.Modifier(p => p.MisesAJourEcartees = p.MisesAJourEcartees.Union(ids, StringComparer.OrdinalIgnoreCase).ToList());
            // Écartés, ils ne sont plus proposés au passage planifié non plus.
            if (!Planifiees.Tout)
                Planifiees.Suivre(ids, false);
            MisesAJour.Oublier(ids);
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
        CocherCorrectifsCommande = new Commande(() =>
        {
            foreach (var p in Paquets)
                p.EstCoche = p.Faille.Length > 0;
        }, () => !Occupe);
        MettreAJourCommande = new CommandeAsynchrone(MettreAJourAsync, () => !Occupe && Paquets.Any(p => p.EstCoche));
        ReinstallerCommande = new CommandeAsynchrone(ReinstallerAsync, () => AReinstaller);
    }

    /// <summary>winget met plusieurs secondes à répondre : la liste se lit à la première visite, pas au lancement.</summary>
    public override void Activer()
    {
        // Le réseau est peut-être revenu.
        if (_echec)
            _lecture.Oublier();
        Relire();
        _minuteur.Start();
        Planifiees.Lire();
        LireEcartees();
    }

    public override void Desactiver() => _minuteur.Stop();

    /// <summary>Relit ce qui a vieilli : Hygie reste allumée des jours, et les logiciels sortent sans l'attendre.</summary>
    private void Relire()
    {
        if (!Occupe && _lecture.EstPerimee)
            _ = ChargerAsync();
        Pilotes.ChargerSiPerime();
        AnciensPilotes.ChargerSiPerime();
        WindowsUpdate.ChargerSiPerime();
        VersionWindows.ChargerSiPerime();
    }

    private IReadOnlyList<string>? _demandes;

    /// <summary>Coche ces logiciels, dès que winget aura répondu.</summary>
    public void Montrer(params IReadOnlyList<string> ids)
    {
        Onglet = 0;
        _demandes = ids;
        if (!Occupe)
            Retrouver();
    }

    private void Retrouver()
    {
        if (_demandes is null)
            return;
        foreach (var p in Paquets)
            p.EstCoche |= _demandes.Contains(p.Id, StringComparer.OrdinalIgnoreCase);
        _demandes = null;
    }

    /// <summary>Coupée, la liste ne se lit plus que sur cette page ou par « Tout vérifier ».</summary>
    public bool ChercherSeule
    {
        get => Preferences.Lire().ChercherLogiciels;
        set
        {
            Preferences.Modifier(p => p.ChercherLogiciels = value);
            Signaler(nameof(ChercherSeule));
        }
    }

    /// <summary>Ce qui attend, Hygie comprise.</summary>
    private void CompterTout() => Compter(("Logiciels", VeilleLogiciels.Liste.Count), ("Hygie Keeper", VeilleVersion.Disponible is null ? 0 : 1));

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
        _lecture.Noter();
        Resume = "Interrogation de winget…";
        try
        {
            var liste = await MisesAJour.ListerProposeesAsync();
            Ranger(liste, await Task.Run(VeilleLogiciels.Touches));
            Resume += $" Liste lue à {DateTime.Now:HH:mm}.";
            Retrouver();
            _echec = false;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _echec = true;
            Resume = e.Message + (Paquets.Count == 0 ? "" : " La liste affichée est la précédente.");
        }
        finally { Occupe = false; }
    }

    /// <summary>Celles qui corrigent une faille d'abord.</summary>
    internal void Ranger(IReadOnlyList<MiseAJour> liste, IReadOnlyList<LogicielTouche> touches)
    {
        var avant = Paquets.ToList();
        Paquets.Clear();
        var lignes = liste.Select(p => new MiseAJourVM(p)).ToList();
        foreach (var l in lignes)
        {
            l.Rapprocher(touches);
            // La liste se relit d'elle-même : ce qu'on y avait choisi reste choisi.
            if (avant.Find(a => a.Id == l.Id) is not { } ancienne)
                continue;
            l.EstCoche = ancienne.EstCoche;
            if (ancienne.AReinstaller && ancienne.Paquet == l.Paquet)
                (l.AReinstaller, l.Etat) = (true, ancienne.Etat);
        }
        Signaler(nameof(AReinstaller));
        foreach (var l in lignes.OrderByDescending(l => l.EstUrgente).ThenByDescending(l => l.Faille.Length > 0).ThenBy(l => l.Nom, StringComparer.CurrentCultureIgnoreCase))
            Paquets.Add(l);
        Signaler(nameof(ADesCorrectifs));
        var aFaire = Paquets.Where(p => !p.Paquet.SeMetAJourSeul).ToList();
        int correctifs = aFaire.Count(p => p.Faille.Length > 0);
        Resume = aFaire.Count == 0
            ? liste.Count == 0 ? "Tout est à jour, d'après winget." : "Rien à mettre à jour ici : ce qui reste le fait tout seul."
            : $"{Mots.Nombre(aFaire.Count, "mise à jour disponible", "mises à jour disponibles")}{(correctifs == 0 ? "" : $", dont {Mots.Nombre(correctifs, "corrige", "corrigent")} des failles connues")}. Coche ce que tu veux mettre à jour.";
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

    /// <summary>Pour « Tout régler », où la question a déjà été posée. La page montre chaque installation si on y va.</summary>
    internal async Task<string> InstallerSansDemanderAsync(IReadOnlyList<string> ids)
    {
        while (Occupe && !Installe)
            await Task.Delay(200);
        if (Installe)
            return "Des mises à jour étaient déjà en cours : rien n'a été lancé en plus.";
        if (ids.Any(id => Paquets.All(p => p.Id != id)))
        {
            await ChargerAsync();
            // winget n'a pas répondu : une liste vide ne veut pas dire « à jour ».
            if (_echec)
                return $"Non réglé : {Resume}";
        }
        var choisis = Paquets.Where(p => p.Selectionnable && ids.Contains(p.Id)).ToList();
        if (choisis.Count == 0)
            return "Déjà à jour.";
        await InstallerAsync(choisis, "Mise à jour", p => MisesAJour.MettreAJourAsync(p.Id));
        var restes = choisis.Where(p => p.Etat.StartsWith("Échec", StringComparison.Ordinal)).Select(p => p.Nom).ToList();
        return restes.Count == 0 ? Resume : $"{Mots.Nombre(choisis.Count - restes.Count, "faite")} sur {choisis.Count}. À voir dans Mises à jour : {string.Join(", ", restes)}.";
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
        try
        {
            using var passage = PassageMisesAJour.Commencer();
            // Éteindre le PC au milieu d'une installation laisse le logiciel à moitié posé : Windows pose la question.
            using var retenue = RetenueArret.Poser("Hygie met des logiciels à jour : éteindre maintenant peut en abîmer un.");
            Resume = "État du PC noté avant de commencer…";
            await AvantApresVM.NoterAsync();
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
                        MisesAJour.Oublier([p.Id]);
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
                + (tentees > reussies ? $", {tentees - reussies} en échec" : "") + "."
                + (reussies > 0 ? await AvantApresVM.DireAjoutsAsync() : "");
            Resume = bilan + (choisis.Any(p => p.AReinstaller) ? " « Réinstaller » règle ceux dont l'installateur a changé."
                : " « Actualiser » relit l'état réel.");
            // Cela dure souvent vingt minutes : on est passé à autre chose.
            if (Application.Current.MainWindow is not { IsActive: true })
                Notification.Afficher("Mises à jour terminées", bilan, Titre);
        }
        finally
        {
            Occupe = Installe = false;
            // Le temps de lire le bilan de chaque ligne.
            _lecture.Noter();
        }
    }
}
