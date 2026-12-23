using System.Collections.ObjectModel;
using System.IO;
using System.Net.Http;
using System.Windows.Input;
using Hygie.Coeur.Reseau;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed record LigneDebitVM(ResultatDebit Resultat)
{
    public string Date => $"{Resultat.Date:dd/MM HH:mm}";
    public string Descente => HistoriqueDebit.Mbits(Resultat.Descente);
    public string Montee => HistoriqueDebit.Mbits(Resultat.Montee);
    public string Latence => $"{Resultat.Latence:0} ms";
    public string Liaison => Resultat.Liaison;
}

public sealed record LigneConsommationVM(Consommation Consommation, double Part)
{
    public string Nom => Consommation.Nom;
    public string Detail => $"{FormatTaille.Texte(Consommation.Recus)} reçus, {FormatTaille.Texte(Consommation.Envoyes)} envoyés";
    public string Chemin => Consommation.Chemin;
}

/// <summary>
/// Page Internet : ce que la connexion donne vraiment, qui s'en sert, et ce qui la prend en fond. Rien ne part sur
/// Internet sans un clic sur « Lancer le test ».
/// </summary>
public sealed class InternetVM : Section
{
    private bool _enCours;
    private string _etape = "";
    private double _progression;
    private ResultatDebit? _dernier;
    private string _message = "";
    private ChoixDuree _periode;
    private EtatDistribution? _distribution;
    private EtatAntenne? _antenne;
    private bool _consommationLue;
    private CancellationTokenSource? _annulation;

    public override string Titre => "Internet";
    public override string Icone => "\uE774";

    public ObservableCollection<string> Avis { get; } = [];
    public ObservableCollection<LigneDebitVM> Historique { get; } = [];
    public ObservableCollection<LigneConsommationVM> Consommations { get; } = [];
    public ObservableCollection<string> Conseils { get; } = [];

    public IReadOnlyList<ChoixDuree> Periodes { get; } = [new("24 heures", 1), new("7 jours", 7), new("30 jours", 30)];

    public ICommand TesterCommande { get; }
    public ICommand ArreterCommande { get; }
    public ICommand LimiterCommande { get; }
    public ICommand ParametresDebitCommande { get; }
    public ICommand UtilisationCommande { get; }

    public InternetVM()
    {
        _periode = Periodes[2];
        TesterCommande = new CommandeAsynchrone(TesterAsync, () => !EnCours);
        ArreterCommande = new Commande(() => _annulation?.Cancel(), () => EnCours);
        LimiterCommande = new Commande(Limiter, () => _distribution is { VersInternet: true, ParRegle: false });
        ParametresDebitCommande = new Commande(() => Lancement.Ouvrir("ms-settings:delivery-optimization-advanced", ""));
        UtilisationCommande = new Commande(() => Lancement.Ouvrir("ms-settings:datausage", ""));
    }

    public override void Activer()
    {
        ChargerHistorique();
        if (!_consommationLue)
            _ = ChargerAsync();
    }

    public bool EnCours
    {
        get => _enCours;
        private set => Changer(ref _enCours, value);
    }

    public string Etape
    {
        get => _etape;
        private set => Changer(ref _etape, value);
    }

    public double Progression
    {
        get => _progression;
        private set => Changer(ref _progression, value);
    }

    public string Message
    {
        get => _message;
        private set => Changer(ref _message, value);
    }

    public bool AResultat => _dernier is not null;
    public bool AHistorique => Historique.Count > 0;
    public string Descente => _dernier is { } r ? HistoriqueDebit.Mbits(r.Descente) : "";
    public string Montee => _dernier is { } r ? HistoriqueDebit.Mbits(r.Montee) : "";
    public string Latence => _dernier is { } r ? $"{r.Latence:0} ms" : "";
    public string LatenceEnCharge => _dernier is { } r ? $"{r.LatenceEnCharge:0} ms" : "";
    public string Gigue => _dernier is { } r ? $"variation {r.Gigue:0} ms" : "";
    public string DetailTest => _dernier is not { } r ? ""
        : $"Le {r.Date:dd/MM à HH:mm}, par {(r.Liaison.Length == 0 ? "une liaison inconnue" : r.Liaison)}"
          + (r.Serveur.Length == 0 ? "" : $", serveur de {HistoriqueDebit.Lieu(r.Serveur)}") + $". Le test a échangé {FormatTaille.Texte(r.Octets)}.";

    public ChoixDuree Periode
    {
        get => _periode;
        set
        {
            if (Changer(ref _periode, value))
                _ = ChargerConsommationAsync();
        }
    }

    public string Distribution => _distribution is not { } d ? "Windows ne dit pas comment il partage ses mises à jour."
        : d.Texte + (d.EnvoyesInternet + d.EnvoyesLocal > 0 ? $" Ce mois-ci : {FormatTaille.Texte(d.EnvoyesInternet)} envoyés sur Internet, {FormatTaille.Texte(d.EnvoyesLocal)} à la maison." : "")
          + (d.ParRegle ? " Ce réglage est imposé par ton administrateur." : "");

    public bool PeutLimiter => _distribution is { VersInternet: true, ParRegle: false };

