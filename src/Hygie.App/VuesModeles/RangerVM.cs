using System.IO;
using System.Windows;
using System.Windows.Input;
using Hygie.Coeur.Espace;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed record AgeVM(string Nom, int Jours)
{
    public override string ToString() => Nom;
}

/// <summary>Un sous-dossier à venir, et ce qui irait dedans.</summary>
public sealed class GenreARangerVM(string nom, IReadOnlyList<ARanger> fichiers, bool coche) : ObservableObject
{
    private bool _estCoche = coche;
    private const int Montres = 200;

    public string Nom => nom;
    public IReadOnlyList<ARanger> Fichiers => fichiers;
    public string Resume => $"{Mots.Nombre(fichiers.Count, "fichier")}, {FormatTaille.Texte(fichiers.Sum(f => f.Taille))}";

    /// <summary>Un programme que d'autres lancent d'ici ne serait plus trouvé : à cocher en connaissance de cause.</summary>
    public string Avertissement => nom == Rangement.Programmes ? "Un raccourci ou un lancement au démarrage qui mène à un de ces programmes ne le trouverait plus." : "";
    public string Noms => string.Join("\n", fichiers.Take(Montres).Select(f => $"{Path.GetFileName(f.Chemin)}   ({FormatTaille.Texte(f.Taille)}, {f.Date:dd/MM/yyyy})")) + (fichiers.Count > Montres ? $"\n… et {Mots.Nombre(fichiers.Count - Montres, "autre")}" : "");

    public bool EstCoche
    {
        get => _estCoche;
        set => Cocher(ref _estCoche, value);
    }

    public override string ToString() => $"{Nom}, {Resume}";
}

/// <summary>Téléchargements et le Bureau rangés par genre : on voit d'abord, on range ensuite, et on peut revenir.</summary>
public sealed class RangerVM : ObservableObject
{
    private IReadOnlyList<Endroit> _endroits = [];
    private Endroit? _endroit;
    private AgeVM _age;
    private bool _parAnnee, _enCours;
    private IReadOnlyList<GenreARangerVM> _genres = [];
    private RangementFait? _dernier;
    private string _message = "";

    public IReadOnlyList<Endroit> Endroits { get => _endroits; private set => Changer(ref _endroits, value); }
    public IReadOnlyList<AgeVM> Ages { get; } = [new("Tous les fichiers", 0), new("Plus vieux qu'une semaine", 7), new("Plus vieux qu'un mois", 30), new("Plus vieux que six mois", 182)];
    public IReadOnlyList<GenreARangerVM> Genres { get => _genres; private set => Changer(ref _genres, value); }
    public string Message { get => _message; private set => Changer(ref _message, value); }
    public bool EnCours { get => _enCours; private set => Changer(ref _enCours, value); }

    public Endroit? Endroit
    {
        get => _endroit;
        set
        {
            if (Changer(ref _endroit, value) && value is not null)
                _ = PrevoirAsync("");
        }
    }

    public AgeVM Age
    {
        get => _age;
        set
        {
            if (value is not null && Changer(ref _age, value))
                _ = PrevoirAsync("");
        }
    }

    public bool ParAnnee { get => _parAnnee; set => Changer(ref _parAnnee, value); }

    public bool PeutDefaire => _dernier is not null;
    public string Defaire => _dernier is { } d ? $"Défaire le rangement du {d.Date:dd/MM/yyyy à HH:mm} ({Mots.Nombre(d.Deplacements.Count, "fichier")})" : "";

    public ICommand ActualiserCommande { get; }
    public ICommand RangerCommande { get; }
    public ICommand DefaireCommande { get; }
    public ICommand OuvrirCommande { get; }

    public RangerVM()
    {
        _age = Ages[1];
        ActualiserCommande = new CommandeAsynchrone(() => PrevoirAsync(""), () => !EnCours && Endroit is not null);
        RangerCommande = new CommandeAsynchrone(RangerAsync, () => !EnCours && Genres.Any(g => g.EstCoche));
        DefaireCommande = new CommandeAsynchrone(DefaireAsync, () => !EnCours && PeutDefaire);
        OuvrirCommande = new Commande(() => Lancement.Ouvrir(Endroit!.Chemin), () => Endroit is not null && !Demonstration.Active);
    }

