using System.Windows;
using System.Windows.Input;
using Hygie.Coeur.Depannage;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

/// <summary>Un problème, sur son bouton.</summary>
public sealed class SymptomeVM(Symptome symptome, string nom, string icone, string mots, DepannageVM page) : ObservableObject
{
    private bool _choisi;

    public Symptome Symptome => symptome;
    public string Nom => nom;
    public string Icone => icone;

    /// <summary>D'autres mots par lesquels la recherche y mène.</summary>
    public string Mots => mots;

    /// <summary>Choisir, c'est regarder : un lecteur d'écran sélectionne la tuile sans jamais cliquer dessus.</summary>
    public bool Choisi
    {
        get => _choisi;
        set
        {
            if (value && !_choisi)
                _ = page.RegarderAsync(symptome);
            // Refusé pendant qu'Hygie regarde déjà : la tuile reprend l'état de la page.
            Signaler(nameof(Choisi));
        }
    }

    internal void Marquer(bool choisi) => Changer(ref _choisi, choisi, nameof(Choisi));

    public override string ToString() => nom;
}

public sealed class ControleVM(Controle controle, DepannageVM page, bool estAdmin)
{
    public string Nom => controle.Nom;
    public string Detail => controle.Detail;
    public bool EstAlerte => controle.Niveau == Niveau.Alerte;
    public bool EstBon => controle.Niveau == Niveau.Bon;
    public bool AGeste => controle.Geste is not null;
    public string Libelle => controle.Geste is { DemandeAdmin: true } && !estAdmin ? "Ouvrir Hygie en administrateur" : controle.Geste?.Nom ?? "";
    public ICommand GesteCommande { get; } = new CommandeAsynchrone(() => page.FaireAsync(controle.Geste!), () => controle.Geste is not null && !page.Occupe);

    /// <summary>Ce que disent les lecteurs d'écran.</summary>
    public override string ToString() => $"{Nom} : {Detail}";
}

/// <summary>« Ça ne marche pas » : on part du problème, pas du réglage qui le cause.</summary>
public sealed class DepannageVM : Section
{
    private Symptome? _dernier;
    private bool _occupe;
    private string _conclusion = "", _message = "";
    private bool _alerte;
    private IReadOnlyList<ControleVM> _controles = [];
    private IReadOnlyList<string> _essais = [];

    public override string Titre => "Ça ne marche pas";
    public override string Icone => "\uE90F";
    public override ICommand Rafraichir => EncoreCommande;
    public override IEnumerable<(string, string, Action)> Contenu => Symptomes.Select(s => (s.Nom, s.Mots, new Action(() => _ = RegarderAsync(s.Symptome))));

    public bool EstAdmin { get; } = Privileges.EstAdministrateur();
    public IReadOnlyList<SymptomeVM> Symptomes { get; }
    public ICommand EncoreCommande { get; }

    public IReadOnlyList<ControleVM> Controles { get => _controles; private set => Changer(ref _controles, value); }
    public IReadOnlyList<string> Essais { get => _essais; private set { Changer(ref _essais, value); Signaler(nameof(AReponse)); } }
    public bool AReponse => Essais.Count > 0;
    public string Conclusion { get => _conclusion; private set => Changer(ref _conclusion, value); }
    public string Message { get => _message; private set => Changer(ref _message, value); }
    public bool EstAlerte { get => _alerte; private set => Changer(ref _alerte, value); }
    public bool Occupe { get => _occupe; private set => Changer(ref _occupe, value); }

    public DepannageVM()
    {
        Symptomes =
        [
            new(Symptome.Son, "Pas de son", "\uE74F", "audio haut-parleur casque volume muet enceinte", this),
            new(Symptome.Micro, "On ne m'entend pas", "\uE720", "micro microphone voix appel visio", this),
            new(Symptome.Camera, "Caméra noire", "\uE722", "webcam image visio", this),
            new(Symptome.Internet, "Pas d'Internet", "\uE774", "réseau box wifi connexion sites dns", this),
            new(Symptome.Bluetooth, "Bluetooth", "\uE702", "manette souris écouteurs association", this),
            new(Symptome.Imprimante, "L'imprimante", "\uE749", "impression imprimer bloquée papier", this),
            new(Symptome.Usb, "Clé ou disque USB", "\uE88E", "usb branché reconnu lettre", this),
        ];
        EncoreCommande = new CommandeAsynchrone(() => _dernier is { } s ? RegarderAsync(s) : Task.CompletedTask, () => _dernier is not null && !Occupe);
    }

    public Task RegarderAsync(Symptome symptome) => RegarderAsync(symptome, "");

    private async Task RegarderAsync(Symptome symptome, string dit)
    {
        if (Occupe)
            return;
        _dernier = symptome;
        foreach (var s in Symptomes)
            s.Marquer(s.Symptome == symptome);
        Occupe = true;
        Message = dit.Length > 0 ? dit : "Hygie regarde…";
        try
        {
            Montrer(Demonstration.Active ? Demonstration.Depannage(symptome) : await Constats.RegarderAsync(symptome));
            Message = dit;
        }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            Suivi.NoterErreur("dépannage", e);
            Message = $"Windows n'a pas répondu : {e.Message.Trim()}";
        }
        finally
        {
            Occupe = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private void Montrer(Verdict v)
    {
        Controles = v.Controles.Select(c => new ControleVM(c, this, EstAdmin)).ToList();
        Conclusion = v.Conclusion;
        EstAlerte = v.Cause is not null;
        Essais = v.Essais;
    }

    internal async Task FaireAsync(Geste geste)
    {
        if (Demonstration.Active)
            return;
        if (geste.Genre == GenreGeste.Ouvrir)
        {
            Lancement.Ouvrir(geste.Cible);
            return;
        }
        if (geste.DemandeAdmin && !EstAdmin)
        {
            Elevation.Relancer(1);
            return;
        }
        if (geste.Genre == GenreGeste.Impression && MessageBox.Show(
                "Débloquer l'impression ?\n\nLe service d'impression s'arrête, tous les documents en attente sont effacés, puis il redémarre. Il faudra relancer l'impression de ce qui n'était pas sorti.",
                Titre, MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        Occupe = true;
        Message = "Un instant…";
        var raison = await Constats.FaireAsync(geste);
        Occupe = false;
        Suivi.Noter("dépannage", raison is null ? $"{geste.Nom} : fait." : $"{geste.Nom} : refusé.");
        // Regarder de nouveau est la seule preuve que le geste a servi.
        if (_dernier is { } s)
            await RegarderAsync(s, raison is null ? "C'est fait. Voici ce que Windows dit maintenant." : raison);
    }
}
