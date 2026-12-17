using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Registre;
using Hygie.Coeur.Securite;
using Hygie.Coeur.Supervision;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

/// <summary>Tout ce que la page montre, lu d'un coup.</summary>
internal sealed record ExamenSecurite(EtatBase? Base, BilanFailles? Failles, IReadOnlyList<LogicielAbandonne> Abandonnes, IReadOnlyList<PointSecurite> Protections,
    IReadOnlyList<PointFaible> Faibles, IReadOnlyList<Vu> Attaques, string Antivirus, IReadOnlyDictionary<string, bool>? Defender);

public sealed class FailleVM(Faille faille)
{
    private static readonly CultureInfo Francais = CultureInfo.GetCultureInfo("fr-FR");

    public string Id => faille.Id;
    public string Detail => string.Join(", ", new[]
    {
        Gravite(faille.Gravite), $"publiée le {faille.Date.ToString("d MMMM yyyy", Francais)}",
        faille.Correction.Length == 0 ? "" : faille.Correction.Contains(' ') ? $"corrigée par une version {faille.Correction}" : $"corrigée en {faille.Correction}",
    }.Where(t => t.Length > 0)) + ".";
    public string Urgence => faille.Rancon ? "Utilisée par des rançongiciels" : faille.Exploitee ? "Utilisée par des attaquants" : "";

    /// <summary>La fiche du NIST, en anglais. Son numéro est vérifié à la lecture de la base.</summary>
    public ICommand OuvrirCommande { get; } = new Commande(() => Lancement.Ouvrir($"https://nvd.nist.gov/vuln/detail/{faille.Id}"));

    internal static string Gravite(double? note) => note is not { } n || n == 0 ? "gravité pas encore notée"
        : $"{(n >= 9 ? "critique" : n >= 7 ? "élevée" : n >= 4 ? "moyenne" : "faible")} ({n.ToString("0.0", Francais)} sur 10)";
}

public sealed class LogicielToucheVM : ObservableObject
{
    private const int Montrees = 25;
    private bool _estOuvert;
    private MiseAJour? _paquet;

    public LogicielToucheVM(LogicielTouche logiciel, Action<LogicielToucheVM> ecarter)
    {
        Logiciel = logiciel;
        Failles = logiciel.Failles.Take(Montrees).Select(f => new FailleVM(f)).ToList();
        AgirCommande = new Commande(Agir);
        EcarterCommande = new Commande(() => ecarter(this));
    }

    public LogicielTouche Logiciel { get; }
    public IReadOnlyList<FailleVM> Failles { get; }
    public string Titre => Logiciel.Nom.Contains(Logiciel.Version, StringComparison.Ordinal) ? Logiciel.Nom : $"{Logiciel.Nom}, version {Logiciel.Version}";
    public bool EstAlerte => Logiciel.Exploite;
    public bool EstBon => false;

    public string Urgence
    {
        get
        {
            var exploitees = Logiciel.Failles.Where(f => f.Exploitee).ToList();
            return exploitees.Count == 0 ? "" : $"{Mots.Nombre(exploitees.Count, "faille sert", "failles servent")} déjà à attaquer{(exploitees.Any(f => f.Rancon) ? ", dont pour rançonner" : "")}. À corriger maintenant.";
        }
    }

    public string Resume
    {
        get
        {
            var nombre = Logiciel.Failles.Count;
            var debut = $"{Mots.Nombre(nombre, "faille connue", "failles connues")}{(nombre > 1 ? ", la pire" : "")} de gravité {FailleVM.Gravite(Logiciel.Pire)}. ";
            return debut + (Logiciel.EstWindows ? "Windows Update la corrige." : _paquet is { } p ? $"La version {p.Disponible} est prête."
                : (Logiciel.Correction.Length == 0 ? "La base ne dit pas quelle version la corrige"
                    : Logiciel.Correction.Contains(' ') ? $"Prends une version {Logiciel.Correction}" : $"Prends la version {Logiciel.Correction} ou une plus récente")
                    + ", depuis le logiciel lui-même ou le site de son éditeur. S'il ne te sert plus, désinstalle-le.");
        }
    }

