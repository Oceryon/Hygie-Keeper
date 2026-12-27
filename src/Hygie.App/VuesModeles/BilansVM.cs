using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Windows.Input;
using Hygie.Coeur.Entretien;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Suggestions;
using Hygie.Coeur.Supervision;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed class LigneBilanVM(LigneBilan ligne)
{
    public string Titre => ligne.Titre;
    public string Detail => ligne.Detail;
    public string Page => ligne.Page;
    public string NomPage => FenetrePrincipaleVM.Courante?.Nommer(Page) ?? Page;
    public bool AUnePage => ligne.Page.Length > 0;
    public bool EstAttention => ligne.Gravite == Gravite.Attention;
    public bool EstAlerte => ligne.Gravite == Gravite.Alerte;
    public ICommand AllerCommande { get; } = new Commande(() => FenetrePrincipaleVM.Courante?.Aller(ligne.Page));

    public override string ToString() => $"{Titre}. {Detail}";
}

public sealed record PartieBilanVM(string Titre, IReadOnlyList<LigneBilanVM> Lignes);

/// <summary>Une période du PC, que l'on feuillette : la semaine ou le mois.</summary>
public abstract class BilanVM : ObservableObject
{
    private IReadOnlyList<PartieBilanVM> _parties = [];
    private string _resume = "";
    private string _message = "";
    private int _demande;

    /// <summary>Premier jour de la période montrée, et de la plus ancienne dont il reste quelque chose.</summary>
    protected DateTime Debut { get; private set; }
    private DateTime _premiere;

    protected abstract DateTime DebutDe(DateTime jour);
    protected abstract DateTime Decaler(DateTime debut, int nombre);

    /// <summary>Hors du fil de la fenêtre : les parties, et ce qu'il faut faire s'il y a lieu.</summary>
    protected abstract (IReadOnlyList<PartieBilan> Parties, LigneBilan? AFaire) Etablir(DateTime debut, IReadOnlyList<Evenement> evenements);

    public abstract string Nom { get; }
    public abstract string Avant { get; }
    public abstract string Apres { get; }
    protected abstract string Vide { get; }

    public IReadOnlyList<PartieBilanVM> Parties { get => _parties; private set => Changer(ref _parties, value); }
    public string Resume { get => _resume; protected set => Changer(ref _resume, value); }
    public string Message { get => _message; protected set => Changer(ref _message, value); }

    public ICommand PrecedenteCommande { get; }
    public ICommand SuivanteCommande { get; }

    protected BilanVM(DateTime debut)
    {
        (Debut, _premiere) = (debut, debut);
        PrecedenteCommande = new Commande(() => Aller(-1), () => Debut > _premiere);
        SuivanteCommande = new Commande(() => Aller(1), () => Decaler(Debut, 1) <= DateTime.Today);
    }

    private void Aller(int nombre)
    {
        Debut = Decaler(Debut, nombre);
        Message = "";
        Charger();
    }

    // Sans tâche rendue : une erreur imprévue remonte à l'application au lieu de se perdre.
    public async void Charger()
    {
        int demande = ++_demande;
        var debut = Debut;
        Signaler(nameof(Nom));
        try
        {
            var (parties, aFaire, premiere) = await Task.Run(() =>
            {
                var evenements = Ronde.Journal.Lire(DateTime.Today.AddYears(-1));
                var bilan = Etablir(debut, evenements);
                return (bilan.Parties, bilan.AFaire, evenements.LastOrDefault()?.Date);
            });
            // Deux clics rapides : seule la dernière période demandée s'affiche.
            if (demande != _demande)
                return;
            _premiere = DebutDe(premiere ?? DateTime.Today);
            Parties = parties.Select(p => new PartieBilanVM(p.Titre, p.Lignes.Select(l => new LigneBilanVM(l)).ToList())).ToList();
            Resume = premiere is null && parties.Count == 0 ? "Rien encore : ce bilan se fait avec ce que la supervision note."
                : parties.Count == 0 ? Vide : Conclure(parties, aFaire, premiere);
            Signaler("");
            CommandManager.InvalidateRequerySuggested();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or EventLogException)
        {
            Resume = $"Bilan impossible pour l'instant : {e.Message}";
        }
    }

    protected virtual string Conclure(IReadOnlyList<PartieBilan> parties, LigneBilan? aFaire, DateTime? premiere) =>
        parties.Any(p => p.Lignes.Any(l => l.Gravite != Gravite.Information)) ? "" : "Rien ne demande ton attention.";
}

/// <summary>Une semaine du PC, du lundi au dimanche.</summary>
public sealed class SemaineVM() : BilanVM(BilanSemaine.Lundi(DateTime.Today))
{
    private static readonly System.Globalization.CultureInfo Francais = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");

    protected override DateTime DebutDe(DateTime jour) => BilanSemaine.Lundi(jour);
    protected override DateTime Decaler(DateTime debut, int nombre) => debut.AddDays(7 * nombre);

    public override string Nom
    {
        get
        {
            var dimanche = Debut.AddDays(6);
            return DateTime.Today <= dimanche ? "Cette semaine"
                : $"Semaine du {Debut.ToString(Debut.Month == dimanche.Month ? "%d" : "d MMMM", Francais)} au {dimanche.ToString("d MMMM", Francais)}";
        }
    }