    public void Ouvrir()
    {
        if (EnCours)
            return;
        if (Demonstration.Active)
        {
            Endroits = [new("Téléchargements", @"C:\Exemple")];
            Changer(ref _endroit, Endroits[0], nameof(Endroit));
            Montrer(Demonstration.ARanger(), new(DateTime.Today.AddDays(-12).AddHours(18.4), @"C:\Exemple", Enumerable.Repeat(new Deplacement("a", "b"), 83).ToList()), "");
            return;
        }
        var avant = Endroit;
        Endroits = Rangement.Endroits();
        Changer(ref _endroit, Endroits.FirstOrDefault(e => e == avant) ?? Endroits.FirstOrDefault(), nameof(Endroit));
        if (Endroit is not null)
            _ = PrevoirAsync("");
        else
            Message = "Ni Téléchargements ni le Bureau ne sont là où Windows les annonce.";
    }

    private async Task PrevoirAsync(string dit)
    {
        if (Endroit is not { } endroit || Demonstration.Active)
            return;
        var jours = Age.Jours;
        EnCours = true;
        try
        {
            var (fichiers, dernier) = await Task.Run(() => (Rangement.Prevoir(endroit.Chemin, jours, DateTime.Now), Rangement.Dernier(endroit.Chemin)));
            // Un autre dossier choisi entre-temps a lancé sa propre lecture.
            if (endroit == Endroit && jours == Age.Jours)
                Montrer(fichiers, dernier, dit);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Montrer([], null, $"Dossier illisible : {e.Message}"); }
        finally
        {
            EnCours = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private void Montrer(IReadOnlyList<ARanger> fichiers, RangementFait? dernier, string dit)
    {
        _dernier = dernier;
        Genres = fichiers.GroupBy(f => f.Dossier).Select(g => new GenreARangerVM(g.Key, g.ToList(), g.Key != Rangement.Programmes)).ToList();
        var etat = fichiers.Count == 0 ? "Rien à ranger ici."
            : $"{Mots.Nombre(fichiers.Count, "fichier")} à ranger. Les dossiers, les raccourcis et ce qu'Hygie ne reconnaît pas ne bougent pas.";
        Message = dit.Length > 0 ? dit : etat;
        Signaler(nameof(PeutDefaire));
        Signaler(nameof(Defaire));
    }

    private async Task RangerAsync()
    {
        var endroit = Endroit!;
        var choisis = Genres.Where(g => g.EstCoche).SelectMany(g => g.Fichiers).ToList();
        if (Demonstration.Active)
            return;
        EnCours = true;
        string dit;
        try
        {
            var bilan = await Task.Run(() => Rangement.Ranger(endroit.Chemin, choisis, ParAnnee, DateTime.Now));
            dit = $"{Mots.Nombre(bilan.Faits, "fichier rangé", "fichiers rangés")} dans « {Rangement.SousDossier} »." + Laisses(bilan, "est resté en place, ouvert ailleurs ou refusé par Windows", "sont restés en place, ouverts ailleurs ou refusés par Windows");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { dit = $"Rangement arrêté : {e.Message}"; }
        await PrevoirAsync(dit);
    }

    private async Task DefaireAsync()
    {
        if (Demonstration.Active)
            return;
        var dernier = _dernier!;
        EnCours = true;
        string dit;
        try
        {
            var bilan = await Task.Run(() => Rangement.Defaire(dernier));
            dit = $"{Mots.Nombre(bilan.Faits, "fichier remis à sa place", "fichiers remis à leur place")}."
                + Laisses(bilan, "n'a pas été touché : il a bougé depuis, ou un autre a pris sa place", "n'ont pas été touchés : ils ont bougé depuis, ou d'autres ont pris leur place");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { dit = $"Retour arrêté : {e.Message}"; }
        await PrevoirAsync(dit);
    }

    private static string Laisses(BilanRangement bilan, string un, string plusieurs) => bilan.Laisses.Count == 0 ? ""
        : $" {Mots.Nombre(bilan.Laisses.Count, $"fichier {un}", $"fichiers {plusieurs}")} : {string.Join(", ", bilan.Laisses.Take(3))}{(bilan.Laisses.Count > 3 ? "…" : "")}.";
}
