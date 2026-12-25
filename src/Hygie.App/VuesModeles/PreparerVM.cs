using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using Hygie.Coeur.Fichiers;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.App.VuesModeles;

public sealed class FichierAPreparerVM(string chemin, long taille, PreparationVM page) : ObservableObject
{
    private string _etat = "";
    private bool _alerte;

    public string Chemin => chemin;
    public string Nom => Path.GetFileName(chemin);
    public long Octets => taille;
    public string Taille => FormatTaille.Texte(taille);
    public string Etat { get => _etat; private set => Changer(ref _etat, value); }
    public bool EstAlerte { get => _alerte; private set => Changer(ref _alerte, value); }

    public ICommand MonterCommande { get => field ??= new Commande(() => page.Deplacer(this, -1), () => page.PeutDeplacer(this, -1)); }
    public ICommand DescendreCommande { get => field ??= new Commande(() => page.Deplacer(this, 1), () => page.PeutDeplacer(this, 1)); }
    public ICommand RetirerCommande { get => field ??= new Commande(() => page.Fichiers.Remove(this), () => !page.EnCours); }

    public void Dire(string etat, bool alerte = false) => (Etat, EstAlerte) = (etat, alerte);
    public override string ToString() => $"{Nom}, {Taille}. {Etat}";
}

/// <summary>Une photo à envoyer, des papiers à réunir : ce qu'on confie d'ordinaire à un site qu'on ne connaît pas.</summary>
public sealed class PreparerVM : Section
{
    public override string Titre => PreparerFichier.Page;
    public override string Icone => "\uE8B9";
    public override IEnumerable<(string, string, Action)> Contenu =>
        [("Convertir une photo HEIC en JPEG", "iphone format jpg image ouvrir png webp", () => { }),
         ("Alléger des photos", "réduire taille poids compresser courriel mail trop lourd pièce jointe annonce", () => { }),
         ("Réunir des scans en un PDF", "fusionner assembler pages papiers documents dossier administratif images", () => { })];

    public PreparationVM Travail { get; } = new();

    public override void Activer() => Travail.Ouvrir();
}

public sealed class PreparationVM : TravailVM
{
    private const int Maximum = 200;
    private Allegement _choix = PreparerFichier.Allegements[0];
    private string _copie = "";

    public ObservableCollection<FichierAPreparerVM> Fichiers { get; } = [];
    public bool Vide => Fichiers.Count == 0;
    public IReadOnlyList<Allegement> Choix => PreparerFichier.Allegements;
    public Allegement Choisi { get => _choix; set { if (value is not null) Changer(ref _choix, value); } }

    /// <summary>La dernière copie faite, à montrer dans son dossier.</summary>
    public string Copie { get => _copie; private set => Changer(ref _copie, value); }

    public ICommand ChoisirCommande { get; }
    public ICommand ViderCommande { get; }
    public ICommand JpegCommande { get; }
    public ICommand AllegerCommande { get; }
    public ICommand ReunirCommande { get; }
    public ICommand MontrerCommande { get; }

    public PreparationVM()
    {
        ChoisirCommande = new Commande(Choisir, () => !EnCours);
        ViderCommande = new Commande(() => { Fichiers.Clear(); (Copie, Message) = ("", ""); }, () => !EnCours && !Vide);
        JpegCommande = new CommandeAsynchrone(() => CopierAsync("Hygie convertit…", f => !PreparerFichier.EstJpeg(f.Chemin), PreparerFichier.EnJpegAsync), () => !EnCours && Fichiers.Any(f => PreparerFichier.EstImage(f.Chemin) && !PreparerFichier.EstJpeg(f.Chemin)));
        AllegerCommande = new CommandeAsynchrone(() => { var choix = Choisi; return CopierAsync("Hygie allège…", _ => true, (c, j) => PreparerFichier.AllegerAsync(c, choix, j)); }, () => !EnCours && Fichiers.Any(f => PreparerFichier.EstImage(f.Chemin)));
        ReunirCommande = new CommandeAsynchrone(ReunirAsync, () => !EnCours && !Vide);
        MontrerCommande = new Commande(() => { if (!Demonstration.Active) EnvoiCorbeille.Montrer(Copie); });
        Fichiers.CollectionChanged += (_, _) => Signaler(nameof(Vide));
    }

    public void Ouvrir()
    {
        if (!Demonstration.Active || !Vide)
            return;
        foreach (var f in Demonstration.APreparer(this))
            Fichiers.Add(f);
        CommandManager.InvalidateRequerySuggested();
    }

    internal bool PeutDeplacer(FichierAPreparerVM f, int pas) => !EnCours && Fichiers.IndexOf(f) is >= 0 and var i && i + pas >= 0 && i + pas < Fichiers.Count;
    internal void Deplacer(FichierAPreparerVM f, int pas) => Fichiers.Move(Fichiers.IndexOf(f), Fichiers.IndexOf(f) + pas);

