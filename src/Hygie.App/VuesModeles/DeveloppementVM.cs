using System.Windows;
using System.Windows.Input;
using Hygie.Coeur.Developpement;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

/// <summary>Un projet que l'on n'a pas ouvert depuis longtemps, et ce qui peut s'y refaire.</summary>
public sealed class ProjetVM : ObservableObject
{
    private bool _estCoche;

    public ProjetVM(Projet projet)
    {
        Projet = projet;
        Rendus = projet.Refaits.Where(r => r.Donnees is null && r.Taille > 0).ToList();
        // Sans git, rien ne dit que c'est un projet à toi plutôt qu'un programme posé là : à toi de cocher.
        _estCoche = Rendus.Count > 0 && projet.AGit;
    }

    public Projet Projet { get; }
    public IReadOnlyList<DossierRefait> Rendus { get; }
    public string Nom => Projet.Nom;
    public string Dossier => Projet.Dossier;
    public bool Cochable => Rendus.Count > 0;
    public bool EstCoche { get => _estCoche; set => Cocher(ref _estCoche, value && Cochable); }
    public string Resume => $"{FormatTaille.Texte(Rendus.Sum(r => r.Taille))}, dernier changement le {Projet.Travail:dd/MM/yyyy}";

    /// <summary>« node_modules (1,2 Go) : « npm install » le refait. »</summary>
    public string Detail => string.Join("\n", Projet.Refaits.Take(6).Select(Ligne)) + (Projet.Refaits.Count > 6 ? $"\n… et {Mots.Nombre(Projet.Refaits.Count - 6, "autre")}" : "");

    /// <summary>L'état du travail, à savoir avant de croire ce projet abandonné.</summary>
    public string Etat => Projet.Git is { } g ? g.Phrase() : Projet.AGit ? "git n'a pas pu dire où en est ce projet." : "Pas de dépôt git : vérifie que ce projet est bien à toi.";
    public bool EstAlerte => Projet.Git is not { ToutEstAilleurs: true };
    public ICommand MontrerCommande => new Commande(() => { if (!Demonstration.Active) EnvoiCorbeille.Montrer(Dossier); });

    private string Ligne(DossierRefait r)
    {
        var nom = System.IO.Path.GetRelativePath(Projet.Dossier, r.Chemin);
        return r.Donnees is { } d ? $"{nom} est laissé en place : il contient {d}."
            : $"{nom} ({FormatTaille.Texte(r.Taille)}), {r.Refaire}{(r.Partage ? ". Ses fichiers servent aussi à d'autres projets : la place rendue sera moindre" : "")}.";
    }

    public override string ToString() => $"{Nom}, {Resume}";
}

/// <summary>Un arbre de travail secondaire d'un dépôt.</summary>
public sealed class ArbreVM(Projet projet, string? commande)
{
    public string Nom => projet.Nom;
    public string Dossier => projet.Dossier;
    public string Resume => $"{FormatTaille.Texte(projet.Autre + projet.Taille)}, dernier changement le {projet.Travail:dd/MM/yyyy}";
    public string Etat => projet.Git is { } g ? g.Phrase() : "git n'a pas pu dire où en est cet arbre.";
    public bool EstAlerte => projet.Git is not { ToutEstAilleurs: true };
    public bool ACommande => commande is not null;
    public ICommand CopierCommande => new Commande(() => PressePapiers.Copier(commande!));
    public ICommand MontrerCommande => new Commande(() => { if (!Demonstration.Active) EnvoiCorbeille.Montrer(Dossier); });
    public override string ToString() => $"{Nom}, {Resume}";
}

public sealed class DisqueVirtuelVM(DisqueVirtuel disque, Action<DisqueVirtuel> resserrer)
{
    public string Nom => disque.Nom;
    public string Fichier => disque.Fichier;
    public string Taille => FormatTaille.Texte(disque.Taille);
    public string Etat => disque.RendSeul ? "Il rend déjà tout seul la place libérée." : disque.Sert ? "Il sert en ce moment : arrête Linux et Docker d'abord." : "Il ne sert pas : Windows peut le resserrer.";
    public bool AResserrer => !disque.RendSeul;
    public ICommand ResserrerCommande => new Commande(() => resserrer(disque));
    public override string ToString() => $"{Nom}, {Taille}";
}

