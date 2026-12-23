using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Windows.Input;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Suggestions;
using Hygie.Coeur.Supervision;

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

/// <summary>Une semaine du PC, du lundi au dimanche.</summary>
public sealed class SemaineVM : ObservableObject
{
    private static readonly System.Globalization.CultureInfo Francais = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");

    private DateTime _lundi = BilanSemaine.Lundi(DateTime.Today);
    private DateTime _premiere = BilanSemaine.Lundi(DateTime.Today);
    private IReadOnlyList<PartieBilanVM> _parties = [];
    private string _resume = "";
    private int _demande;

    public string Nom
    {
        get
        {
            var dimanche = _lundi.AddDays(6);
            return DateTime.Today <= dimanche ? "Cette semaine"
                : $"Semaine du {_lundi.ToString(_lundi.Month == dimanche.Month ? "%d" : "d MMMM", Francais)} au {dimanche.ToString("d MMMM", Francais)}";
        }
    }

    public IReadOnlyList<PartieBilanVM> Parties { get => _parties; private set => Changer(ref _parties, value); }
    public string Resume { get => _resume; private set => Changer(ref _resume, value); }

    public ICommand PrecedenteCommande { get; }
    public ICommand SuivanteCommande { get; }

    public SemaineVM()
    {
        PrecedenteCommande = new Commande(() => Aller(-7), () => _lundi > _premiere);
        SuivanteCommande = new Commande(() => Aller(7), () => _lundi.AddDays(7) <= DateTime.Today);
    }

    private void Aller(int jours)
    {
        _lundi = _lundi.AddDays(jours);
        Charger();
    }

    // Sans tâche rendue : une erreur imprévue remonte à l'application au lieu de se perdre.
    public async void Charger()
    {
        int demande = ++_demande;
        var lundi = _lundi;
        Signaler(nameof(Nom));
        try
        {
            var (parties, premiere) = await Task.Run(() =>
            {
                var evenements = Ronde.Journal.Lire(DateTime.Today.AddYears(-1));
                var releves = Demonstration.Active ? Demonstration.Releves() : RelevesEspace.Lire();
                return (BilanSemaine.Etablir(lundi, evenements, Historique.Lire(), ConnexionVM.Lire().Coupures, releves), evenements.LastOrDefault()?.Date);
            });
            // Deux clics rapides : seule la dernière semaine demandée s'affiche.
            if (demande != _demande)
                return;
            _premiere = BilanSemaine.Lundi(premiere ?? DateTime.Today);
            Parties = parties.Select(p => new PartieBilanVM(p.Titre, p.Lignes.Select(l => new LigneBilanVM(l)).ToList())).ToList();
            Resume = premiere is null ? "Rien encore : ce bilan se fait avec ce que la supervision note."
                : parties.Count == 0 ? "Rien de noté cette semaine-là."
                : parties.Any(p => p.Lignes.Any(l => l.Gravite != Gravite.Information)) ? "" : "Rien ne demande ton attention.";
            CommandManager.InvalidateRequerySuggested();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or EventLogException)
        {
            Resume = $"Bilan impossible pour l'instant : {e.Message}";
        }
    }
}
