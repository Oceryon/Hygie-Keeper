using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows.Input;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Registre;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

/// <summary>Une chose à régler, cochée d'avance ; une fois réglée, son bilan prend la place du détail.</summary>
/// <param name="page">Celle où la régler à la main, et dont l'état est à relire ensuite.</param>
/// <param name="faire">Nul quand il n'y a rien à faire.</param>
public sealed class LigneReglageVM(string nom, string detail, string page, Func<Task<string>>? faire) : ObservableObject
{
    private bool _estCochee = faire is not null;
    private bool _modifiable = faire is not null;
    private string _detail = detail;

    public string Nom => nom;
    public string Page => page;
    public string Detail { get => _detail; private set => Changer(ref _detail, value); }
    public bool EstCochee { get => _estCochee; set => Changer(ref _estCochee, value); }
    public bool Modifiable { get => _modifiable; internal set => Changer(ref _modifiable, value); }

    internal async Task FaireAsync()
    {
        Detail = "En cours…";
        try { Detail = await faire!(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or Win32Exception or System.Security.SecurityException)
        {
            Detail = $"Non réglé : {e.Message.Trim()}";
        }
    }
}

/// <summary>
/// Le nettoyage, le registre et les logiciels à la suite, depuis l'Accueil. D'abord ce que chacun ferait, chiffré ; rien ne
/// commence avant « Régler ». Mêmes limites que le nettoyage planifié : catégories d'origine, logiciels ouverts sautés.
/// </summary>
public sealed class ToutReglerVM : ObservableObject
{
    private readonly Func<IReadOnlyList<string>, Task> _fait;
    private bool _ouvert, _occupe, _fini;
    private string _resume = "";

    public ObservableCollection<LigneReglageVM> Lignes { get; } = [];
    public ICommand PreparerCommande { get; }
    public ICommand ReglerCommande { get; }
    public ICommand FermerCommande { get; }

    public bool Ouvert { get => _ouvert; private set => Changer(ref _ouvert, value); }
    public string Resume { get => _resume; private set => Changer(ref _resume, value); }

    /// <summary>« Régler » n'a de sens qu'avec au moins une chose à faire, et une seule fois.</summary>
    public bool PeutRegler => !_fini && Lignes.Any(l => l.Modifiable);
    public string TexteFermer => PeutRegler ? "Annuler" : "Fermer";

    /// <param name="fait">Reçoit les pages dont l'état a changé.</param>
    public ToutReglerVM(Func<IReadOnlyList<string>, Task> fait)
    {
        _fait = fait;
        PreparerCommande = new CommandeAsynchrone(PreparerAsync, () => !_occupe);
        ReglerCommande = new CommandeAsynchrone(ReglerAsync, () => !_occupe && PeutRegler && Lignes.Any(l => l.EstCochee));
        FermerCommande = new Commande(() => Ouvert = false, () => !_occupe);
    }

    private async Task PreparerAsync()
    {
        _occupe = Ouvert = true;
        _fini = false;
        Lignes.Clear();
        Boutons();
        Resume = "Hygie regarde ce qu'il y a à faire. Rien n'est modifié pour l'instant.";
        try
        {
            foreach (var ligne in Demonstration.Active ? Demonstration.ARegler() : [await NettoyageAsync(), await RegistreAsync(), await LogicielsAsync()])
                Lignes.Add(ligne);
            Resume = Lignes.Any(l => l.Modifiable) ? "Décoche ce que tu ne veux pas, puis « Régler ». Rien n'a encore été modifié." : "Rien à régler : tout est déjà propre et à jour.";
        }
        catch
        {
            Ouvert = false;
            throw;
        }
        finally
        {
            _occupe = false;
            Boutons();
        }
    }

    private async Task ReglerAsync()
    {
        if (Demonstration.Active)
            return;
        _occupe = _fini = true;
        foreach (var l in Lignes)
            l.Modifiable = false;
        Boutons();
        var choisies = Lignes.Where(l => l.EstCochee).ToList();
        try
        {
            for (int i = 0; i < choisies.Count; i++)
            {
                Resume = $"{choisies[i].Nom}, {i + 1} sur {choisies.Count}… Tu peux changer de page.";
                await choisies[i].FaireAsync();
            }
            Resume = "Terminé. La page Historique garde la trace de ce qui est parti.";
        }
        finally
        {
            _occupe = false;
            Boutons();
        }
        await _fait(choisies.Select(l => l.Page).ToList());
    }

    private void Boutons()
    {
        Signaler(nameof(PeutRegler));
        Signaler(nameof(TexteFermer));
        CommandManager.InvalidateRequerySuggested();
    }

