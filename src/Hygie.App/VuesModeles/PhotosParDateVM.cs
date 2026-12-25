using System.IO;
using System.Windows.Input;
using Hygie.Coeur.Espace;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.App.VuesModeles;

/// <summary>Une année à venir, ou les photos dont seule la date du fichier est connue.</summary>
public sealed class AnneeDePhotosVM(string nom, IReadOnlyList<PhotoAPlacer> photos, bool sure) : ObservableObject
{
    private const int Exemples = 4;
    private bool _estCoche = sure;

    public string Nom => nom;
    public IReadOnlyList<PhotoAPlacer> Photos => photos;
    public string Resume => $"{Mots.Nombre(photos.Count, "fichier")}, {FormatTaille.Texte(photos.Sum(p => p.Taille))}";
    public string Avertissement { get; } = sure ? "" : "Ni la photo ni son nom ne disent de date. Celle du fichier est souvent le jour d'une copie, pas celui de la prise de vue.";

    /// <summary>« 2024-07 : 112 fichiers, IMG_1.jpg, IMG_2.jpg… ».</summary>
    public string Mois => string.Join("\n", photos.GroupBy(p => p.Sous).Select(g => $"{g.Key} : {g.Count():N0}, {string.Join(", ", g.Take(Exemples).Select(p => Path.GetFileName(p.Chemin)))}{(g.Count() > Exemples ? "…" : "")}"));

    public bool EstCoche { get => _estCoche; set => Cocher(ref _estCoche, value); }
    public override string ToString() => $"{Nom}, {Resume}";
}

public sealed class PhotosParDateVM : TravailVM
{
    private string _dossier = "";
    private IReadOnlyList<AnneeDePhotosVM> _annees = [];
    private RangementFait? _dernier;

    public string Dossier { get => _dossier; private set => Changer(ref _dossier, value); }
    public IReadOnlyList<AnneeDePhotosVM> Annees { get => _annees; private set => Changer(ref _annees, value); }
    public bool ADesAnnees => Annees.Count > 0;
    public bool PeutDefaire => _dernier is not null;
    public string Defaire => _dernier is { } d ? $"Défaire le rangement du {d.Date:dd/MM/yyyy à HH:mm} ({Mots.Nombre(d.Deplacements.Count, "fichier")})" : "";

    public ICommand ChoisirCommande { get; }
    public ICommand ActualiserCommande { get; }
    public ICommand OuvrirCommande { get; }
    public ICommand RangerCommande { get; }
    public ICommand DefaireCommande { get; }

    public PhotosParDateVM()
    {
        ChoisirCommande = new CommandeAsynchrone(ChoisirAsync, () => !EnCours);
        ActualiserCommande = new CommandeAsynchrone(() => PrevoirAsync(""), () => !EnCours && Dossier.Length > 0);
        OuvrirCommande = new Commande(() => Lancement.Ouvrir(Dossier), () => Dossier.Length > 0 && !Demonstration.Active);
        RangerCommande = new CommandeAsynchrone(RangerAsync, () => !EnCours && Annees.Any(a => a.EstCoche));
        DefaireCommande = new CommandeAsynchrone(DefaireAsync, () => !EnCours && PeutDefaire);
    }

