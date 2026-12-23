using System.Collections.ObjectModel;
using System.Management;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed record ProgrammeActifVM(string Nom, string Processus, string Cpu, string Memoire, string Instances, string? Chemin)
{
    public ICommand MontrerCommande { get; } = new Commande(() => EnvoiCorbeille.Montrer(Chemin!), () => Chemin is not null);
}

public sealed record DisqueVM(string Nom, string Detail, string Sante, bool Alerte, string Compteurs);

public sealed record CauseLenteurVM(CauseLenteur Cause)
{
    public string Titre => Cause.Titre;
    public string Detail => Cause.Detail;
    public string Conseil => Cause.Conseil;
    public bool EstAlerte => Cause.Niveau == Hygie.Coeur.Optimisation.Niveau.Alerte;
    public string Page => Cause.Page;
    public string NomPage => FenetrePrincipaleVM.Courante?.Nommer(Page) ?? Page;
    public bool AUnePage => Page.Length > 0;
    public bool AUnChemin => Cause.Chemin is not null;
    public ICommand AllerCommande { get; } = new Commande(() => FenetrePrincipaleVM.Courante?.Aller(Cause.Page));
    public ICommand MontrerCommande { get; } = new Commande(() => EnvoiCorbeille.Montrer(Cause.Chemin!), () => Cause.Chemin is not null);

    /// <summary>Lu par les lecteurs d'écran.</summary>
    public override string ToString() => $"{Titre}. {Detail} {Conseil}";
}

/// <summary>« Pourquoi c'est lent, là ? » : trente secondes d'observation, puis le nom du coupable.</summary>
public sealed class LenteurVM : ObservableObject
{
    private int _seconde;
    private bool _enCours;
    private string _verdict = "";
    private CancellationTokenSource? _annulation;

    public ObservableCollection<CauseLenteurVM> Causes { get; } = [];
    public ICommand ObserverCommande { get; }
    public ICommand ArreterCommande { get; }
    public ICommand GestionnaireCommande { get; } = new Commande(() => Lancement.Ouvrir(OutilsWindows.Chemin("taskmgr.exe")));

    public LenteurVM()
    {
        ObserverCommande = new CommandeAsynchrone(ObserverAsync, () => !EnCours);
        ArreterCommande = new Commande(() => _annulation?.Cancel(), () => EnCours);
    }

    public int Seconde
    {
        get => _seconde;
        private set
        {
            if (Changer(ref _seconde, value))
                Signaler(nameof(Reste));
        }
    }

    public int Duree => Lenteur.Secondes;
    public string Reste => $"Encore {Mots.Nombre(Lenteur.Secondes - Seconde, "seconde")}. Continue ce que tu faisais : c'est ce moment-là qu'il faut voir.";

    public bool EnCours
    {
        get => _enCours;
        private set => Changer(ref _enCours, value);
    }

    public string Verdict
    {
        get => _verdict;
        private set
        {
            if (Changer(ref _verdict, value))
                Signaler(nameof(AUnVerdict));
        }
    }

    public bool AUnVerdict => Verdict.Length > 0;

    private async Task ObserverAsync()
    {
        Causes.Clear();
        Verdict = "";
        Seconde = 0;
        if (Demonstration.Active)
        {
            Montrer(Demonstration.PcLent());
            return;
        }
        _annulation = new();
        EnCours = true;
        try
        {
            var jeton = _annulation.Token;
            var avance = new Progress<int>(s => Seconde = s);
            Montrer(await Task.Run(() => Lenteur.ObserverAsync(avance, jeton)));
            if (Application.Current.MainWindow is not { IsActive: true })
                Notification.Afficher("Pourquoi c'est lent", Causes.Count == 0 ? "Rien ne ralentit le PC en ce moment." : string.Join(". ", Causes.Take(3).Select(c => c.Titre)) + ".", "Supervision › En direct");
        }
        catch (OperationCanceledException) { Verdict = "Observation arrêtée."; }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            Suivi.NoterErreur("lenteur", e);
            Verdict = $"Windows n'a pas donné ses mesures : {e.Message.Trim()}";
        }
        finally
        {
            EnCours = false;
            _annulation.Dispose();
            _annulation = null;
        }
    }

    internal void Montrer(ObservationLenteur o)
    {
        Causes.Clear();
        foreach (var c in Lenteur.Juger(o))
            Causes.Add(new(c));
        Suivi.Noter("lenteur", $"{Lenteur.Resume(o)} {string.Join(" ; ", Causes.Select(c => c.Titre))}");
        Verdict = (Causes.Count == 0 ? "Rien ne ralentit le PC en ce moment. Relance l'observation au moment où ça rame : trente secondes plus tard, ce sera peut-être passé. " : "") + Lenteur.Resume(o);
    }
}

