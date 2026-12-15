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

public sealed class SurveillanceVM : Section
{
    private readonly Moniteur _moniteur = new();
    private readonly IdentitesProgrammes _identites = new();
    private readonly DispatcherTimer _minuteur = new() { Interval = TimeSpan.FromSeconds(2) };
    private bool _mesureEnCours;
    private double _cpu;
    private double _memoirePart;
    private string _memoireTexte = "";
    private bool _disquesCharges;

    public override string Titre => "Surveillance";
    public override string Icone => "";

    public bool EstAdmin { get; } = Privileges.EstAdministrateur();
    public ObservableCollection<ProgrammeActifVM> Programmes { get; } = [];
    public ObservableCollection<DisqueVM> Disques { get; } = [];
    public ICommand RelancerEnAdminCommande { get; }
    public ICommand VoirPlanificationCommande { get; } = new Commande(() => FenetrePrincipaleVM.Courante?.Aller<ReglagesVM>());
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

    public SurveillanceVM()
    {
        _minuteur.Tick += async (_, _) => await MesurerAsync();
        RelancerEnAdminCommande = new Commande(Elevation.Relancer, () => !EstAdmin);
    }

    public override void Activer()
    {
        _ = MesurerAsync();
        _minuteur.Start();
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
                .ToList();
            var identites = await Task.Run(() => haut.Select(p => _identites.Lire(p)).ToList());
            Programmes.Clear();
            foreach (var (p, i) in haut.Zip(identites))
                Programmes.Add(new ProgrammeActifVM(i.Description, i.Description == p.Nom ? "" : p.Nom, $"{p.Cpu:N1} %", FormatTaille.Texte(p.Memoire),
                    p.Instances > 1 ? $"{p.Instances} processus" : "", i.Chemin));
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
}
