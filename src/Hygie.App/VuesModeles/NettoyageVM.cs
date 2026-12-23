using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

/// <param name="retenir">Garde le choix de la case d'une fois sur l'autre ; nul quand la page repart toujours de ses cases d'origine.</param>
public sealed class CategorieVM(ICategorieNettoyage categorie, bool estAdmin, bool? retenue = null, Action<string, bool?>? retenir = null) : ObservableObject
{
    /// <summary>Ce que disent les lecteurs d'écran.</summary>
    public override string ToString() => Nom;

    private bool _estCochee = (retenue ?? categorie.CocheeParDefaut) && (!categorie.NecessiteAdmin || estAdmin);
    private ResultatAnalyse? _analyse;
    private string _statut = "";

    public ICategorieNettoyage Categorie => categorie;
    public string Nom => categorie.Nom;
    public string Description => categorie.Description;
    public string Groupe => categorie.Groupe;
    public bool EstDisponible => !categorie.NecessiteAdmin || estAdmin;
    public string Note => EstDisponible ? "" : "Nécessite les droits administrateur";

    public bool EstCochee
    {
        get => _estCochee;
        set
        {
            if (Changer(ref _estCochee, value))
                retenir?.Invoke(categorie.Id, value == categorie.CocheeParDefaut ? null : value);
        }
    }

    public ResultatAnalyse? Analyse
    {
        get => _analyse;
        set
        {
            if (Changer(ref _analyse, value))
                Signaler(nameof(Volume));
        }
    }

    public string Volume => _analyse is null ? ""
        : _analyse.Nombre == 0 ? "Rien à nettoyer"
        : _analyse.Taille == 0 ? $"{_analyse.Nombre:N0} élément{(_analyse.Nombre > 1 ? "s" : "")}"
        : $"{FormatTaille.Texte(_analyse.Taille)} · {_analyse.Nombre:N0} élément{(_analyse.Nombre > 1 ? "s" : "")}";

    public string Statut
    {
        get => _statut;
        set => Changer(ref _statut, value);
    }
}

public sealed class NettoyageVM : Section
{
    private bool _enCours;
    private double _progression;
    private string _resume = "Lance une analyse pour voir ce qui peut être supprimé. Rien n'est effacé sans ta confirmation.";
    private CancellationTokenSource? _annulation;

    private readonly string _titre;
    private readonly string _icone;

    public override string Titre => _titre;
    public override string Icone => _icone;
    public override ICommand Rafraichir => AnalyserCommande;
    public override IEnumerable<(string, string, Action)> Contenu => Categories.Select(c => (c.Nom, $"{c.Groupe} {c.Description}", new Action(() => { })));
    public string Entete { get; }
    public string SousTitre { get; }

    /// <summary>Vrai pour la page Nettoyage, faux pour Confidentialité.</summary>
    public bool EstMenage { get; }

    public ICommand PlanifierCommande { get; } = new Commande(() => FenetrePrincipaleVM.Courante?.Aller("Réglages › Nettoyage"));

    private static void Retenir(string categorie, bool? choix) => Preferences.Modifier(p =>
    {
        if (choix is { } c)
            p.CasesNettoyage[categorie] = c;
        else
            p.CasesNettoyage.Remove(categorie);
    });

    public bool EstAdmin { get; } = Privileges.EstAdministrateur();
    public ObservableCollection<CategorieVM> Categories { get; }
    public ICollectionView VueCategories { get; }

    public ICommand AnalyserCommande { get; }
    public ICommand NettoyerCommande { get; }
    public ICommand AnnulerCommande { get; }
    public ICommand RelancerEnAdminCommande { get; }
    public ICommand OuvrirJournauxCommande { get; }
    public ICommand CasesOrigineCommande { get; }

    /// <summary>Une case au moins n'est plus celle qu'Hygie propose.</summary>
    public bool CasesChangees => Categories.Any(c => c.EstDisponible && c.EstCochee != c.Categorie.CocheeParDefaut);

    public bool EnCours
    {
        get => _enCours;
        private set
        {
            if (Changer(ref _enCours, value))
                Signaler(nameof(Libre));
        }
    }

    public bool Libre => !_enCours;

