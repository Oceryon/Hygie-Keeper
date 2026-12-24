using System.Windows.Input;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Securite;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

/// <summary>Une case de « Que s'est-il passé ? ».</summary>
public sealed class CasArnaqueVM(CasArnaque cas, string nom, ArnaqueVM page) : ObservableObject
{
    public string Nom => nom;

    public bool Coche
    {
        get => page.Cas.HasFlag(cas);
        set => page.Cocher(cas, value);
    }

    internal void Relire() => Signaler(nameof(Coche));

    public override string ToString() => nom;
}

public sealed class TraceArnaqueVM(TraceArnaque trace)
{
    public string Titre => trace.Titre;
    public string Detail => trace.Detail;
    public IReadOnlyList<string> Lignes => trace.Lignes;
    public bool EstAlerte => trace.Niveau == Niveau.Alerte;
    public bool EstBon => false;
    public string Bouton => trace.Bouton;
    public ICommand AllerCommande { get; } = new Commande(() =>
    {
        if (trace.Lien.Contains(" › ", StringComparison.Ordinal))
            FenetrePrincipaleVM.Courante?.Aller(trace.Lien);
        else if (Demonstration.Active)
            return;
        else if (trace.Chemin is { } fichier)
            EnvoiCorbeille.Montrer(fichier);
        else
            Lancement.Ouvrir(trace.Lien);
    });

    public override string ToString() => $"{Titre} : {Detail}";
}

public sealed record DepuisQuand(string Nom, int Jours)
{
    public override string ToString() => Nom;
}

/// <summary>« Je crois que je me suis fait avoir » : quoi faire, dans l'ordre, et ce qui est arrivé sur le PC depuis.</summary>
public sealed class ArnaqueVM : Section
{
    private IReadOnlyList<EtapeCessionVM> _etapes = [];
    private IReadOnlyList<TraceArnaqueVM>? _traces;
    private IReadOnlyList<string> _outils = [];
    private DepuisQuand _depuis;
    private string _bilan = "", _message = "";
    private bool _occupe, _lu;

    public override string Titre => Arnaque.Page;
    public override string Icone => "\uE7BA";
    public override ICommand Rafraichir => RegarderCommande;
    public override IEnumerable<(string, string, Action)> Contenu =>
        [("Je crois que je me suis fait avoir", "arnaque escroquerie piratage pirate hameçonnage phishing faux support technicien banque virement carte prise en main distance anydesk teamviewer", () => { })];

    public CasArnaque Cas { get; private set; }
    public IReadOnlyList<CasArnaqueVM> LesCas { get; }
    public IReadOnlyList<DepuisQuand> Durees { get; } = [new("Aujourd'hui", 0), new("Hier", 1), new("Depuis une semaine", 7), new("Depuis un mois", 30)];
    public ICommand RegarderCommande { get; }
    public ICommand RecommencerCommande { get; }

    public DepuisQuand Depuis { get => _depuis; set { if (value is not null) Changer(ref _depuis, value); } }
    public IReadOnlyList<EtapeCessionVM> Etapes { get => _etapes; private set { Changer(ref _etapes, value); Signaler(nameof(ADesGestes)); } }
    public bool ADesGestes => Etapes.Count > 0;
    public IReadOnlyList<TraceArnaqueVM>? Traces { get => _traces; private set => Changer(ref _traces, value); }
    public string Bilan { get => _bilan; private set => Changer(ref _bilan, value); }
    public string Message { get => _message; private set => Changer(ref _message, value); }

    public ArnaqueVM()
    {
        _depuis = Durees[0];
        LesCas =
        [
            new(CasArnaque.Main, "Quelqu'un a pris la main sur mon PC", this), new(CasArnaque.Argent, "J'ai payé, ou donné ma carte ou mes codes bancaires", this),
            new(CasArnaque.Secret, "J'ai donné un mot de passe ou un code reçu", this), new(CasArnaque.Fichier, "J'ai ouvert un fichier, installé un programme ou collé une commande", this),
            new(CasArnaque.Page, "Une page ou un message m'annonce un virus", this),
        ];
        RegarderCommande = new CommandeAsynchrone(RegarderAsync, () => !_occupe);
        RecommencerCommande = new Commande(Recommencer, () => Cas != CasArnaque.Aucun);
    }

    public override void Activer()
    {
        if (_lu)
            return;
        _lu = true;
        Cas = Demonstration.Active ? CasArnaque.Main | CasArnaque.Secret : Preferences.Lire().ArnaqueCas;
        foreach (var c in LesCas)
            c.Relire();
        Montrer();
        if (Demonstration.Active)
            _ = RegarderAsync();
    }

    internal void Cocher(CasArnaque cas, bool coche)
    {
        Cas = coche ? Cas | cas : Cas & ~cas;
        if (!Demonstration.Active)
            Preferences.Modifier(p => p.ArnaqueCas = Cas);
        Montrer();
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>Une nouvelle mésaventure repart d'une liste vierge.</summary>
    private void Recommencer()
    {
        Cas = CasArnaque.Aucun;
        if (!Demonstration.Active)
            Preferences.Modifier(p =>
            {
                p.ArnaqueCas = CasArnaque.Aucun;
                p.ArnaqueFaite.Clear();
            });
        foreach (var c in LesCas)
            c.Relire();
        (Traces, Bilan) = (null, "");
        Montrer();
    }

    private void Montrer()
    {
        var faites = Demonstration.Active ? ["couper"] : Preferences.Lire().ArnaqueFaite;
        Etapes = Arnaque.Gestes(Cas, _outils).Select((e, i) => new EtapeCessionVM(e, i + 1, faites.Contains(e.Cle), Faire)).ToList();
        Compter();
    }

    private void Compter() => Message = Etapes.Count == 0 ? "" : Etapes.Count(e => e.Faite) is var n && n == Etapes.Count ? "Tout est coché."
        : $"{Mots.Nombre(n, "geste coché")} sur {Etapes.Count}. Hygie retient tes coches.";

    private void Faire(string cle, bool faite)
    {
        if (!Demonstration.Active)
            Preferences.Modifier(p =>
            {
                p.ArnaqueFaite.Remove(cle);
                if (faite)
                    p.ArnaqueFaite.Add(cle);
            });
        Compter();
    }

    private async Task RegarderAsync()
    {
        _occupe = true;
        Bilan = "Hygie regarde ce PC…";
        try
        {
            var depuis = DateTime.Today.AddDays(-Depuis.Jours);
            var bilan = Demonstration.Active ? Demonstration.Arnaque() : await Task.Run(() => Arnaque.Examiner(depuis));
            Traces = bilan.Traces.Select(t => new TraceArnaqueVM(t)).ToList();
            _outils = bilan.Outils;
            Montrer();
            Bilan = ((bilan.Traces.Count == 0 ? $"Rien de neuf depuis le {depuis:dd/MM/yyyy}, là où Hygie sait regarder. Cela ne prouve pas que tout va bien : suis quand même la liste."
                : "Regarde chaque ligne et demande-toi si tu l'as voulue. Hygie ne peut pas le savoir à ta place.") + " " + Lectures.Dire(bilan.NonLus)).Trim();
        }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            Suivi.NoterErreur("arnaque", e);
            Bilan = $"Windows n'a pas répondu : {e.Message.Trim()}";
        }
        finally
        {
            _occupe = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }
}
