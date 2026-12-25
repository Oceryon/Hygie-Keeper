using System.IO;
using System.Windows.Input;
using Hygie.Coeur.Espace;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.App.VuesModeles;

public sealed class DossierSeulVM(string dossier, string racine, IReadOnlyList<FichierSeul> fichiers) : ObservableObject
{
    private const int NomsMontres = 5;
    private bool _estCoche = true;

    public IReadOnlyList<FichierSeul> Fichiers => fichiers;
    public string Dossier => dossier;
    public string Nom => Chemins.Egaux(dossier, racine) ? dossier : Path.GetRelativePath(racine, dossier);
    public string Detail => $"{Mots.Nombre(fichiers.Count, "fichier")}, {FormatTaille.Texte(fichiers.Sum(f => f.Taille))}"
        + (fichiers.Count(f => f.PeutEtreEnLigne) is > 0 and var n ? $". {Mots.Nombre(n, "a sans doute son pareil en ligne", "ont sans doute leur pareil en ligne")} : même nom et même taille, pas vérifié." : "");
    public string Noms => string.Join(", ", fichiers.OrderByDescending(f => f.Taille).Take(NomsMontres).Select(f => Path.GetFileName(f.Chemin))) + (fichiers.Count > NomsMontres ? "…" : "");
    public bool EstCoche { get => _estCoche; set => Cocher(ref _estCoche, value); }
    public ICommand MontrerCommande { get; } = new Commande(() => { if (!Demonstration.Active) EnvoiCorbeille.Montrer(fichiers[0].Chemin); });

    public override string ToString() => $"{Nom}, {Detail}";
}

/// <summary>Onglet « Disque à vider » d'Espace disque : ce qui n'existe que sur un vieux disque, avant de l'effacer.</summary>
public sealed class DisqueAViderVM : TravailVM
{
    private const int DossiersMontres = 200;
    private IReadOnlyList<Lecteur> _lecteurs = [];
    private Lecteur? _lecteur;
    private bool _entier;
    private BilanDisque? _bilan;
    private IReadOnlyList<DossierSeulVM> _dossiers = [];
    private string _notes = "";

    public IReadOnlyList<Lecteur> Lecteurs { get => _lecteurs; private set => Changer(ref _lecteurs, value); }
    public Lecteur? Lecteur { get => _lecteur; set => Changer(ref _lecteur, value); }

    /// <summary>Lire chaque fichier jusqu'au dernier octet, et non des morceaux des plus gros.</summary>
    public bool Entier { get => _entier; set => Changer(ref _entier, value); }
    public IReadOnlyList<DossierSeulVM> Dossiers { get => _dossiers; private set { Changer(ref _dossiers, value); Signaler(nameof(ASeuls)); } }
    public bool ASeuls => Dossiers.Count > 0;
    public string Notes { get => _notes; private set => Changer(ref _notes, value); }

    public ICommand ComparerCommande { get; }
    public ICommand ChoisirCommande { get; }
    public ICommand RecupererCommande { get; }

    public DisqueAViderVM()
    {
        ComparerCommande = new CommandeAsynchrone(() => ComparerAsync(Lecteur!.Racine), () => !EnCours && Lecteur is not null);
        ChoisirCommande = new CommandeAsynchrone(ChoisirAsync, () => !EnCours);
        RecupererCommande = new CommandeAsynchrone(RecupererAsync, () => !EnCours && Dossiers.Any(d => d.EstCoche));
    }

    public async void Ouvrir()
    {
        if (Demonstration.Active)
        {
            (Lecteurs, Entier) = ([Demonstration.VieuxDisque], false);
            Lecteur = Lecteurs[0];
            Message = Montrer(Demonstration.DisqueAVider());
            CommandManager.InvalidateRequerySuggested();
            return;
        }
        if (EnCours)
            return;
        try
        {
            var avant = Lecteur?.Racine;
            Lecteurs = await Task.Run(() => Volumes.Lister().Where(l => !Chemins.EstDans(Environment.SystemDirectory, l.Racine)).ToList());
            Lecteur = Lecteurs.FirstOrDefault(l => l.Racine == avant) ?? Lecteurs.FirstOrDefault();
        }
        catch (Exception e) when (ErreurWindows.Est(e)) { Suivi.NoterErreur("disque à vider", e); }
        // « Comparer » attend un disque choisi : sans cela, il resterait gris jusqu'au prochain geste de la souris.
        CommandManager.InvalidateRequerySuggested();
    }

    private async Task ChoisirAsync()
    {
        if (Demonstration.Active)
            return;
        var dialogue = new OpenFolderDialog { Title = Langue.T("Quel dossier penses-tu effacer ?") };
        if (dialogue.ShowDialog() == true)
            await ComparerAsync(dialogue.FolderName);
    }