/// <summary>Ce qui se refait tout seul dans les projets de code délaissés, les arbres de travail et les disques de Linux et de Docker.</summary>
public sealed class DeveloppementVM : Section
{
    public override string Titre => "Développement";
    public override string Icone => "\uE943";
    public override ICommand Rafraichir => Projets.ChercherCommande;
    public override IEnumerable<(string, string, Action)> Contenu =>
        [("Ménage des projets de code", "node_modules bin obj venv target git worktree npm python visual studio", () => { }), ("Resserrer le disque de Linux ou de Docker", "wsl vhdx docker disque virtuel compacter", () => { })];

    public MenageProjetsVM Projets { get; } = new();

    public override void Activer() => Projets.Ouvrir();
}

public sealed class MenageProjetsVM : TravailVM
{
    private IReadOnlyList<Projet> _tous = [];
    private IReadOnlyList<ProjetVM> _projets = [];
    private IReadOnlyList<ArbreVM> _arbres = [];
    private IReadOnlyList<DisqueVirtuelVM> _disques = [];
    private ChoixDuree _duree;

    public IReadOnlyList<ChoixDuree> Durees { get; } = [new("un mois", 1), new("trois mois", 3), new("six mois", 6), new("un an", 12)];
    public ChoixDuree Duree { get => _duree; set { if (value is not null && Changer(ref _duree, value) && _tous.Count > 0) _ = InterrogerAsync(); } }
    public IReadOnlyList<ProjetVM> Projets { get => _projets; private set => Changer(ref _projets, value); }
    public IReadOnlyList<ArbreVM> Arbres { get => _arbres; private set { Changer(ref _arbres, value); Signaler(nameof(AArbres)); } }
    public bool AArbres => Arbres.Count > 0;
    public IReadOnlyList<DisqueVirtuelVM> Disques { get => _disques; private set { Changer(ref _disques, value); Signaler(nameof(ADisques)); } }
    public bool ADisques => Disques.Count > 0;

    public ICommand ChercherCommande { get; }
    public ICommand EnvoyerCommande { get; }

    public MenageProjetsVM()
    {
        _duree = Durees[1];
        ChercherCommande = new CommandeAsynchrone(ChercherAsync, () => !EnCours);
        EnvoyerCommande = new CommandeAsynchrone(EnvoyerAsync, () => !EnCours && Projets.Any(p => p.EstCoche));
    }

    public async void Ouvrir()
    {
        if (Demonstration.Active)
        {
            _tous = Demonstration.ProjetsDeCode();
            Montrer(_tous);
            Disques = Demonstration.DisquesDeCode().Select(d => new DisqueVirtuelVM(d, _ => { })).ToList();
            CommandManager.InvalidateRequerySuggested();
            return;
        }
        if (_tous.Count == 0 && Message.Length == 0)
            Message = "Hygie parcourt les lecteurs de ce PC quand tu le demandes. Elle lit seulement : rien ne part sans toi.";
        await ListerDisquesAsync();
    }

    private async Task ListerDisquesAsync()
    {
        try { Disques = (await Task.Run(DisquesVirtuels.Lister)).Select(d => new DisqueVirtuelVM(d, x => _ = ResserrerAsync(x))).ToList(); }
        catch (Exception e) when (ErreurWindows.Est(e)) { Suivi.NoterErreur("disques virtuels", e); }
    }

    private async Task ChercherAsync()
    {
        if (Demonstration.Active)
            return;
        bool fini = false;
        await MenerAsync("projets", "Hygie cherche tes projets…", async jeton =>
        {
            var avance = new Cadence<int>(n => Avancer(0, Mots.Nombre(n, "dossier vu", "dossiers vus")));
            _tous = await Task.Run(() => Coeur.Developpement.Projets.Chercher(avance, jeton), jeton);
            fini = true;
            return ("", false);
        });
        if (fini)
            await InterrogerAsync();
    }