    public double Progression
    {
        get => _progression;
        private set => Changer(ref _progression, value);
    }

    public string Resume
    {
        get => _resume;
        private set => Changer(ref _resume, value);
    }

    public NettoyageVM() : this("Nettoyage", "\uEA99", "Nettoyage du disque",
        "Fichiers temporaires, caches et résidus de Windows et des logiciels installés.", CatalogueNettoyage.Toutes())
    {
    }

    public NettoyageVM(string titre, string icone, string entete, string sousTitre, IEnumerable<ICategorieNettoyage> catalogue)
    {
        _titre = titre;
        _icone = icone;
        Entete = entete;
        SousTitre = sousTitre;
        // Confidentialité repart toujours de ses cases d'origine : des cookies cochés une fois ne doivent pas l'être encore.
        EstMenage = titre == "Nettoyage";
        var cases = Preferences.Lire().CasesNettoyage;
        Categories = new(catalogue
            .Where(c => c.EstPresente)
            .Select(c => EstMenage ? new CategorieVM(c, EstAdmin, cases.TryGetValue(c.Id, out var choix) ? choix : null, Retenir) : new CategorieVM(c, EstAdmin)));
        VueCategories = CollectionViewSource.GetDefaultView(Categories);
        VueCategories.GroupDescriptions.Add(new PropertyGroupDescription(nameof(CategorieVM.Groupe)));

        AnalyserCommande = new CommandeAsynchrone(AnalyserAsync, () => !EnCours);
        NettoyerCommande = new CommandeAsynchrone(NettoyerAsync,
            () => !EnCours && Categories.Any(c => c.EstCochee && c.Analyse is { Nombre: > 0 }));
        AnnulerCommande = new Commande(() => _annulation?.Cancel(), () => EnCours);
        RelancerEnAdminCommande = new Commande(Elevation.Relancer, () => !EstAdmin && !EnCours);
        OuvrirJournauxCommande = new Commande(OuvrirJournaux);
        CasesOrigineCommande = new Commande(() =>
        {
            foreach (var c in Categories.Where(c => c.EstDisponible))
                c.EstCochee = c.Categorie.CocheeParDefaut;
        }, () => !EnCours);
        foreach (var c in Categories)
            c.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(CategorieVM.EstCochee))
                    Signaler(nameof(CasesChangees));
            };
    }

    private IEnumerable<CategorieVM> Selection => Categories.Where(c => c.EstCochee && c.EstDisponible);

    private async Task AnalyserAsync()
    {
        var selection = Selection.ToList();
        if (selection.Count == 0)
        {
            Resume = "Coche au moins une catégorie.";
            return;
        }

        foreach (var c in Categories)
        {
            c.Analyse = null;
            c.Statut = "";
        }

        using var annulation = Demarrer();
        try
        {
            for (int i = 0; i < selection.Count; i++)
            {
                var c = selection[i];
                c.Statut = "Analyse…";
                Resume = $"Analyse : {c.Nom}";
                c.Analyse = await Task.Run(() => NettoyageAutomatique.Analyser(c.Categorie, annulation.Token));
                c.Statut = "";
                Progression = 100.0 * (i + 1) / selection.Count;
            }
            long total = selection.Sum(c => c.Analyse!.Taille);
            int nombre = selection.Sum(c => c.Analyse!.Nombre);
            Resume = nombre == 0
                ? "Rien à nettoyer."
                : $"{FormatTaille.Texte(total)} récupérables ({Mots.Nombre(nombre, "élément")}). Vérifie la liste, puis lance le nettoyage.";
        }
        catch (OperationCanceledException)
        {
            Resume = "Analyse annulée.";
            foreach (var c in selection.Where(c => c.Analyse is null))
                c.Statut = "";
        }
        finally
        {
            Terminer();
        }
    }

    private async Task NettoyerAsync()
    {
        var selection = Selection.Where(c => c.Analyse is { Nombre: > 0 }).ToList();
        var bloquees = selection.Where(c => c.Categorie.ExigeFermeture && Processus.EnCours(c.Categorie.ProcessusBloquants).Count > 0).ToList();
        foreach (var c in bloquees)
            c.Statut = $"Ferme {string.Join(", ", Processus.EnCours(c.Categorie.ProcessusBloquants))} pour effacer ceci";
        selection = selection.Except(bloquees).ToList();
        if (selection.Count == 0)
        {
            Resume = "Les logiciels concernés sont ouverts : ferme-les, puis relance le nettoyage.";
            return;
        }
        long total = selection.Sum(c => c.Analyse!.Taille);
        int nombre = selection.Sum(c => c.Analyse!.Nombre);

        var message = $"Supprimer définitivement {Mots.Nombre(nombre, "élément")} ({FormatTaille.Texte(total)}) ?\n\n"
            + string.Join("\n", selection.Select(c => "• " + c.Nom));
        var ouverts = Processus.EnCours(selection.SelectMany(c => c.Categorie.ProcessusBloquants));
        if (ouverts.Count > 0)
            message += $"\n\nEn cours d'exécution : {string.Join(", ", ouverts)}. Leurs fichiers ouverts seront laissés en place ;"
                + " ferme-les d'abord pour tout nettoyer.";

        if (MessageBox.Show(message, "Confirmer le nettoyage", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
            return;

        // Le journal avant tout : s'il ne s'ouvre pas, rien n'est supprimé et la page reste utilisable.
        JournalNettoyage journal;
        try { journal = JournalNettoyage.Ouvrir(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Resume = $"Rien n'a été supprimé : le journal n'a pas pu être créé ({e.Message.Trim()}).";
            return;
        }
        using var fermeture = journal;
        using var annulation = Demarrer();
        long libere = 0;
        int supprimes = 0, ignores = 0;
        bool interrompu = false;
        try
        {
            journal.Ecrire($"# origine : {Titre}");
            for (int i = 0; i < selection.Count; i++)
            {
                var c = selection[i];
                var analyse = c.Analyse!;
                c.Statut = "Nettoyage…";
                Resume = $"Nettoyage : {c.Nom}";
                var bilan = await Task.Run(() => NettoyageAutomatique.Nettoyer(c.Categorie, analyse, journal, annulation.Token));
                libere += bilan.OctetsLiberes;
                supprimes += bilan.Supprimes;
                ignores += bilan.Ignores;
                c.Analyse = null;
                if (bilan.Interrompu)
                {
                    interrompu = true;
                    c.Statut = $"Interrompu : {FormatTaille.Texte(bilan.OctetsLiberes)} libérés";
                    break;
                }
                c.Statut = bilan.Ignores == 0
                    ? $"{FormatTaille.Texte(bilan.OctetsLiberes)} libérés"
                    : $"{FormatTaille.Texte(bilan.OctetsLiberes)} libérés, {Mots.Nombre(bilan.Ignores, "laissé")} (en cours d'utilisation)";
                Progression = 100.0 * (i + 1) / selection.Count;
            }
            Resume = interrompu
                ? $"Nettoyage interrompu après {FormatTaille.Texte(libere)} libérés ({Mots.Nombre(supprimes, "élément supprimé")})."
                : $"{FormatTaille.Texte(libere)} libérés."
                    + (ignores > 0 ? $" {Mots.Nombre(ignores, "fichier verrouillé laissé", "fichiers verrouillés laissés")} en place." : "");
        }
        catch (IOException e)
        {
            interrompu = true;
            Resume = $"Nettoyage arrêté : le journal ne s'écrit plus ({e.Message.Trim()}).";
        }
        finally
        {
            // Ce qui est parti est parti, même si le passage n'est pas allé au bout.
            if (!interrompu || supprimes > 0)
                Historique.Ajouter(Titre, libere, supprimes);
            Terminer();
        }
    }

    private CancellationTokenSource Demarrer()
    {
        _annulation = new CancellationTokenSource();
        Progression = 0;
        EnCours = true;
        CommandManager.InvalidateRequerySuggested();
        return _annulation;
    }

    private void Terminer()
    {
        _annulation = null;
        EnCours = false;
        CommandManager.InvalidateRequerySuggested();
    }

    private static void OuvrirJournaux()
    {
        Directory.CreateDirectory(JournalNettoyage.Dossier);
        Lancement.Ouvrir(JournalNettoyage.Dossier);
    }
}
