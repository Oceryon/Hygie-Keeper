using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Windows.Input;
using Hygie.Coeur.Supervision;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed class CoupureVM(CoupurePassee c)
{
    public DateTime Debut => c.Debut;
    public string Duree => SondeCoupures.Precise(c.Duree);
    public long Ticks => c.Duree.Ticks;
    public string Nom => c.Nom;
    public string Cause => c.Cause;
    public string Lieu => c.Lieu.Length == 0 ? "inconnu" : c.Lieu;
    public string Relais => c.Relais.Length == 0 ? "aucun" : c.Relais.Trim('«', '»', ' ');

    public override string ToString() => $"{Debut:dd/MM/yyyy HH:mm}, {Duree}";
}

/// <summary>Les coupures d'Internet, jour par jour ou mois par mois, et de quoi les montrer au fournisseur.</summary>
public sealed class ConnexionVM : ObservableObject
{
    private const int Annee = 365;
    private static readonly System.Globalization.CultureInfo Francais = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");

    private IReadOnlyList<CoupurePassee> _toutes = [], _montrees = [];
    private ChoixVM _periode;
    private DateTime? _depuis;
    private IReadOnlyList<CoupureVM> _lignes = [];
    private IReadOnlyList<BarreVM> _barres = [];
    private string _message = "";
    private bool _charge, _seulementLigne;

    public IReadOnlyList<ChoixVM> Periodes { get; } = [new("7 jours", 7), new("30 jours", 30), new("1 an", Annee)];
    public ChoixVM Periode { get => _periode; set { if (Changer(ref _periode, value)) Montrer(); } }

    public IReadOnlyList<CoupureVM> Lignes { get => _lignes; private set => Changer(ref _lignes, value); }
    public IReadOnlyList<BarreVM> Barres { get => _barres; private set => Changer(ref _barres, value); }
    public string Message { get => _message; private set => Changer(ref _message, value); }

    public string Nombre { get; private set; } = "";
    public string Jours { get; private set; } = "";
    public string Total { get; private set; } = "";
    public string SansRelais { get; private set; } = "";
    public string PlusLongue { get; private set; } = "";
    public string DatePlusLongue { get; private set; } = "";
    public string Causes { get; private set; } = "";
    public string Lieux { get; private set; } = "";

    /// <summary>Un fournisseur n'a que faire d'un Wi-Fi trop loin : on ne lui envoie que ce qui le regarde.</summary>
    public bool SeulementLigne { get => _seulementLigne; set { if (Changer(ref _seulementLigne, value)) Montrer(); } }
    public bool LieuxConnus => _seulementLigne || _toutes.Any(c => c.Lieu.Length > 0);
    public string TitreBarres { get; private set; } = "";
    public string Origine { get; private set; } = "";

    public ICommand CopierCommande { get; }

    public ConnexionVM()
    {
        _periode = Periodes[1];
        CopierCommande = new Commande(() => Message = PressePapiers.Copier(HistoriqueConnexion.Releve(_montrees, Debut, DateTime.Today))
            ? "Relevé copié : colle-le dans un message à ton fournisseur." : "Le presse-papiers est occupé par un autre programme : recommence.", () => _montrees.Count > 0);
    }