    private void Choisir()
    {
        if (Demonstration.Active)
            return;
        var tous = PreparerFichier.Images.Append(".pdf");
        var dialogue = new OpenFileDialog { Title = Langue.T("Quels fichiers préparer ?"), Multiselect = true, Filter = $"{Langue.T("Images et PDF")}|{string.Join(";", tous.Select(x => "*" + x))}" };
        if (dialogue.ShowDialog() == true)
            Ajouter(dialogue.FileNames);
    }

    internal void Ajouter(IReadOnlyList<string> chemins)
    {
        if (Demonstration.Active || EnCours)
            return;
        var bons = chemins.Where(c => File.Exists(c) && (PreparerFichier.EstImage(c) || PreparerFichier.EstPdf(c)) && Fichiers.All(f => !Chemins.Egaux(f.Chemin, c))).ToList();
        // Un scanner numérote : 2 avant 10, comme dans l'Explorateur.
        foreach (var c in bons.OrderBy(c => c, OrdreNaturel).Take(Math.Max(0, Maximum - Fichiers.Count)))
            Fichiers.Add(new(c, new FileInfo(c).Length, this));
        Message = bons.Count == chemins.Count ? "" : "Seules les images et les PDF se préparent ici ; le reste n'a pas été ajouté.";
        EstAlerte = false;
        CommandManager.InvalidateRequerySuggested();
    }

    private static readonly IComparer<string> OrdreNaturel = StringComparer.Create(System.Globalization.CultureInfo.CurrentCulture, System.Globalization.CompareOptions.NumericOrdering | System.Globalization.CompareOptions.IgnoreCase);

    private Task CopierAsync(string debut, Func<FichierAPreparerVM, bool> concerne, Func<string, CancellationToken, Task<FichierPrepare>> faire) => MenerAsync("préparer un fichier", debut, async jeton =>
    {
        if (Demonstration.Active || Produit.DonneesDEssai)
            return ("Données d'essai : rien n'est posé.", false);
        int faites = 0, legeres = 0, refus = 0, rang = 0;
        long avant = 0, apres = 0;
        var aFaire = Fichiers.Where(f => PreparerFichier.EstImage(f.Chemin) && concerne(f)).ToList();
        foreach (var f in aFaire)
        {
            jeton.ThrowIfCancellationRequested();
            Avancer((double)rang++ / aFaire.Count, $"{rang:N0} sur {aFaire.Count:N0}");
            try
            {
                var fait = await Task.Run(() => faire(f.Chemin, jeton), jeton);
                if (fait.Copie.Length == 0)
                {
                    legeres++;
                    f.Dire("Déjà aussi léger que la copie l'aurait été.");
                    continue;
                }
                (avant, apres, Copie) = (avant + fait.Avant, apres + fait.Apres, fait.Copie);
                faites++;
                f.Dire($"{Path.GetFileName(fait.Copie)}, {FormatTaille.Texte(fait.Apres)}");
            }
            catch (Exception e) when (ErreurWindows.Est(e)) { refus++; f.Dire(e.Message.Trim(), alerte: true); }
        }
        return (faites == 0 ? refus > 0 ? "Aucune copie faite : la raison est à côté de chaque fichier." : "Rien à faire : ces images sont déjà légères."
            : $"{Mots.Nombre(faites, "copie prête", "copies prêtes")} à côté des originaux, qui n'ont pas changé : {FormatTaille.Texte(avant)} avant, {FormatTaille.Texte(apres)} après."
                + (legeres > 0 ? $" {Mots.Nombre(legeres, "était déjà légère", "étaient déjà légères")}." : "") + (refus > 0 ? $" {Mots.Nombre(refus, "n'a pas pu être lue", "n'ont pas pu être lues")}." : ""), refus > 0);
    });

    private Task ReunirAsync()
    {
        if (Demonstration.Active || Produit.DonneesDEssai)
            return MenerAsync("préparer un fichier", "", _ => Task.FromResult(("Données d'essai : rien n'est posé.", false)));
        var sources = Fichiers.Select(f => f.Chemin).ToList();
        var dialogue = new SaveFileDialog { Title = Langue.T("Où enregistrer le PDF"), Filter = "PDF (*.pdf)|*.pdf", FileName = Langue.T("Papiers réunis") + ".pdf", InitialDirectory = Path.GetDirectoryName(sources[0]) };
        if (dialogue.ShowDialog() != true)
            return Task.CompletedTask;
        var cible = dialogue.FileName;
        return MenerAsync("préparer un fichier", "Hygie écrit le PDF, puis le relit…", async jeton =>
        {
            var avance = new Cadence<double>(p => Avancer(p, $"{Math.Round(p * sources.Count):N0} sur {sources.Count:N0}"));
            int pages = await Task.Run(() => PreparerFichier.ReunirAsync(sources, cible, avance, jeton), jeton);
            Copie = cible;
            return ($"{Path.GetFileName(cible)} : {Mots.Nombre(pages, "page")}, {FormatTaille.Texte(new FileInfo(cible).Length)}. Les originaux n'ont pas changé.", false);
        });
    }
}
