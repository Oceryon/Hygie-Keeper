using System.IO;
using System.Windows.Input;
using Hygie.Coeur.Suggestions;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed class EcartVM(Croissance c)
{
    public string Chemin => c.Dossier;
    public string Nom => Path.GetFileName(c.Dossier);
    public string Avant => c.Avant == 0 ? "absent" : FormatTaille.Texte(c.Avant);
    public string Maintenant => c.Maintenant == 0 ? "disparu" : FormatTaille.Texte(c.Maintenant);
    public string Ecart => $"{(c.Gain > 0 ? "+" : "-")} {FormatTaille.Texte(Math.Abs(c.Gain))}";
    public long OctetsAvant => c.Avant;
    public long OctetsMaintenant => c.Maintenant;
    public long Gain => c.Gain;

    public override string ToString() => $"{Nom} : {Ecart}";
}

/// <summary>Une date à laquelle les dossiers ont été pesés.</summary>
public sealed record RepereVM(Releve Releve)
{
    private static readonly System.Globalization.CultureInfo Francais = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");

    public override string ToString() => (DateTime.Today - Releve.Date.Date).Days switch
    {
        0 => $"Aujourd'hui à {Releve.Date:HH:mm}",
        1 => $"Hier à {Releve.Date:HH:mm}",
        var jours => $"{Releve.Date.ToString("d MMMM", Francais)}, il y a {jours} jours",
    };
}

/// <summary>Ce que les dossiers du disque système ont pris ou rendu depuis une pesée passée.</summary>
public sealed class EvolutionVM : ObservableObject
{
    private const long Minimal = 100L << 20;

    private readonly Action<string> _examiner;
    private IReadOnlyList<RepereVM> _reperes = [];
    private RepereVM? _repere;
    private Dictionary<string, long>? _tailles;
    private IReadOnlyList<EcartVM> _lignes = [];
    private EcartVM? _choisi;
    private string _resume = "";
    private bool _enCours;

    public IReadOnlyList<RepereVM> Reperes { get => _reperes; private set => Changer(ref _reperes, value); }
    public IReadOnlyList<EcartVM> Lignes { get => _lignes; private set => Changer(ref _lignes, value); }
    public EcartVM? Choisi { get => _choisi; set => Changer(ref _choisi, value); }
    public string Resume { get => _resume; private set => Changer(ref _resume, value); }
    public bool EnCours { get => _enCours; private set => Changer(ref _enCours, value); }

    public RepereVM? Repere
    {
        get => _repere;
        set
        {
            if (Changer(ref _repere, value) && value is not null)
                Comparer(value.Releve);
        }
    }

    public ICommand PeserCommande { get; }
    public ICommand ExaminerCommande { get; }
    public ICommand MontrerCommande { get; }

    public EvolutionVM(Action<string> examiner)
    {
        _examiner = examiner;
        bool Present() => Choisi is { } c && Directory.Exists(c.Chemin);
        PeserCommande = new CommandeAsynchrone(PeserAsync, () => !EnCours);
        ExaminerCommande = new Commande(() => _examiner(Choisi!.Chemin), Present);
        MontrerCommande = new Commande(() => EnvoiCorbeille.Montrer(Choisi!.Chemin), Present);
    }

    /// <summary>La première ouverture pèse d'elle-même : quelques secondes, et rien à régler avant.</summary>
    public void Charger()
    {
        if (_tailles is null && !EnCours)
            PeserCommande.Execute(null);
    }

    private async Task PeserAsync()
    {
        EnCours = true;
        Resume = "Pesée des dossiers du disque système…";
        try
        {
            var (avant, tailles) = Demonstration.Active ? Demonstration.Pesee() : await Task.Run(() => RelevesEspace.Relever(DateTime.Now, CancellationToken.None));
            _tailles = tailles;
            Montrer(avant);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Resume = $"Pesée impossible : {e.Message}"; }
        finally { EnCours = false; }
    }

    private void Montrer(IReadOnlyList<Releve> avant)
    {
        var choix = Repere?.Releve.Date;
        _repere = null;
        Reperes = avant.OrderByDescending(r => r.Date).Select(r => new RepereVM(r)).ToList();
        // À défaut de choix, une semaine : le plus souvent, c'est la question.
        Repere = Reperes.FirstOrDefault(r => r.Releve.Date == choix) ?? Reperes.FirstOrDefault(r => DateTime.Now - r.Releve.Date >= TimeSpan.FromDays(6)) ?? Reperes.LastOrDefault();
        if (Repere is null)
            Resume = "Première pesée faite : il n'y a encore rien à quoi la comparer. Hygie en garde une par jour ; reviens demain, ou dans une semaine.";
    }

    private void Comparer(Releve reference)
    {
        var ecarts = RelevesEspace.Ecarts(reference, _tailles!, Minimal);
        Lignes = ecarts.Select(c => new EcartVM(c)).ToList();
        long pris = ecarts.Where(c => c.Gain > 0).Sum(c => c.Gain), rendu = -ecarts.Where(c => c.Gain < 0).Sum(c => c.Gain);
        Resume = ecarts.Count == 0 ? $"Aucun dossier n'a bougé de plus de 100 Mo, sur {_tailles!.Count} pesés."
            : $"{FormatTaille.Texte(pris)} pris et {FormatTaille.Texte(rendu)} rendus, par {Mots.Nombre(ecarts.Count, "dossier")} sur {_tailles!.Count} pesés.";
    }
}