    private Task ComparerAsync(string racine) => Demonstration.Active ? Task.CompletedTask : MenerAsync("disque à vider", "Hygie fait la liste de ce qu'il contient, puis de tes dossiers…", async jeton =>
    {
        (Dossiers, Notes, _bilan) = ([], "", null);
        var (entier, avance) = (Entier, new Cadence<(double Part, int Vus, int Total)>(a => Avancer(a.Part, $"{a.Vus:N0} sur {a.Total:N0}")));
        var bilan = await Task.Run(() => DisqueAVider.Comparer(racine, entier, avance, jeton), jeton);
        return (Montrer(bilan), !bilan.ToutEstAilleurs);
    });

    private string Montrer(BilanDisque bilan)
    {
        _bilan = bilan;
        var groupes = bilan.Seuls.GroupBy(f => Path.GetDirectoryName(f.Chemin)!, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Sum(f => f.Taille)).ToList();
        Dossiers = groupes.Take(DossiersMontres).Select(g => new DossierSeulVM(g.Key, bilan.Racine, g.ToList())).ToList();
        Notes = string.Join("\n", new[]
        {
            groupes.Count > DossiersMontres ? $"Les {DossiersMontres} dossiers les plus lourds sont montrés, sur {groupes.Count:N0}. Récupère ceux-là, puis compare de nouveau." : "",
            bilan.Illisibles.Count == 0 ? "" : $"{Mots.Nombre(bilan.Illisibles.Count, "élément ne se laisse pas lire", "éléments ne se laissent pas lire")}, donc Hygie n'en sait rien : {string.Join(", ", bilan.Illisibles.Take(5))}{(bilan.Illisibles.Count > 5 ? "…" : "")}",
            bilan.Laisses.Count == 0 ? "" : $"Pas regardé, car ce sont des dossiers de Windows ou de logiciels : {string.Join(", ", bilan.Laisses.Take(8))}{(bilan.Laisses.Count > 8 ? "…" : "")}. Si tu y as rangé des documents, vérifie toi-même.",
            bilan.UnSeulAilleurs == 0 ? "" : $"{Mots.Nombre(bilan.UnSeulAilleurs, "fichier retrouvé n'aura plus qu'un seul exemplaire", "fichiers retrouvés n'auront plus qu'un seul exemplaire")} une fois ce disque effacé{(bilan.AvecSauvegarde ? "." : " : aucune sauvegarde d'Hygie n'est branchée.")}",
        }.Where(t => t.Length > 0));
        return bilan.Seuls.Count == 0 && bilan.Retrouves == 0 && bilan.Illisibles.Count == 0 ? "Aucun fichier à toi sur ce disque."
            : bilan.Seuls.Count == 0 ? bilan.Illisibles.Count == 0 ? $"Tout est ailleurs : {Mots.Nombre(bilan.Retrouves, "fichier retrouvé", "fichiers retrouvés")} sur ce PC{(bilan.AvecSauvegarde ? " ou dans ta sauvegarde" : "")}."
                : $"{Mots.Nombre(bilan.Retrouves, "fichier retrouvé", "fichiers retrouvés")} ailleurs, mais une partie du disque ne se laisse pas lire : ne l'efface pas encore."
            : $"{Mots.Nombre(bilan.Seuls.Count, "fichier n'existe que là", "fichiers n'existent que là")} ({FormatTaille.Texte(bilan.Taille)}). {Mots.Nombre(bilan.Retrouves, "autre a été retrouvé", "autres ont été retrouvés")} ailleurs.";
    }

    private async Task RecupererAsync()
    {
        if (Demonstration.Active || Produit.DonneesDEssai || _bilan is not { } bilan)
        {
            Message = "Données d'essai : rien n'est posé.";
            return;
        }
        var choisis = Dossiers.Where(d => d.EstCoche).ToList();
        var fichiers = choisis.SelectMany(d => d.Fichiers).ToList();
        await MenerAsync("disque à vider", "Hygie les copie, puis relit chaque copie…", async jeton =>
        {
            var avance = new Cadence<double>(p => Avancer(p, $"{p:P0}"));
            var fait = await Task.Run(() => DisqueAVider.Recuperer(bilan.Racine, fichiers, DisqueAVider.DossierDArrivee(bilan.Racine, DateTime.Now), avance, jeton), jeton);
            if (fait.Refuses.Count == 0)
                Dossiers = Dossiers.Except(choisis).ToList();
            else
                Notes = $"Pas copiés :\n{string.Join("\n", fait.Refuses.Take(8))}{(fait.Refuses.Count > 8 ? "\n…" : "")}";
            return ($"{Mots.Nombre(fait.Copies, "fichier récupéré", "fichiers récupérés")} ({FormatTaille.Texte(fait.Octets)}) dans {fait.Dossier}." + (fait.Refuses.Count > 0 ? $" {Mots.Nombre(fait.Refuses.Count, "refusé")} : n'efface pas encore ce disque." : " Le disque n'a pas changé."), fait.Refuses.Count > 0);
        });
    }
}
