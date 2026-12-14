using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed record ProgrammeActifVM(string Nom, string Cpu, string Memoire, string Instances);

public sealed record DisqueVM(string Nom, string Detail, string Sante, bool Alerte, string Compteurs);

public sealed record JourVM(DayOfWeek Jour, string Nom);

public sealed class SurveillanceVM : Section
{
    private readonly Moniteur _moniteur = new();
    private readonly DispatcherTimer _minuteur = new() { Interval = TimeSpan.FromSeconds(2) };
    private bool _mesureEnCours;
    private double _cpu;
    private double _memoirePart;
    private string _memoireTexte = "";
    private string _etatPlanification = "";
    private bool _estPlanifie;
    private JourVM _jour;
    private int _heure = 12;
    private bool _disquesCharges;

    public override string Titre => "Surveillance";
    public override string Icone => "";

    public bool EstAdmin { get; } = Privileges.EstAdministrateur();
    public ObservableCollection<ProgrammeActifVM> Programmes { get; } = [];
    public ObservableCollection<DisqueVM> Disques { get; } = [];
    public IReadOnlyList<JourVM> Jours { get; } = Enumerable.Range(1, 7)
        .Select(i => (DayOfWeek)(i % 7))
        .Select(j => new JourVM(j, CultureInfo.GetCultureInfo("fr-FR").DateTimeFormat.GetDayName(j)))
        .ToList();
    public IReadOnlyList<int> Heures { get; } = Enumerable.Range(0, 24).ToList();

    public ICommand PlanifierCommande { get; }
    public ICommand DeplanifierCommande { get; }
    public ICommand RelancerEnAdminCommande { get; }
    public ICommand LancerMaintenantCommande { get; }

    private bool _nettoyageEnCours;

    public bool NettoyageEnCours
    {
        get => _nettoyageEnCours;
        private set => Changer(ref _nettoyageEnCours, value);
    }

    public double Cpu
    {
        get => _cpu;
        private set
        {
            if (Changer(ref _cpu, value))
                Signaler(nameof(CpuTexte));
        }
    }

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

    public bool EstPlanifie
    {
        get => _estPlanifie;
        private set => Changer(ref _estPlanifie, value);
    }

    public string EtatPlanification
    {
        get => _etatPlanification;
        private set => Changer(ref _etatPlanification, value);
    }

    public JourVM Jour
    {
        get => _jour;
        set => Changer(ref _jour, value);
    }

    public int Heure
    {
        get => _heure;
        set => Changer(ref _heure, value);
    }

    public SurveillanceVM()
    {
        _jour = Jours.Single(j => j.Jour == DayOfWeek.Sunday);
        _minuteur.Tick += async (_, _) => await MesurerAsync();
        PlanifierCommande = new Commande(Planifier);
        DeplanifierCommande = new Commande(Deplanifier, () => EstPlanifie);
        RelancerEnAdminCommande = new Commande(Elevation.Relancer, () => !EstAdmin);
        LancerMaintenantCommande = new CommandeAsynchrone(LancerMaintenantAsync, () => !NettoyageEnCours);
    }

    public override void Activer()
    {
        _ = MesurerAsync();
        _minuteur.Start();
        LirePlanification();
        if (!_disquesCharges)
            _ = ChargerDisquesAsync();
    }

    public override void Desactiver() => _minuteur.Stop();

    private async Task MesurerAsync()
    {
        if (_mesureEnCours)
            return;
        _mesureEnCours = true;
        try
        {
            var etat = await Task.Run(_moniteur.Mesurer);
            Cpu = etat.Cpu;
            MemoirePart = etat.MemoireTotale == 0 ? 0 : 100.0 * etat.MemoireUtilisee / etat.MemoireTotale;
            MemoireTexte = $"{FormatTaille.Texte(etat.MemoireUtilisee)} sur {FormatTaille.Texte(etat.MemoireTotale)}";
            var haut = etat.Programmes
                .OrderByDescending(p => Math.Round(p.Cpu, 1)).ThenByDescending(p => p.Memoire)
                .Take(15)
                .Select(p => new ProgrammeActifVM(p.Nom, $"{p.Cpu:N1} %", FormatTaille.Texte(p.Memoire),
                    p.Instances > 1 ? $"{p.Instances} processus" : ""))
                .ToList();
            Programmes.Clear();
            foreach (var p in haut)
                Programmes.Add(p);
        }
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
        catch (Exception e) when (e is ManagementException or COMException or UnauthorizedAccessException)
        {
            Disques.Add(new DisqueVM("Disques", "", "Illisible", false, e.Message));
        }
    }