    /// <summary>Git n'est interrogé que pour ce qui se montre : le demander à cent projets en cours prendrait des minutes pour rien.</summary>
    private Task InterrogerAsync() => Demonstration.Active ? Task.CompletedTask : MenerAsync("projets", "Hygie demande à git où en est chaque projet…", async jeton =>
    {
        var montres = Coeur.Developpement.Projets.Dormants(_tous.Where(p => !p.EstArbre), DateTime.Now, Duree.Valeur).Concat(_tous.Where(p => p.EstArbre)).ToList();
        int faits = 0;
        var reponses = new Projet[montres.Count];
        await Parallel.ForEachAsync(Enumerable.Range(0, montres.Count), new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = jeton }, async (i, j) =>
        {
            reponses[i] = await Coeur.Developpement.Projets.InterrogerAsync(montres[i], j);
            int n = Interlocked.Increment(ref faits);
            Application.Current?.Dispatcher.BeginInvoke(() => Avancer((double)n / montres.Count, $"{n:N0} sur {montres.Count:N0}"));
        });
        Montrer(reponses);
        return (Message, false);
    });

    private void Montrer(IReadOnlyList<Projet> projets)
    {
        Projets = projets.Where(p => !p.EstArbre).Select(p => new ProjetVM(p)).ToList();
        Arbres = projets.Where(p => p.EstArbre).OrderByDescending(p => p.Autre + p.Taille).Select(p => new ArbreVM(p, Demonstration.Active ? "" : LecteurGit.CommandeRetrait(p.Dossier))).ToList();
        int recents = _tous.Count(p => !p.EstArbre && p.Taille >= Coeur.Developpement.Projets.Minimum) - Projets.Count;
        Message = (Projets.Count == 0 ? "Aucun projet délaissé depuis ce délai."
                : $"{Mots.Nombre(Projets.Count, "projet délaissé", "projets délaissés")}, {FormatTaille.Texte(Projets.Sum(p => p.Rendus.Sum(r => r.Taille)))} qui se refont.")
            + (recents > 0 ? $" {Mots.Nombre(recents, "projet touché plus récemment est laissé", "projets touchés plus récemment sont laissés")}." : "");
    }

    private async Task EnvoyerAsync()
    {
        if (Demonstration.Active)
            return;
        var choisis = Projets.Where(p => p.EstCoche).SelectMany(p => p.Rendus).Select(r => (r.Chemin, r.Taille)).ToList();
        if (EnvoiCorbeille.Demander("Ménage du développeur", choisis) is not { } partis)
            return;
        _tous = _tous.Select(p => p with { Refaits = p.Refaits.Where(r => System.IO.Directory.Exists(r.Chemin)).ToList() }).ToList();
        await InterrogerAsync();
        Message = $"{Mots.Nombre(partis, "dossier envoyé", "dossiers envoyés")} à la Corbeille : la place se libère quand tu la vides."
            + (partis < choisis.Count ? $" {Mots.Nombre(choisis.Count - partis, "est resté : un programme s'en sert, ou la Corbeille ne pouvait pas le garder", "sont restés : un programme s'en sert, ou la Corbeille ne pouvait pas les garder")}." : "");
    }

    private async Task ResserrerAsync(DisqueVirtuel disque)
    {
        if (EnCours || MessageBox.Show($"Resserrer le disque de « {disque.Nom} » ({FormatTaille.Texte(disque.Taille)}) ?\n\nSes fichiers ne changent pas. Cela peut prendre plusieurs minutes, pendant lesquelles Linux et Docker ne démarrent pas.",
                "Ménage du développeur", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        await MenerAsync("disque virtuel", $"Windows resserre le disque de « {disque.Nom} »…", async jeton =>
        {
            var avance = new Cadence<double>(p => Avancer(p, $"{p:P0}"));
            long gagne = await Task.Run(() => DisquesVirtuels.ResserrerAsync(disque.Fichier, avance, jeton), jeton);
            Suivi.Noter("disque virtuel", $"{disque.Nom} : {FormatTaille.Texte(gagne)} rendus");
            return (gagne > 0 ? $"{FormatTaille.Texte(gagne)} rendus à Windows." : "Ce disque était déjà au plus serré.", false);
        });
        await ListerDisquesAsync();
    }
}
