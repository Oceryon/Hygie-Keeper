using System.IO;
using System.Windows.Input;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.App.VuesModeles;

public sealed class NavigateurFavorisVM(FavorisNavigateur favoris)
{
    public string Titre => favoris.Titre;
    public string Detail => $"{Mots.Nombre(favoris.Sites, "favori")}, le {favoris.Date:dd/MM/yyyy à HH:mm}";
    public override string ToString() => $"{Titre}, {Detail}";
}

/// <summary>Onglet « Favoris » de la page Sauvegarde : ceux des navigateurs, copiés avec le reste et rendus sur un autre PC.</summary>
public sealed class FavorisVM : TravailVM
{
    private IReadOnlyList<NavigateurFavorisVM> _navigateurs = [];
    private string _sauves = "", _racine = "";
    private bool _avecLaSauvegarde = true, _regle;

    public IReadOnlyList<NavigateurFavorisVM> Navigateurs { get => _navigateurs; private set => Changer(ref _navigateurs, value); }

    /// <summary>Ce que la sauvegarde branchée en garde ; vide s'il n'y en a pas.</summary>
    public string Sauves { get => _sauves; private set => Changer(ref _sauves, value); }

    /// <summary>Une sauvegarde est réglée : la case a un sens.</summary>
    public bool Regle { get => _regle; private set => Changer(ref _regle, value); }

    public bool AvecLaSauvegarde
    {
        get => _avecLaSauvegarde;
        set
        {
            if (!Changer(ref _avecLaSauvegarde, value) || Demonstration.Active)
                return;
            try
            {
                Preferences.Modifier(p =>
                {
                    foreach (var s in p.Sauvegardes)
                        s.Favoris = value;
                });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Message = $"Réglage pas enregistré : {e.Message}"; }
        }
    }

    public ICommand EnregistrerCommande { get; }
    public ICommand RendreCommande { get; }

    public FavorisVM()
    {
        EnregistrerCommande = new CommandeAsynchrone(EnregistrerAsync, () => !EnCours && Navigateurs.Count > 0);
        RendreCommande = new CommandeAsynchrone(RendreAsync, () => !EnCours && _racine.Length > 0);
    }

    public async void Ouvrir()
    {
        if (Demonstration.Active)
        {
            (Navigateurs, Regle, _racine) = (Demonstration.FavorisDesNavigateurs().Select(f => new NavigateurFavorisVM(f)).ToList(), true, @"E:\exemple");
            Sauves = Dire([new("Chrome", DateTime.Today.AddDays(-4), ""), new("Firefox", DateTime.Today.AddDays(-19), "")]);
            CommandManager.InvalidateRequerySuggested();
            return;
        }
        if (EnCours)
            return;
        try
        {
            var (navigateurs, racine, sauves, reglages) = await Task.Run(() =>
            {
                var reglages = Preferences.Lire().Sauvegardes.Where(s => s.EstChoisie).ToList();
                var tenue = reglages.Select(s => Volumes.Retrouver(s.Volume)).OfType<string>().Select(ReglageSauvegarde.Racine).Select(r => (Racine: r, Sauves: Favoris.Sauves(r))).FirstOrDefault(r => r.Sauves.Count > 0);
                return (Favoris.Lister(), tenue.Racine ?? "", tenue.Sauves ?? [], reglages);
            });
            Navigateurs = navigateurs.Select(f => new NavigateurFavorisVM(f)).ToList();
            (_racine, Sauves, Regle) = (racine, Dire(sauves), reglages.Count > 0);
            Changer(ref _avecLaSauvegarde, reglages.Count == 0 || reglages.Any(s => s.Favoris), nameof(AvecLaSauvegarde));
            if (navigateurs.Count == 0 && Message.Length == 0)
                Message = "Aucun favori dans Chrome, Edge, Brave, Vivaldi, Opera ou Firefox sur ce compte.";
        }
        catch (Exception e) when (ErreurWindows.Est(e)) { Suivi.NoterErreur("favoris", e); }
        CommandManager.InvalidateRequerySuggested();
    }

    private static string Dire(IReadOnlyList<FavorisSauves> sauves) => sauves.Count == 0 ? ""
        : $"Ta sauvegarde garde ceux de {string.Join(", ", sauves.DistinctBy(s => s.Titre).Select(s => $"{s.Titre} ({s.Date:dd/MM/yyyy})"))}.";

    private async Task EnregistrerAsync()
    {
        if (Demonstration.Active)
            return;
        var dialogue = new OpenFolderDialog { Title = Langue.T("Où enregistrer tes favoris ?") };
        if (dialogue.ShowDialog() != true)
            return;
        await MenerAsync("favoris", "Hygie les écrit…", async jeton =>
        {
            int n = await Task.Run(() => Favoris.Exporter(Favoris.Lister(), dialogue.FolderName, DateTime.Now), jeton);
            return ($"{Mots.Nombre(n, "fichier écrit", "fichiers écrits")} dans {dialogue.FolderName}, un par navigateur. {Importer}", false);
        });
    }

    private const string Importer = "Pour les reprendre : dans le navigateur, menu des favoris, « Importer », puis « Fichier HTML ».";

    private async Task RendreAsync()
    {
        if (Demonstration.Active || Produit.DonneesDEssai)
        {
            Message = "Données d'essai : rien n'est posé.";
            return;
        }
        await MenerAsync("favoris", "Hygie les copie…", async jeton =>
        {
            var dossier = await Task.Run(() => Favoris.Rendre(_racine, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)), jeton);
            if (dossier is null)
                return ("Cette sauvegarde n'a pas de favoris.", false);
            Lancement.Ouvrir(dossier);
            return ($"Posés dans {dossier}. {Importer}", false);
        });
    }
}