    public string Suite => Logiciel.Failles.Count > Montrees ? $"… et {Mots.Nombre(Logiciel.Failles.Count - Montrees, "autre")}, moins graves." : "";
    public string Libelle => Logiciel.EstWindows ? "Windows Update" : _paquet is not null ? "Mettre à jour" : "Voir dans Programmes";
    public string LibelleDetail => EstOuvert ? "Masquer le détail" : "Voir les failles";
    public ICommand AgirCommande { get; }
    public ICommand EcarterCommande { get; }

    public bool EstOuvert
    {
        get => _estOuvert;
        set
        {
            if (Changer(ref _estOuvert, value))
                Signaler(nameof(LibelleDetail));
        }
    }

    /// <summary>winget répond après l'affichage : le bouton change alors de rôle.</summary>
    internal void Proposer(IReadOnlyList<MiseAJour> paquets)
    {
        // winget coupe les noms trop longs par « … ».
        _paquet = paquets.FirstOrDefault(p => p.IdComplet && (p.Nom.EndsWith('…') ? Logiciel.Nom.StartsWith(p.Nom[..^1], StringComparison.OrdinalIgnoreCase)
            : Logiciel.Nom.Equals(p.Nom, StringComparison.OrdinalIgnoreCase)));
        Signaler("");
    }

    private void Agir()
    {
        if (Logiciel.EstWindows)
            Lancement.Ouvrir("ms-settings:windowsupdate");
        else if (_paquet is { } paquet)
            FenetrePrincipaleVM.Courante?.Aller<MisesAJourVM>().Montrer(paquet.Id);
        else
            FenetrePrincipaleVM.Courante?.Aller<ProgrammesVM>().Montrer(Logiciel.Nom);
    }

    public override string ToString() => Titre;
}

/// <summary>Une protection, un logiciel abandonné ou un point faible : un titre, une explication, un geste.</summary>
public sealed class PointSecuriteVM(string nom, string detail, Niveau niveau, string conseil = "", string libelle = "", Func<Task>? geste = null, Action? ecarter = null) : ObservableObject
{
    private string _erreur = "";

    public string Nom => nom;
    public string Detail => detail;
    public string Conseil => conseil;
    public bool EstBon => niveau == Niveau.Bon;
    public bool EstAlerte => niveau == Niveau.Alerte;
    public string Libelle => geste is null ? "" : libelle;
    public bool PeutEcarter => ecarter is not null && niveau != Niveau.Bon;
    public string Erreur { get => _erreur; private set => Changer(ref _erreur, value); }

    public ICommand EcarterCommande { get; } = new Commande(() => ecarter?.Invoke());

    public ICommand AgirCommande => field ??= new CommandeAsynchrone(async () =>
    {
        Erreur = "";
        try { await geste!(); }
        catch (Exception e) when (e is InvalidOperationException or UnauthorizedAccessException or System.Security.SecurityException or IOException or System.ComponentModel.Win32Exception)
        {
            Erreur = e.Message.Trim();
        }
    });

    public override string ToString() => nom;
}

/// <summary>Un réglage de Microsoft Defender ; mêmes propriétés que <see cref="ReglageVM"/>, pour la même ligne à l'écran.</summary>
public sealed class ReglageDefenderVM(ReglageDefender reglage, bool enPlace, bool estAdmin) : ObservableObject
{
    private bool _enPlace = enPlace, _occupe;
    private string _etat = estAdmin ? "" : "Administrateur";

    public string Nom => reglage.Nom;
    public string Description => reglage.Description;
    public bool ADescription => true;
    public bool Modifiable => estAdmin && !_occupe;
    public string Etat { get => _etat; private set => Changer(ref _etat, value); }

    public bool EstApplique
    {
        get => _enPlace;
        set => _ = ReglerAsync(value);
    }

    private async Task ReglerAsync(bool allumer)
    {
        _occupe = true;
        Signaler(nameof(Modifiable));
        Etat = "Un instant…";
        try
        {
            await Task.Run(() => ReglagesDefender.Regler(reglage.Id, allumer));
            _enPlace = allumer;
            Etat = "";
        }
        catch (InvalidOperationException e) { Etat = e.Message; }
        finally
        {
            _occupe = false;
            Signaler(nameof(Modifiable));
            Signaler(nameof(EstApplique));
        }
    }
}

public sealed class AttaqueVM(Vu vu)
{
    public string Titre => vu.Titre;
    public string Detail => vu.Detail;
    public string Date => vu.Date?.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture) ?? "";
    public bool EstAlerte => vu.Gravite == Gravite.Alerte;
    public override string ToString() => $"{Date}, {Titre}";
}