    private void LirePlanification()
    {
        var p = NettoyagePlanifie.Lire();
        EstPlanifie = p is not null;
        var dernier = Historique.Lire().LastOrDefault(h => h.Origine == "Nettoyage planifié");
        var bilan = dernier is null ? "" : $" Dernier passage le {dernier.Date:dd/MM/yyyy à HH:mm} : {FormatTaille.Texte(dernier.Octets)} libérés.";
        if (p is null)
        {
            EtatPlanification = "Aucun nettoyage planifié." + bilan;
            return;
        }
        Jour = Jours.Single(j => j.Jour == p.Jour);
        Heure = p.Heure;
        var prochain = p.Prochaine is { } d ? $" Prochain passage le {d:dd/MM/yyyy à HH:mm}." : "";
        var ailleurs = string.Equals(p.Executable, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) ? ""
            : $" Attention : la tâche lance {p.Executable}, pas cette copie d'Hygie ; enregistre-la de nouveau.";
        EtatPlanification = $"Chaque {Jour.Nom} à {Heure} h.{prochain}{bilan}{ailleurs}";
    }

    private void Planifier()
    {
        try
        {
            NettoyagePlanifie.Enregistrer(Environment.ProcessPath!, Jour.Jour, Heure);
        }
        catch (COMException e)
        {
            MessageBox.Show($"Le Planificateur de tâches a refusé l'enregistrement.\n\n{e.Message}", "Surveillance",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        LirePlanification();
    }

    /// <summary>
    /// Un passage tout de suite, identique au passage planifié : par la tâche quand elle existe (son
    /// réglage est ainsi éprouvé), sinon par l'exécutable lui-même avec le même argument. La fin est
    /// annoncée par la notification Windows du passage, et relue ici.
    /// </summary>
    private async Task LancerMaintenantAsync()
    {
        if (MessageBox.Show("Lancer maintenant le nettoyage planifié ?\n\nLes catégories du Nettoyage cochées par défaut, "
                + "sans aperçu, en sautant celles dont un logiciel est ouvert. Une notification annoncera la fin.",
                "Surveillance", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;

        NettoyageEnCours = true;
        EtatPlanification = "Nettoyage en cours…";
        try
        {
            int code;
            if (EstPlanifie)
                code = await AttendreTacheAsync();
            else
            {
                using var processus = Process.Start(Environment.ProcessPath!, NettoyagePlanifie.Argument);
                await processus.WaitForExitAsync();
                code = processus.ExitCode;
            }
            LirePlanification();
            if (code != 0)
                EtatPlanification = $"Le passage a échoué (code {code}) : détail dans {App.FichierErreurs}. " + EtatPlanification;
        }
        catch (Exception e) when (e is COMException or System.ComponentModel.Win32Exception)
        {
            EtatPlanification = $"Lancement impossible : {e.Message}";
        }
        finally { NettoyageEnCours = false; }
    }

    private static async Task<int> AttendreTacheAsync()
    {
        NettoyagePlanifie.Lancer();
        var debut = DateTime.Now;
        bool vue = false;
        while (true)
        {
            await Task.Delay(1500);
            var (etat, dernierCode) = NettoyagePlanifie.Etat();
            if (etat == NettoyagePlanifie.TacheEnCours)
                vue = true;
            else if (vue || DateTime.Now - debut > TimeSpan.FromSeconds(30))
                return dernierCode;
        }
    }

    private void Deplanifier()
    {
        NettoyagePlanifie.Supprimer();
        LirePlanification();
    }
}