    private DateTime Debut => Periode.Valeur == Annee ? new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-11) : DateTime.Today.AddDays(1 - Periode.Valeur);

    /// <summary>Tout ce qui est connu, complété par ce que Windows a encore en mémoire, et le premier instant qu'on en sait.</summary>
    public static (IReadOnlyList<CoupurePassee> Coupures, DateTime? Depuis) Lire()
    {
        if (Demonstration.Active)
            return (Demonstration.Coupures(), DateTime.Today.AddMonths(-14));
        var passages = new JournalConnexions(() => true).Depuis(DateTime.Now.AddYears(-2));
        var coupures = HistoriqueConnexion.Completer(passages);
        return (coupures, new[] { passages.FirstOrDefault()?.Quand, coupures.FirstOrDefault()?.Debut }.Min());
    }

    // Sans tâche rendue : une erreur imprévue remonte à l'application au lieu de se perdre.
    public async void Charger()
    {
        if (_charge)
            return;
        _charge = true;
        try
        {
            (_toutes, _depuis) = await Task.Run(Lire);
            Message = "";
            Montrer();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or EventLogException)
        {
            Message = $"Historique illisible pour l'instant : {e.Message}";
        }
        finally { _charge = false; }
    }

    private void Montrer()
    {
        var debut = Debut;
        _montrees = _toutes.Where(c => c.Debut >= debut && (!SeulementLigne || c.Lieu == LieuPanne.Ligne)).ToList();
        Lignes = _montrees.OrderByDescending(c => c.Debut).Select(c => new CoupureVM(c)).ToList();

        var longue = _montrees.MaxBy(c => c.Duree);
        var seules = _montrees.Where(c => c.Relais.Length == 0).ToList();
        Nombre = $"{_montrees.Count:N0}";
        Jours = longue is null ? "aucun jour touché" : $"sur {Mots.Nombre(_montrees.Select(c => c.Debut.Date).Distinct().Count(), "jour")}";
        Total = SondeCoupures.Precise(HistoriqueConnexion.Total(_montrees));
        SansRelais = longue is null ? "" : seules.Count == _montrees.Count ? "sans aucun relais" : $"dont {SondeCoupures.Precise(HistoriqueConnexion.Total(seules))} sans relais";
        PlusLongue = longue is null ? "aucune" : SondeCoupures.Precise(longue.Duree);
        DatePlusLongue = longue?.Debut.ToString("'le' d MMMM 'à' HH:mm", Francais) ?? "";
        Causes = HistoriqueConnexion.Causes(_montrees);
        Lieux = HistoriqueConnexion.Lieux(_montrees);
        TitreBarres = Periode.Valeur == Annee ? "Temps de coupure par mois" : "Temps de coupure par jour";
        Origine = (_depuis is { } d ? $"Connu depuis le {d.ToString("d MMMM yyyy", Francais)}. " : "")
            + "L'heure et la durée viennent du journal de Windows"
            + (AntenneStarlink.EstConnue ? " ; la cause, de l'antenne Starlink interrogée sur le moment, donc seulement quand Hygie tournait" : "")
            + " ; le lieu, de ta box, à qui Hygie demande si elle répond pendant la coupure"
            + ". Un câble débranché ou un PC éteint ne comptent pas.";
        Barres = Dessiner(debut);
        foreach (var nom in (string[])[nameof(Nombre), nameof(Jours), nameof(Total), nameof(SansRelais), nameof(PlusLongue), nameof(DatePlusLongue), nameof(Causes), nameof(Lieux), nameof(LieuxConnus), nameof(TitreBarres), nameof(Origine)])
            Signaler(nom);
        CommandManager.InvalidateRequerySuggested();
    }

    private List<BarreVM> Dessiner(DateTime debut)
    {
        bool parMois = Periode.Valeur == Annee;
        var debuts = Enumerable.Range(0, parMois ? 12 : Periode.Valeur).Select(i => parMois ? debut.AddMonths(i) : debut.AddDays(i)).ToList();
        var tranches = HistoriqueConnexion.Trancher(_montrees, debuts);
        var haut = tranches.Max(t => t.Duree);
        bool ecrit = false;
        return tranches.Select(t =>
        {
            bool premier = !ecrit && haut > TimeSpan.Zero && t.Duree == haut;
            ecrit |= premier;
            var duree = SondeCoupures.Precise(t.Duree);
            return new BarreVM(t.Debut.ToString(parMois ? "MMM" : Periode.Valeur == 7 ? "ddd d" : "%d", Francais).TrimEnd('.'),
                $"{t.Debut.ToString(parMois ? "MMMM yyyy" : "dddd d MMMM", Francais)} : {(t.Nombre == 0 ? "aucune coupure" : $"{Mots.Nombre(t.Nombre, "coupure")}, {duree}")}",
                haut == TimeSpan.Zero ? 0 : t.Duree / haut, premier ? duree : "");
        }).ToList();
    }
}