public sealed class SecuriteVM : Section
{
    private const int OngletRenforcer = 2, JoursAttaques = 90;
    private static readonly CultureInfo Francais = CultureInfo.GetCultureInfo("fr-FR");
    private static readonly TimeSpan Validite = TimeSpan.FromMinutes(10);

    private readonly GestionnaireReglages _gestionnaire = new(SourcesRegistre.Systeme());
    private ExamenSecurite? _examen;
    private DateTime _examine;
    private IReadOnlyList<MiseAJour> _paquets = [];
    private bool _occupe, _charge, _affichee;
    private string _etat = "", _erreur = "";
    private bool _ignoresOuverts;

    public override string Titre => "Sécurité";
    public override string Icone => "";
    public override ICommand Rafraichir => ExaminerCommande;
    public override IReadOnlyList<string> Onglets { get; } = ["Failles", "Protections", "Renforcer", "Points faibles", "Attaques"];
    public override IEnumerable<(string, string, Action)> Contenu => CatalogueReglages.Tous.Where(r => r.Groupe == CatalogueReglages.Securite)
        .Select(r => (r.Nom, r.Description, new Action(() => Onglet = OngletRenforcer)))
        .Concat(ReglagesDefender.Tous.Select(r => (r.Nom, $"Microsoft Defender {r.Description}", new Action(() => Onglet = OngletRenforcer))));

    public bool EstAdmin { get; } = Privileges.EstAdministrateur();
    public ICommand ExaminerCommande { get; }
    public ICommand ChercherCommande { get; }
    public ICommand RelancerEnAdminCommande { get; }
    public ICommand ReproposerCommande { get; }

    // --- Failles ---

    public IReadOnlyList<LogicielToucheVM> Touches { get; private set; } = [];
    public IReadOnlyList<PointSecuriteVM> Abandonnes { get; private set; } = [];
    public bool ADesAbandonnes => Abandonnes.Count > 0;
    public bool BasePresente => _examen?.Base is not null;
    public bool SansBase => _examen is not null && _examen.Base is null;
    public bool RienDeConnu => BasePresente && Touches.Count == 0;
    public string TexteBouton => BasePresente ? "Rafraîchir la base" : "Chercher les failles";
    public string Reconnus { get; private set; } = "";
    public string Ignores { get; private set; } = "";
    public string LibelleIgnores { get; private set; } = "";
    public bool IgnoresOuverts { get => _ignoresOuverts; set => Changer(ref _ignoresOuverts, value); }

    public bool ChaqueJour
    {
        get => Preferences.Lire().ChercherFailles;
        set => Preferences.Modifier(p => p.ChercherFailles = value);
    }

    // --- Autres onglets ---

    public IReadOnlyList<PointSecuriteVM> Protections { get; private set; } = [];
    public string ResumeProtections { get; private set; } = "";
    public IReadOnlyList<ReglageVM> Reglages { get; }
    public IReadOnlyList<ReglageDefenderVM> Defender { get; private set; } = [];
    public bool ADefender => Defender.Count > 0;
    public string SansDefender { get; private set; } = "";
    public IReadOnlyList<PointSecuriteVM> Faibles { get; private set; } = [];
    public bool SansFaible => _examen is not null && Faibles.Count == 0;
    public IReadOnlyList<AttaqueVM> Attaques { get; private set; } = [];
    public bool SansAttaque => _examen is not null && Attaques.Count == 0;
    public bool ADesEcarts { get; private set; }

    public bool Occupe { get => _occupe; private set => Changer(ref _occupe, value); }
    public string Etat { get => _etat; private set => Changer(ref _etat, value); }
    public string Erreur { get => _erreur; private set => Changer(ref _erreur, value); }

    public SecuriteVM()
    {
        Reglages = CatalogueReglages.Tous.Where(r => r.Groupe == CatalogueReglages.Securite).Select(r => new ReglageVM(r, _gestionnaire, EstAdmin)).ToList();
        ExaminerCommande = new CommandeAsynchrone(ExaminerAsync);
        ChercherCommande = new CommandeAsynchrone(ChercherAsync, () => !Occupe);
        RelancerEnAdminCommande = new Commande(Elevation.Relancer, () => !EstAdmin);
        ReproposerCommande = new Commande(() =>
        {
            Preferences.Modifier(p => p.SecuriteEcartee.Clear());
            Montrer();
        });
        VeilleFailles.Change += () =>
        {
            _examine = default;
            if (_affichee && !Occupe)
                _ = ExaminerAsync();
        };
    }