    // --- Nettoyage ---

    private static async Task<LigneReglageVM> NettoyageAsync()
    {
        var apercu = await Task.Run(() => NettoyageAutomatique.Apercevoir(CatalogueNettoyage.Toutes(), Privileges.EstAdministrateur(), CancellationToken.None, Preferences.Lire().CasesNettoyage));
        var sautees = Sautees(apercu.Sautees);
        return new("Nettoyage", apercu.Elements == 0 ? $"Rien à nettoyer.{sautees}"
            : $"{FormatTaille.Texte(apercu.Octets)} à supprimer définitivement ({Mots.Nombre(apercu.Elements, "élément")}) : {string.Join(", ", apercu.Categories.Select(c => c.Nom))}.{sautees}",
            "Nettoyage", apercu.Elements == 0 ? null : () => NettoyerAsync(apercu.Categories));
    }

    private static string Sautees(IReadOnlyList<string> sautees) => sautees.Count == 0 ? "" : $" Laissé de côté : {string.Join(", ", sautees)}.";

    /// <summary>Seulement les catégories montrées : un logiciel fermé entre-temps n'en ajoute pas une que personne n'a vue.</summary>
    private static async Task<string> NettoyerAsync(IReadOnlyList<ICategorieNettoyage> categories)
    {
        var bilan = await Task.Run(() =>
        {
            using var journal = JournalNettoyage.Ouvrir();
            journal.Ecrire("# origine : Tout régler");
            var b = NettoyageAutomatique.Executer(categories, Privileges.EstAdministrateur(), journal, CancellationToken.None);
            Historique.Ajouter("Tout régler", b.Octets, b.Elements);
            return b;
        });
        return $"{FormatTaille.Texte(bilan.Octets)} libérés." + (bilan.Ignores == 0 ? "" : $" {Mots.Nombre(bilan.Ignores, "fichier en cours d'utilisation laissé", "fichiers en cours d'utilisation laissés")} en place.")
            + Sautees(bilan.Sautees);
    }

    // --- Registre ---

    private static async Task<LigneReglageVM> RegistreAsync()
    {
        var entrees = await Task.Run(() => new NettoyageRegistre(SourcesRegistre.Systeme()).Proposees(Privileges.EstAdministrateur()));
        return new("Registre", entrees.Count == 0 ? "Aucune entrée orpheline." : $"{Mots.Nombre(entrees.Count, "entrée orpheline", "entrées orphelines")} à retirer, après une sauvegarde qui se restaure depuis l'Historique.",
            "Registre", entrees.Count == 0 ? null : RetirerAsync);

        async Task<string> RetirerAsync()
        {
            var bilan = await Task.Run(() =>
            {
                using var journal = JournalNettoyage.Ouvrir();
                journal.Ecrire("# origine : Tout régler");
                return NettoyageRegistre.Retirer(entrees, journal);
            });
            return $"{Mots.Nombre(bilan.Retirees, "entrée retirée")}{(bilan.Laissees == 0 ? "" : $", {Mots.Nombre(bilan.Laissees, "refusée")} par Windows")}. Sauvegarde dans l'Historique.";
        }
    }

    // --- Logiciels ---

    private const int NomsMontres = 5;

    private static async Task<LigneReglageVM> LogicielsAsync()
    {
        IReadOnlyList<MiseAJour> liste;
        try { liste = VeilleLogiciels.Connue ? VeilleLogiciels.Liste : await MisesAJour.ListerProposeesAsync(); }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception) { return new("Logiciels", $"Non cherchés : {e.Message.Trim()}", VerificationGenerale.PageLogiciels, null); }
        var choisis = liste.Where(p => p.ADemander).ToList();
        if (choisis.Count == 0)
            return new("Logiciels", "À jour, d'après winget.", VerificationGenerale.PageLogiciels, null);
        var noms = string.Join(", ", choisis.Take(NomsMontres).Select(p => p.Nom)) + (choisis.Count > NomsMontres ? $" et {Mots.Nombre(choisis.Count - NomsMontres, "autre")}" : "");
        return new("Logiciels", $"{Mots.Nombre(choisis.Count, "mise à jour", "mises à jour")} par winget : {noms}. Ferme-les d'abord : leur installation peut les fermer sans prévenir.",
            VerificationGenerale.PageLogiciels, () => FenetrePrincipaleVM.Courante!.Partie<MisesAJourVM>().InstallerSansDemanderAsync(choisis.Select(p => p.Id).ToList()));
    }
}