    public void Ouvrir()
    {
        if (Demonstration.Active)
        {
            Dossier = @"C:\Exemple\Images";
            Montrer(new(Demonstration.PhotosEnVrac(), 0), new(DateTime.Today.AddDays(-3).AddHours(18.4), Dossier, Enumerable.Repeat(new Deplacement("a", "b"), 240).ToList()));
            Message = Dire(new(Demonstration.PhotosEnVrac(), 0));
            CommandManager.InvalidateRequerySuggested();
        }
        // Le dossier Images se propose, sans être lu : des milliers de photos ne s'ouvrent pas parce qu'on a cliqué sur un onglet.
        else if (Dossier.Length == 0)
            Viser(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
    }

    private void Viser(string dossier)
    {
        Dossier = Directory.Exists(dossier) ? dossier : "";
        Montrer(new([], 0), Dossier.Length > 0 ? PhotosParDate.Dernier(Dossier) : null);
        Message = "";
        CommandManager.InvalidateRequerySuggested();
    }

    private async Task ChoisirAsync()
    {
        if (Demonstration.Active)
            return;
        var dialogue = new OpenFolderDialog { Title = Langue.T("Quel dossier de photos ranger ?"), InitialDirectory = Dossier };
        if (dialogue.ShowDialog() != true)
            return;
        Viser(dialogue.FolderName);
        await PrevoirAsync("");
    }

    private Task PrevoirAsync(string dit) => Demonstration.Active ? Task.CompletedTask : MenerAsync("photos par date", "Hygie lit la date de chaque photo…", async jeton =>
    {
        var dossier = Dossier;
        var avance = new Cadence<double>(p => Avancer(p, $"{p * 100:N0} %"));
        var (vues, dernier) = await Task.Run(async () => (await PhotosParDate.PrevoirAsync(dossier, DateTime.Now, avance, jeton), PhotosParDate.Dernier(dossier)), jeton);
        Montrer(vues, dernier);
        return (dit.Length > 0 ? dit : Dire(vues), false);
    });

    private static string Dire(PhotosVues vues) => (vues.Photos.Count == 0 ? "Aucune photo à ranger ici : seules celles posées directement dans ce dossier sont regardées."
        : $"{Mots.Nombre(vues.Photos.Count, "photo ou vidéo", "photos et vidéos")} à ranger. Les sous-dossiers ne bougent pas.")
        + (vues.EnLigne == 0 ? "" : $" {Mots.Nombre(vues.EnLigne, "fichier gardé en ligne n'est pas compté", "fichiers gardés en ligne ne sont pas comptés")}.");

    private void Montrer(PhotosVues vues, RangementFait? dernier)
    {
        _dernier = dernier;
        var (sures, autres) = (vues.Photos.Where(p => p.Source != SourceDate.Fichier).ToList(), vues.Photos.Where(p => p.Source == SourceDate.Fichier).ToList());
        Annees = [.. sures.GroupBy(p => p.Date.Year).OrderByDescending(g => g.Key).Select(g => new AnneeDePhotosVM($"{g.Key}", g.ToList(), true)), .. autres.Count == 0 ? Array.Empty<AnneeDePhotosVM>() : [new("Date incertaine", autres, false)]];
        foreach (var nom in new[] { nameof(ADesAnnees), nameof(PeutDefaire), nameof(Defaire) })
            Signaler(nom);
    }

    private async Task RangerAsync()
    {
        if (Demonstration.Active)
            return;
        var (dossier, choisies) = (Dossier, Annees.Where(a => a.EstCoche).SelectMany(a => a.Photos).ToList());
        string? dit = null;
        await MenerAsync("photos par date", "Hygie range les photos…", async jeton =>
        {
            var bilan = await Task.Run(() => PhotosParDate.Ranger(dossier, choisies, DateTime.Now, jeton));
            dit = $"{Mots.Nombre(bilan.Faits, "photo rangée", "photos rangées")} par année et par mois."
                + (jeton.IsCancellationRequested ? " Arrêté à ta demande : le reste n'a pas bougé." : "") + Laissees(bilan, n => Mots.Nombre(n, "restée en place, ouverte ailleurs ou refusée par Windows", "restées en place, ouvertes ailleurs ou refusées par Windows"));
            return (dit, false);
        });
        if (dit is not null)
            await PrevoirAsync(dit);
    }

    private async Task DefaireAsync()
    {
        if (Demonstration.Active)
            return;
        var dernier = _dernier!;
        string? dit = null;
        await MenerAsync("photos par date", "Hygie remet les photos à leur place…", async _ =>
        {
            var bilan = await Task.Run(() => PhotosParDate.Defaire(dernier));
            dit = $"{Mots.Nombre(bilan.Faits, "photo remise à sa place", "photos remises à leur place")}." + Laissees(bilan, n => Mots.Nombre(n, "pas touchée : elle a bougé depuis, ou une autre a pris sa place", "pas touchées : elles ont bougé depuis, ou d'autres ont pris leur place"));
            return (dit, false);
        });
        if (dit is not null)
            await PrevoirAsync(dit);
    }

    private static string Laissees(BilanRangement bilan, Func<int, string> dire) => bilan.Laisses.Count == 0 ? "" : $" {dire(bilan.Laisses.Count)}.";
}