/// <summary>L'état du PC à l'instant, mesuré tant qu'on le regarde.</summary>
public sealed class EnDirectVM : ObservableObject
{
    private readonly Moniteur _moniteur = new();
    private readonly IdentitesProgrammes _identites = new();
    private readonly DispatcherTimer _minuteur = new() { Interval = TimeSpan.FromSeconds(2) };
    private bool _mesureEnCours;
    private double _cpu;
    private double _memoirePart;
    private string _memoireTexte = "";
    private bool _disquesCharges;
    private IReadOnlyList<double> _cpuPasse = [], _memoirePasse = [], _recuPasse = [];
    private readonly DebitReseau _reseau = new();
    private string _reseauTexte = "";
    private long _derniereMesure;
    private const double Giga = 1L << 30;
    private string _reseauEnvoi = "";

    public LenteurVM Lenteur { get; } = new();
    public bool EstAdmin { get; } = Privileges.EstAdministrateur();
    public ObservableCollection<ProgrammeActifVM> Programmes { get; } = [];
    public ObservableCollection<DisqueVM> Disques { get; } = [];
    public ICommand RelancerEnAdminCommande { get; }
    public double Cpu
    {
        get => _cpu;
        private set
        {
            if (Changer(ref _cpu, value))
                Signaler(nameof(CpuTexte));
        }
    }

    /// <summary>Mesures gardées pour les courbes : trois minutes, une toutes les deux secondes.</summary>
    public const int Mesures = 90;

    public IReadOnlyList<double> CpuPasse { get => _cpuPasse; private set => Changer(ref _cpuPasse, value); }
    public IReadOnlyList<double> MemoirePasse { get => _memoirePasse; private set => Changer(ref _memoirePasse, value); }

    /// <summary>Octets reçus par seconde, toutes cartes réseau réunies.</summary>
    public IReadOnlyList<double> RecuPasse { get => _recuPasse; private set => Changer(ref _recuPasse, value); }
    public string ReseauTexte { get => _reseauTexte; private set => Changer(ref _reseauTexte, value); }
    public string ReseauEnvoi { get => _reseauEnvoi; private set => Changer(ref _reseauEnvoi, value); }

    private static IReadOnlyList<double> Suivante(IReadOnlyList<double> passe, double valeur) => [.. passe.Skip(Math.Max(0, passe.Count - Mesures + 1)), valeur];

    public string CpuTexte => $"{_cpu:N0} %";

    public double MemoirePart
    {
        get => _memoirePart;
        private set => Changer(ref _memoirePart, value);
    }

    public string MemoireTexte
    {
        get => _memoireTexte;
        private set => Changer(ref _memoireTexte, value);
    }

    public EnDirectVM()
    {
        _minuteur.Tick += async (_, _) => await MesurerAsync();
        RelancerEnAdminCommande = new Commande(Elevation.Relancer, () => !EstAdmin);
    }

    public void Activer()
    {
        if (Demonstration.Active)
        {
            Inventer(Demonstration.PcLent());
            return;
        }
        _ = MesurerAsync();
        _minuteur.Start();
        if (!_disquesCharges)
            _ = ChargerDisquesAsync();
    }

    public void Desactiver() => _minuteur.Stop();