    public override string Avant => "Semaine d'avant";
    public override string Apres => "Semaine d'après";
    protected override string Vide => "Rien de noté cette semaine-là.";

    protected override (IReadOnlyList<PartieBilan>, LigneBilan?) Etablir(DateTime debut, IReadOnlyList<Evenement> evenements) =>
        (BilanSemaine.Etablir(debut, evenements, Historique.Lire(), ConnexionVM.Lire().Coupures, Demonstration.Active ? Demonstration.Releves() : RelevesEspace.Lire()), null);
}

/// <summary>Le rapport du mois : ce qui a changé, et la seule chose à faire.</summary>
public sealed class MoisVM : BilanVM
{
    /// <summary>Un par mois feuilleté : deux lectures lancées de près ne se mélangent pas.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<DateTime, RapportMois> _rapports = [];

    private RapportMois? Rapport => _rapports.GetValueOrDefault(Debut);

    public MoisVM() : base(RapportMois.ParDefaut(DateTime.Today)) =>
        CopierCommande = new Commande(() => Message = PressePapiers.Copier(Rapport!.Texte(DateTime.Now)) ? "Rapport copié." : "Le presse-papiers est occupé par un autre programme : recommence.", () => Rapport is not null);

    protected override DateTime DebutDe(DateTime jour) => RapportMois.Premier(jour);
    protected override DateTime Decaler(DateTime debut, int nombre) => debut.AddMonths(nombre);

    public override string Nom => RapportMois.Nommer(Debut) is var nom ? char.ToUpper(nom[0]) + nom[1..] : "";
    public override string Avant => "Mois d'avant";
    public override string Apres => "Mois d'après";
    protected override string Vide => "Rien de noté ce mois-là.";

    public ICommand CopierCommande { get; }

    /// <summary>Vrai pour ce mois-ci et le précédent : au-delà, « à faire » ne voudrait plus rien dire.</summary>
    public bool EstRecent => Rapport is not null && Debut >= RapportMois.Premier(DateTime.Today).AddMonths(-1);
    public bool RienAFaire => EstRecent && Rapport!.AFaire is null;
    public LigneBilanVM? AFaire => EstRecent && Rapport!.AFaire is { } l ? new(l) : null;

    public bool Annoncer
    {
        get => Preferences.Lire().AnnoncerRapport;
        set => Preferences.Modifier(p => p.AnnoncerRapport = value);
    }

    protected override (IReadOnlyList<PartieBilan>, LigneBilan?) Etablir(DateTime debut, IReadOnlyList<Evenement> evenements)
    {
        IReadOnlyList<Plantage> plantages = [];
        // Sans les journaux de Windows, le reste du rapport se lit quand même.
        try { plantages = Demonstration.Active ? Demonstration.Plantages() : Plantages.Lire(debut); }
        catch (Exception e) when (e is EventLogException or UnauthorizedAccessException) { Suivi.NoterErreur("rapport", e); }
        var rapport = RapportMois.Etablir(debut, new(evenements, Historique.Lire(), ConnexionVM.Lire().Coupures, Demonstration.Active ? Demonstration.Releves() : RelevesEspace.Lire(), plantages,
            Demonstration.Active ? Demonstration.Disques : DisquesPleins.Lister(), [.. Preferences.Lire().Sauvegardes], DerniereVerification.Lire()), DateTime.Now);
        _rapports[debut] = rapport;
        return (rapport.Parties, rapport.AFaire);
    }

    protected override string Conclure(IReadOnlyList<PartieBilan> parties, LigneBilan? aFaire, DateTime? premiere) =>
        premiere is { } p && p > Debut.AddDays(1) ? $"Le journal de supervision commence le {p:dd/MM} : ce qui précède n'y est pas." : "";
}

/// <summary>Une notification par mois, au plus, quand le rapport du mois passé est prêt.</summary>
internal static class AnnonceRapport
{
    public const string Page = "Supervision › Mois";
    private static System.Windows.Threading.DispatcherTimer? _minuteur;

    public static void Demarrer()
    {
        _minuteur = new() { Interval = TimeSpan.FromMinutes(10) };
        _minuteur.Tick += (_, _) =>
        {
            _minuteur.Interval = TimeSpan.FromHours(3);
            var p = Preferences.Lire();
            // Pas encore un mois à raconter : l'annonce commencera le mois prochain.
            var mois = p.RapportAnnonce is null ? RapportMois.ParDefaut(DateTime.Today) : RapportMois.AAnnoncer(DateTime.Today, p.RapportAnnonce);
            if (mois is null)
                return;
            Preferences.Modifier(x => x.RapportAnnonce = mois);
            if (p.RapportAnnonce is not null && p.AnnoncerRapport)
                Notification.Afficher($"Le rapport de ton PC pour {RapportMois.Nommer(mois.Value)} est prêt", "Ce qui a changé, et la seule chose à faire s'il y en a une.", Page);
        };
        _minuteur.Start();
    }

    public static void Arreter() => _minuteur?.Stop();
}
