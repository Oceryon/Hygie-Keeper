using System.Windows.Input;
using Hygie.Coeur.Entretien;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed class EtapeCessionVM(EtapeCession etape, int rang, bool faite, Action<string, bool> cocher) : ObservableObject
{
    private bool _faite = faite;

    public string Nom => $"{rang}. {etape.Nom}";
    public string Detail => etape.Detail;
    public bool EstAlerte => etape.Niveau == Niveau.Alerte;
    public string Bouton => etape.Bouton;
    public bool ABouton => etape.Bouton.Length > 0;
    public ICommand AllerCommande { get; } = new Commande(() =>
    {
        if (etape.Lien.Contains(" › ", StringComparison.Ordinal))
            FenetrePrincipaleVM.Courante?.Aller(etape.Lien);
        else if (!Demonstration.Active)
            Lancement.Ouvrir(etape.Lien);
    });

    public bool Faite
    {
        get => _faite;
        set
        {
            if (Changer(ref _faite, value))
                cocher(etape.Cle, value);
        }
    }

    public override string ToString() => Nom;
}

/// <summary>Donner, vendre ou jeter ce PC sans rien y perdre et sans rien y laisser.</summary>
public sealed class CessionVM : Section
{
    private readonly Fraicheur _lecture = new();
    private IReadOnlyList<EtapeCessionVM> _etapes = [];
    private string _message = "";
    private bool _occupe;

    public override string Titre => "Céder ce PC";
    public override string Icone => "\uE8EE";
    public override ICommand Rafraichir => ActualiserCommande;
    public override IEnumerable<(string, string, Action)> Contenu => [("Donner ou vendre ce PC", "céder réinitialiser effacer jeter recycler licences", () => { })];
    public ICommand ActualiserCommande { get; }
    public IReadOnlyList<EtapeCessionVM> Etapes { get => _etapes; private set => Changer(ref _etapes, value); }
    public string Message { get => _message; private set => Changer(ref _message, value); }

    public CessionVM() => ActualiserCommande = new CommandeAsynchrone(LireAsync, () => !_occupe);

    public override void Activer()
    {
        if (Demonstration.Active)
            Montrer(Demonstration.Cession(), []);
        else if (!_occupe && _lecture.Reprendre())
            _ = LireAsync();
    }

    private async Task LireAsync()
    {
        if (Demonstration.Active)
            return;
        _occupe = true;
        if (Etapes.Count == 0)
            Message = "Hygie regarde où en est ce PC…";
        try
        {
            var etat = await Task.Run(() => Cession.Lire(CancellationToken.None));
            Montrer(etat, Preferences.Lire().CessionFaite);
        }
        catch (Exception e) when (ErreurWindows.Est(e)) { Message = $"Windows n'a pas répondu : {e.Message.Trim()}"; }
        finally
        {
            _occupe = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private void Montrer(EtatCession etat, IReadOnlyCollection<string> faites)
    {
        Etapes = Cession.Etapes(etat, DateTime.Now).Select((e, i) => new EtapeCessionVM(e, i + 1, faites.Contains(e.Cle), Cocher)).ToList();
        Compter();
    }

    private void Compter() => Message = Etapes.Count(e => e.Faite) is var n && n == Etapes.Count ? "Tout est coché." : $"{Mots.Nombre(n, "étape cochée", "étapes cochées")} sur {Etapes.Count}. Hygie retient tes coches.";

    private void Cocher(string cle, bool faite)
    {
        if (!Demonstration.Active)
            Preferences.Modifier(p =>
            {
                p.CessionFaite.Remove(cle);
                if (faite)
                    p.CessionFaite.Add(cle);
            });
        Compter();
    }
}