    /// <summary>Le PC inventé des images : ni les programmes ni les disques du vrai.</summary>
    private void Inventer(ObservationLenteur o)
    {
        IReadOnlyList<double> Courbe(double milieu, double ampleur) => [.. Enumerable.Range(0, Mesures).Select(i => milieu + ampleur * (Math.Sin(i / 5.0) + Math.Sin(i / 2.3) / 2))];
        Cpu = o.Cpu;
        MemoirePart = 100 - o.MemoireLibre;
        MemoireTexte = $"{o.Memoire * MemoirePart / 100 / Giga:N1} / {o.Memoire / Giga:N0} Go";
        (CpuPasse, MemoirePasse, RecuPasse) = (Courbe(82, 7), Courbe(MemoirePart, 1.5), Courbe(900_000, 400_000));
        (ReseauTexte, ReseauEnvoi) = ("1,2 Mo/s", "Envoi : 84 Ko/s");
        Programmes.Clear();
        foreach (var p in o.Programmes.OrderByDescending(p => p.Cpu))
            Programmes.Add(new(p.Description, p.Description == p.Nom ? "" : p.Nom, $"{p.Cpu:N1} %", FormatTaille.Texte(p.Memoire), "", null));
        Disques.Clear();
        Disques.Add(new("Disque Exemple 500", "SSD · 476 Go", "Bon", false, "41 °C · usure 6 % · 4 210 h de fonctionnement"));
        Disques.Add(new("Disque Exemple 1000", "Disque dur · 931 Go", "Bon", false, "36 °C · 12 480 h de fonctionnement"));
    }

    private async Task MesurerAsync()
    {
        if (_mesureEnCours)
            return;
        _mesureEnCours = true;
        try
        {
            var (etat, debit) = await Task.Run(() => (_moniteur.Mesurer(), _reseau.Mesurer()));
            Cpu = etat.Cpu;
            MemoirePart = etat.MemoireTotale == 0 ? 0 : 100.0 * etat.MemoireUtilisee / etat.MemoireTotale;
            MemoireTexte = $"{etat.MemoireUtilisee / Giga:N1} / {etat.MemoireTotale / Giga:N0} Go";
            // Une absence laisserait croire que les points d'avant et d'après se suivent.
            if (_derniereMesure != 0 && System.Diagnostics.Stopwatch.GetElapsedTime(_derniereMesure).TotalSeconds > 8)
            {
                (CpuPasse, MemoirePasse, RecuPasse) = ([], [], []);
                _derniereMesure = 0;
            }
            // Le processeur et le réseau se mesurent entre deux relevés : le premier ne dit rien.
            if (_derniereMesure != 0)
            {
                CpuPasse = Suivante(CpuPasse, Cpu);
                RecuPasse = Suivante(RecuPasse, debit.Recu);
                MemoirePasse = Suivante(MemoirePasse, MemoirePart);
            }
            _derniereMesure = System.Diagnostics.Stopwatch.GetTimestamp();
            ReseauTexte = $"{FormatTaille.Texte((long)debit.Recu)}/s";
            ReseauEnvoi = $"Envoi : {FormatTaille.Texte((long)debit.Envoye)}/s";
            var haut = etat.Programmes
                .OrderByDescending(p => Math.Round(p.Cpu, 1)).ThenByDescending(p => p.Memoire)
                .Take(15)
                .ToList();
            var identites = await Task.Run(() => haut.Select(p => _identites.Lire(p)).ToList());
            Programmes.Clear();
            foreach (var (p, i) in haut.Zip(identites))
                Programmes.Add(new ProgrammeActifVM(i.Description, i.Description == p.Nom ? "" : p.Nom, $"{p.Cpu:N1} %", FormatTaille.Texte(p.Memoire),
                    p.Instances > 1 ? $"{p.Instances} processus" : "", i.Chemin));
        }
        // La mesure suivante part dans quelques secondes : l'écran garde celle d'avant.
        catch (Exception e) when (ErreurWindows.Est(e)) { Suivi.NoterErreur("mesure", e); }
        finally { _mesureEnCours = false; }
    }

    private async Task ChargerDisquesAsync()
    {
        _disquesCharges = true;
        try
        {
            var disques = await Task.Run(SanteDisques.Lire);
            Disques.Clear();
            foreach (var d in disques)
            {
                var compteurs = new List<string>();
                if (d.Temperature is { } t) compteurs.Add($"{t} °C");
                if (d.Usure is { } u) compteurs.Add($"usure {u} %");
                if (d.HeuresFonctionnement is { } h) compteurs.Add($"{h:N0} h de fonctionnement");
                if (d.Remarque is { } r) compteurs.Add(r);
                Disques.Add(new DisqueVM(d.Nom, $"{d.Type} · {FormatTaille.Texte(d.Taille)}", d.Sante, d.Alerte, string.Join(" · ", compteurs)));
            }
        }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            Disques.Add(new DisqueVM("Disques", "", "Illisible", false, e.Message));
        }
    }
}