    public bool AAntenne => _antenne is not null;
    public string Antenne => _antenne is not { } a ? ""
        : string.Join(", ", new[]
        {
            a.Masque is { } m ? $"{m:P0} du ciel vu masqué" : null,
            a.Latence is { } l ? $"{l:0} ms jusqu'à Starlink" : null,
            a.Pertes is { } p ? $"{p:P1} de pertes" : null,
        }.OfType<string>()) is { Length: > 0 } t ? $"Antenne Starlink : {t}." : "Antenne Starlink : rien de mesuré pour l'instant.";
    public string ConseilAntenne => _antenne?.Masque is >= 0.05
        ? "Un obstacle coupe le signal par moments : de courtes coupures, même quand le débit est bon. L'application Starlink montre où, dans « Vérifier les obstructions »."
        : "";

    private void ChargerHistorique()
    {
        var lus = Demonstration.Active ? Demonstration.Debits() : HistoriqueDebit.Lire();
        Historique.Clear();
        foreach (var r in lus.Reverse().Take(12))
            Historique.Add(new(r));
        Signaler(nameof(AHistorique));
        if (_dernier is null && lus.Count > 0)
            Montrer(lus[^1], lus);
    }

    private void Montrer(ResultatDebit r, IReadOnlyList<ResultatDebit> tous)
    {
        _dernier = r;
        Avis.Clear();
        long? lien = Demonstration.Active ? null : Hygie.Coeur.Optimisation.Diagnostic.LiensFilaires().Select(l => (long?)l.Debit).Min();
        foreach (var a in HistoriqueDebit.Avis(r, tous, lien))
            Avis.Add(a);
        foreach (var nom in new[] { nameof(AResultat), nameof(Descente), nameof(Montee), nameof(Latence), nameof(LatenceEnCharge), nameof(Gigue), nameof(DetailTest) })
            Signaler(nom);
    }

    private async Task ChargerAsync()
    {
        _consommationLue = true;
        await ChargerConsommationAsync();
        if (Demonstration.Active)
            (_distribution, _antenne) = (Demonstration.Distribution(), Demonstration.Antenne());
        else
            (_distribution, _antenne) = await Task.Run(() =>
            {
                var lectures = new Lectures("internet");
                return (lectures.Essayer<EtatDistribution?>("le partage des mises à jour", () => Coeur.Reseau.Distribution.Lire(), null),
                    lectures.Essayer<EtatAntenne?>("l'antenne", LireAntenne, null));
            });
        foreach (var nom in new[] { nameof(Distribution), nameof(PeutLimiter), nameof(AAntenne), nameof(Antenne), nameof(ConseilAntenne) })
            Signaler(nom);
        CommandManager.InvalidateRequerySuggested();
    }

    private static EtatAntenne? LireAntenne()
    {
        if (!AntenneStarlink.EstConnue)
            return null;
        using var antenne = new AntenneStarlink();
        return antenne.Lire();
    }

    private async Task ChargerConsommationAsync()
    {
        IReadOnlyList<Consommation> lignes;
        try
        {
            lignes = Demonstration.Active ? Demonstration.Consommations(_periode.Valeur)
                : await ConsommationReseau.LireAsync(TimeSpan.FromDays(_periode.Valeur), CancellationToken.None);
        }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            lignes = [];
        }
        Consommations.Clear();
        long max = lignes.Count == 0 ? 1 : Math.Max(1, lignes[0].Total);
        foreach (var l in lignes.Take(15))
            Consommations.Add(new(l, 100.0 * l.Total / max));
        Conseils.Clear();
        foreach (var c in ConsommationReseau.Conseils(lignes))
            Conseils.Add(c);
    }

    private async Task TesterAsync()
    {
        // Un essai automatique ne consomme pas la connexion de la maison.
        if (Demonstration.Active || Produit.DonneesDEssai)
        {
            Message = "Données d'essai : pas de test.";
            return;
        }
        _annulation = new CancellationTokenSource();
        EnCours = true;
        Message = "";
        Progression = 0;
        Etape = "Latence…";
        var avance = new Progress<EtapeDebit>(e =>
        {
            Progression = 100 * e.Part;
            Etape = e.Etape == "Latence" ? $"Latence : {e.Valeur:0} ms" : $"{e.Etape} : {HistoriqueDebit.Mbits(e.Valeur)}";
        });
        try
        {
            var jeton = _annulation.Token;
            var r = await Task.Run(() => TestDebit.MesurerAsync(null, DureesDebit.Normales, avance, jeton));
            HistoriqueDebit.Ajouter(r);
            Suivi.Noter("débit", $"{r.Descente} / {r.Montee} Mbit/s, {r.Latence} ms ({r.Liaison}, {r.Serveur})");
            _dernier = null;
            ChargerHistorique();
        }
        catch (OperationCanceledException) when (_annulation.IsCancellationRequested) { Message = "Test arrêté."; }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException)
        {
            Message = $"Le test n'a pas abouti : {e.Message}";
        }
        finally
        {
            EnCours = false;
            Etape = "";
            _annulation.Dispose();
            _annulation = null;
        }
    }

    private void Limiter()
    {
        if (!Privileges.EstAdministrateur())
        {
            Message = "Ce réglage de Windows demande d'ouvrir Hygie en administrateur.";
            return;
        }
        Message = Coeur.Reseau.Distribution.LimiterAuReseauLocal() ?? "Fait : Windows n'échange plus ses mises à jour qu'avec les PC de la maison.";
        _distribution = Coeur.Reseau.Distribution.Lire();
        Signaler(nameof(Distribution));
        Signaler(nameof(PeutLimiter));
        CommandManager.InvalidateRequerySuggested();
    }
}
