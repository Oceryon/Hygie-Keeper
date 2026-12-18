using System.IO;
using System.Windows;
using System.Windows.Input;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Registre;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed class EntreeRegistreVM(EntreeRegistre entree, bool disponible, bool cochee) : ObservableObject
{
    private bool _estCochee = cochee && disponible;

    public EntreeRegistre Entree => entree;
    public string Emplacement => entree.Emplacement.Replace("HKEY_CURRENT_USER", "HKCU").Replace("HKEY_LOCAL_MACHINE", "HKLM");
    public string Cible => disponible ? entree.Cible : $"{entree.Cible} · nécessite les droits administrateur";
    public bool EstDisponible => disponible;

    public bool EstCochee
    {
        get => _estCochee;
        set => Changer(ref _estCochee, value && disponible);
    }
}

public sealed class FamilleRegistreVM : ObservableObject
{
    private bool _estOuverte;

    public FamilleRegistreVM(FamilleRegistre famille, IReadOnlyList<EntreeRegistreVM> entrees)
    {
        Famille = famille;
        Entrees = entrees;
        foreach (var e in entrees)
            e.PropertyChanged += (_, _) =>
            {
                Signaler(nameof(EstCochee));
                Signaler(nameof(Compte));
            };
    }

    public FamilleRegistre Famille { get; }
    public IReadOnlyList<EntreeRegistreVM> Entrees { get; }
    public string Nom => Famille.Nom;
    public string Description => Famille.Description;
    public bool EstDisponible => Entrees.Any(e => e.EstDisponible);
    public string Compte => $"{Entrees.Count(e => e.EstCochee)} sur {Entrees.Count}";

    public bool EstOuverte
    {
        get => _estOuverte;
        set => Changer(ref _estOuverte, value);
    }

    /// <summary>Vrai si tout est coché, nul si une partie l'est.</summary>
    public bool? EstCochee
    {
        get
        {
            var disponibles = Entrees.Where(e => e.EstDisponible).ToList();
            int coches = disponibles.Count(e => e.EstCochee);
            return coches == 0 ? false : coches == disponibles.Count ? true : null;
        }
        set
        {
            foreach (var e in Entrees)
                e.EstCochee = value ?? false;
        }
    }
}

public sealed class RegistreVM : Section
{
    private IReadOnlyList<FamilleRegistreVM> _resultats = [];
    private string _resume = "Lance une analyse : rien n'est retiré sans aperçu ni confirmation.";
    private bool _occupe;

    public override string Titre => "Registre";
    public override string Icone => "\uE90F";
    public override ICommand Rafraichir => AnalyserCommande;

    public bool EstAdmin { get; } = Privileges.EstAdministrateur();
    public ICommand AnalyserCommande { get; }
    public ICommand RetirerCommande { get; }
    public ICommand RelancerEnAdminCommande { get; }

    public IReadOnlyList<FamilleRegistreVM> Resultats
    {
        get => _resultats;
        private set => Changer(ref _resultats, value);
    }

    public string Resume
    {
        get => _resume;
        private set => Changer(ref _resume, value);
    }

    public RegistreVM()
    {
        AnalyserCommande = new CommandeAsynchrone(AnalyserAsync, () => !_occupe);
        RetirerCommande = new CommandeAsynchrone(RetirerAsync, () => !_occupe && Cochees().Count > 0);
        RelancerEnAdminCommande = new Commande(Elevation.Relancer, () => !EstAdmin);
    }

    private List<EntreeRegistre> Cochees() =>
        Resultats.SelectMany(f => f.Entrees).Where(e => e.EstCochee).Select(e => e.Entree).ToList();

    private async Task AnalyserAsync()
    {
        _occupe = true;
        Resume = "Analyse du registre…";
        try
        {
            var entrees = await Task.Run(() => new NettoyageRegistre(SourcesRegistre.Systeme()).Analyser());
            Resultats = NettoyageRegistre.Familles
                .Select(f => new FamilleRegistreVM(f, entrees.Where(e => e.Famille == f)
                    .Select(e => new EntreeRegistreVM(e, EstAdmin || !e.NecessiteAdmin, f.CocheeParDefaut)).ToList()))
                .Where(f => f.Entrees.Count > 0)
                .ToList();
            Resume = entrees.Count == 0
                ? "Rien à retirer : aucune entrée ne pointe vers un fichier disparu."
                : $"{Mots.Nombre(entrees.Count, "entrée pointe", "entrées pointent")} vers un fichier, un dossier ou un type disparu. Ouvre une famille pour voir son détail.";
        }
        finally { _occupe = false; }
    }

    private async Task RetirerAsync()
    {
        var choisies = Cochees();
        if (MessageBox.Show($"Retirer {Mots.Nombre(choisies.Count, "entrée")} du registre ?\n\n"
                + string.Join("\n", choisies.GroupBy(e => e.Famille.Nom).Select(g => $"• {g.Key} : {g.Count()}"))
                + "\n\nUne sauvegarde .reg est prise avant ; la page Historique la restaure en un clic.",
                "Registre", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
            return;
        _occupe = true;
        try
        {
            var bilan = await Task.Run(() =>
            {
                using var journal = JournalNettoyage.Ouvrir();
                journal.Ecrire("# origine : Registre");
                return NettoyageRegistre.Retirer(choisies, journal);
            });
            await AnalyserAsync();
            Resume = $"{Mots.Nombre(bilan.Retirees, "entrée retirée")}" + (bilan.Laissees > 0 ? $", {Mots.Nombre(bilan.Laissees, "refusée")} par Windows" : "")
                + ". Sauvegarde dans la page Historique.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Resume = $"Retrait arrêté : {e.Message.Trim()} Relance l'analyse ; ce qui aurait déjà été retiré a sa sauvegarde dans la page Historique.";
        }
        finally { _occupe = false; }
    }
}