    public override void Activer()
    {
        _affichee = true;
        foreach (var r in Reglages)
            r.Rafraichir();
        if (!Demonstration.Active && DateTime.Now - _examine > Validite)
            _ = ExaminerAsync();
    }

    public override void Desactiver() => _affichee = false;

    private async Task ChercherAsync()
    {
        Occupe = true;
        Erreur = "";
        try
        {
            var avance = new Progress<string>(e => Etat = e);
            await VeilleFailles.MettreAJourAsync(avance);
        }
        catch (ErreurBase e) { Erreur = e.Message; }
        finally { Occupe = false; }
        await ExaminerAsync();
    }

    private async Task ExaminerAsync()
    {
        if (_charge)
            return;
        _charge = Occupe = true;
        if (_examen is null)
            Etat = "Examen de ce PC…";
        try
        {
            _examen = await Task.Run(Lire);
            _examine = DateTime.Now;
            Montrer();
            if (Touches.Any(t => !t.Logiciel.EstWindows))
                _ = ChercherPaquetsAsync();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.Security.SecurityException)
        {
            Erreur = $"Examen incomplet : {e.Message.Trim()}";
        }
        finally { _charge = Occupe = false; }
    }

    private static ExamenSecurite Lire()
    {
        var maintenant = DateTime.Now;
        var source = new BaseFailles();
        var etat = source.Etat();
        IReadOnlyDictionary<string, bool>? defender = null;
        if (ProtectionsWindows.DefenderVeille())
            try { defender = ReglagesDefender.Lire(); }
            catch (InvalidOperationException e) { Suivi.NoterErreur("Defender", e); }
        var protections = ProtectionsWindows.Examiner(maintenant);
        return new(etat, etat is null ? null : ExamenFailles.Examiner(source), FinsDeSuivi.Chercher(maintenant), protections,
            PointsFaibles.Chercher(), AttaquesBloquees.Lire(maintenant.AddDays(-JoursAttaques)), protections.First(p => p.Nom == "Antivirus").Detail, defender);
    }

    private async Task ChercherPaquetsAsync()
    {
        try { _paquets = await MisesAJour.ListerProposeesAsync(); }
        // Sans winget, les conseils restent ceux du site de l'éditeur.
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { Suivi.NoterErreur("winget", e); }
        foreach (var t in Touches)
            t.Proposer(_paquets);
    }

    /// <summary>Pour les images de la documentation : un examen inventé.</summary>
    internal void Montrer(ExamenSecurite examen, IReadOnlyList<MiseAJour> paquets)
    {
        (_examen, _paquets) = (examen, paquets);
        Montrer();
    }

    private void Montrer()
    {
        if (_examen is not { } e)
            return;
        var preferences = Preferences.Lire();
        ADesEcarts = preferences.SecuriteEcartee.Count > 0;

        var ouverts = Touches.Where(t => t.EstOuvert).Select(t => t.Logiciel.Nom).ToHashSet();
        Touches = e.Failles is null ? [] : EcartsSecurite.Filtrer(e.Failles.Touches, preferences)
            .Select(t => new LogicielToucheVM(t, x => Ecarter(EcartsSecurite.Logiciel, x.Logiciel.Nom)) { EstOuvert = ouverts.Contains(t.Nom) }).ToList();
        foreach (var t in Touches)
            t.Proposer(_paquets);
        Abandonnes = e.Abandonnes.Where(a => !EcartsSecurite.Contient(preferences, EcartsSecurite.Fin, a.Nom))
            .Select(a => new PointSecuriteVM(a.Nom, $"Plus aucun correctif depuis le {a.Fin.ToString("d MMMM yyyy", Francais)}.", Niveau.Information, a.Conseil, ecarter: () => Ecarter(EcartsSecurite.Fin, a.Nom))).ToList();
        Reconnus = e.Failles is { } f ? $"{Mots.Nombre(f.Reconnus.Count, "logiciel comparé", "logiciels comparés")} à la base. Les fiches récentes n'y sont pas toutes complètes : rien de trouvé ne veut pas dire rien à craindre." : "";
        Ignores = e.Failles is { } g ? string.Join(", ", g.Ignores) : "";
        LibelleIgnores = e.Failles is { } h ? $"{Mots.Nombre(h.Ignores.Count, "logiciel dont la base ne parle pas", "logiciels dont la base ne parle pas")}" : "";

        Protections = e.Protections.OrderBy(p => p.Niveau == Niveau.Alerte ? 0 : p.Niveau == Niveau.Information ? 1 : 2)
            .Where(p => p.Niveau == Niveau.Bon || !EcartsSecurite.Contient(preferences, EcartsSecurite.Protection, p.Nom)).Select(Protection).ToList();
        int manques = Protections.Count(p => p.EstAlerte);
        ResumeProtections = manques == 0 ? "Rien d'important ne manque." : $"{Mots.Nombre(manques, "protection manque", "protections manquent")}.";
        Defender = e.Defender is not { } reglages ? [] : ReglagesDefender.Tous.Select(r => new ReglageDefenderVM(r, reglages.GetValueOrDefault(r.Id), EstAdmin)).ToList();
        SansDefender = Defender.Count > 0 ? "" : $"{e.Antivirus} Les réglages de Microsoft Defender n'auraient aucun effet : ceux de ton antivirus sont dans sa propre fenêtre.";
        Faibles = e.Faibles.Where(p => !EcartsSecurite.Contient(preferences, EcartsSecurite.Faible, p.Titre)).Select(Faible).ToList();
        Attaques = e.Attaques.Select(a => new AttaqueVM(a)).ToList();

        int alertes = Touches.Count(t => t.EstAlerte) + manques + Faibles.Count;
        Compte = alertes == 0 ? "" : $"{alertes}";
        Etat = e.Base is { } b ? $"{b.Failles:N0} failles connues, base du {b.Fraiche.ToString("d MMMM 'à' HH:mm", Francais)}." : "";
        Signaler("");
        CommandManager.InvalidateRequerySuggested();
    }

    private void Ecarter(string genre, string nom)
    {
        EcartsSecurite.Ecarter(genre, nom);
        Montrer();
    }

    private PointSecuriteVM Protection(PointSecurite p)
    {
        Func<Task>? geste = null;
        var libelle = p.Libelle;
        if (p.Reglage.Length > 0)
        {
            libelle = "Corriger";
            geste = EstAdmin ? () => AppliquerAsync(p) : RelancerAsync;
        }
        else if (p.Lien.Length > 0)
            geste = () => { Lancement.Ouvrir(p.Lien); return Task.CompletedTask; };
        return new(p.Nom, p.Detail, p.Niveau, libelle: libelle, geste: geste, ecarter: () => Ecarter(EcartsSecurite.Protection, p.Nom));
    }

    private static Task RelancerAsync()
    {
        Elevation.Relancer();
        return Task.CompletedTask;
    }

    private async Task AppliquerAsync(PointSecurite p)
    {
        var reglage = CatalogueReglages.Tous.First(r => r.Id == p.Reglage);
        if (MessageBox.Show($"{reglage.Nom} ?\n\n{reglage.Description} {reglage.Effet}\n\nL'onglet « Renforcer » permet de revenir en arrière.", Titre, MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        _gestionnaire.Appliquer(reglage);
        foreach (var r in Reglages)
            r.Rafraichir();
        await ExaminerAsync();
    }

    private PointSecuriteVM Faible(PointFaible p)
    {
        Func<Task>? geste = null;
        if (p.Reparable)
            geste = !EstAdmin ? RelancerAsync : async () =>
            {
                if (MessageBox.Show($"Rendre {p.Chemin} et les fichiers de son dossier aux seuls administrateurs ?\n\nLe logiciel continue de marcher. S'il vient d'un éditeur que tu ne connais pas, désinstalle-le plutôt.",
                        Titre, MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
                    return;
                int repris = await Task.Run(() => Emplacement.Reprendre(p.Chemin!));
                Suivi.Noter("sécurité", $"droits repris sur {Mots.Nombre(repris, "fichier")} : {p.Chemin}");
                await ExaminerAsync();
            };
        else if (p.Chemin is not null)
            geste = () => { EnvoiCorbeille.Montrer(p.Chemin); return Task.CompletedTask; };
        return new(p.Titre, p.Detail, Niveau.Alerte, p.Conseil, p.Reparable ? "Réparer" : "Montrer", geste, () => Ecarter(EcartsSecurite.Faible, p.Titre));
    }
}
