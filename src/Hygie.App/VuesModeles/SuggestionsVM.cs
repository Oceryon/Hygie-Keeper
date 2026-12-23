using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Input;
using Hygie.Coeur.Suggestions;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed class ElementSuggestionVM : ObservableObject
{
    /// <summary>Ce que disent les lecteurs d'écran.</summary>
    public override string ToString() => Nom;

    private bool _estCoche;

    public ElementSuggestionVM(ElementSuggestion element, SuggestionVM parent)
    {
        Element = element;
        bool fichiers = parent.EstJetable;
        bool tropGros = fichiers && Corbeille.Prevoir([(element.Cible, element.Taille)]).Refuses.Count > 0;
        EstJetable = fichiers && !tropGros;
        Detail = element.Detail + (tropGros ? " · ne tient pas dans la Corbeille : à supprimer toi-même dans l'Explorateur" : "");
        (Libelle, var action) = element.Type switch
        {
            TypeElement.Programme => ("Voir", new Action(() => FenetrePrincipaleVM.Courante!.Aller<ProgrammesVM>().Montrer(element.Cible))),
            TypeElement.Dossier when !fichiers => ("Analyser", () => FenetrePrincipaleVM.Courante!.Aller<EspaceVM>().Examiner(element.Cible)),
            TypeElement.Fichier or TypeElement.Dossier => ("Montrer", () => EnvoiCorbeille.Montrer(element.Cible)),
            _ => ("", () => { }),
        };
        ActionCommande = new Commande(action);
        GarderCommande = new Commande(() => parent.Page.Ecarter(() => Reponses.Jamais(element.Id), $"« {element.Nom} » : gardé, Hygie n'en parlera plus."));
    }

    public ElementSuggestion Element { get; }
    public string Nom => Element.Nom;
    public string Detail { get; }
    public string Taille => Element.Taille > 0 ? FormatTaille.Texte(Element.Taille) : "";
    public string Libelle { get; }
    public bool EstJetable { get; }
    public bool PeutGarder => Element.Id.Length > 0;
    public ICommand ActionCommande { get; }
    public ICommand GarderCommande { get; }

    public bool EstCoche
    {
        get => _estCoche;
        set => Cocher(ref _estCoche, value);
    }
}

public sealed class SuggestionVM : ObservableObject
{
    /// <summary>Ce que disent les lecteurs d'écran.</summary>
    public override string ToString() => Titre;

    private readonly Suggestion _suggestion;
    private bool _estOuverte;

    public SuggestionVM(Suggestion suggestion, SuggestionsVM page, bool ouverte)
    {
        _suggestion = suggestion;
        _estOuverte = ouverte;
        Page = page;
        Elements = suggestion.Elements.Select(e => new ElementSuggestionVM(e, this)).ToList();
        AgirCommande = new Commande(Agir);
        BasculerCommande = new Commande(() => EstOuverte = !EstOuverte);
        PlusTardCommande = new Commande(() => page.Ecarter(() => Reponses.PlusTard(suggestion.Id, DateTime.Now), $"« {suggestion.Titre} » reviendra le {DateTime.Now.AddMonths(1):d MMMM}, si c'est encore vrai."));
        JamaisCommande = new Commande(() => page.Ecarter(() => Reponses.Jamais(suggestion.Id), $"« {suggestion.Titre} » ne sera plus proposé."));
        CorbeilleCommande = new Commande(Jeter, () => Elements.Any(e => e.EstCoche));
    }

    public SuggestionsVM Page { get; }

    /// <summary>On vient de l'Accueil pour elle : la page défile jusqu'à elle.</summary>
    public bool EstDemandee { get; init; }
    public string Id => _suggestion.Id;
    public string Titre => _suggestion.Titre;
    public string Raison => _suggestion.Raison;
    public string Compte => Elements.Count == 0 ? "" : $"{Elements.Count} élément{(Elements.Count > 1 ? "s" : "")}"
        + (_suggestion.Taille > 0 ? $" · {FormatTaille.Texte(_suggestion.Taille)}" : "");
    public bool EstJetable => _suggestion.Jetable;
    public bool PeutJeter => Elements.Any(e => e.EstJetable);
    public bool ADesElements => Elements.Count > 0;
    public string LibelleSuite => _suggestion.Suite?.Libelle ?? "";
    public string LibelleListe => EstOuverte ? "Replier" : "Voir la liste";
    public IReadOnlyList<ElementSuggestionVM> Elements { get; }

    public ICommand AgirCommande { get; }
    public ICommand BasculerCommande { get; }
    public ICommand PlusTardCommande { get; }
    public ICommand JamaisCommande { get; }
    public ICommand CorbeilleCommande { get; }

    public bool EstOuverte
    {
        get => _estOuverte;
        private set
        {
            if (Changer(ref _estOuverte, value))
                Signaler(nameof(LibelleListe));
        }
    }

    private void Agir()
    {
        if (_suggestion.Suite is not { } suite)
            return;
        switch (suite.Type)
        {
            case TypeSuite.Page:
                FenetrePrincipaleVM.Courante?.Aller(suite.Cible);
                break;
            case TypeSuite.SauvegardeWindows:
                Lancement.Ouvrir("control.exe", "/name Microsoft.FileHistory");
                break;
            default:
                Lancement.Ouvrir(suite.Cible);
                break;
        }
    }

    private void Jeter()
    {
        var choisis = Elements.Where(e => e.EstCoche).Select(e => (e.Element.Cible, e.Element.Taille)).ToList();
        if (EnvoiCorbeille.Demander(Titre, choisis) is { } partis)
            Page.ApresEnvoi(partis);
    }
}

/// <summary>
/// Ce que l'utilisateur est seul à pouvoir trancher. Cinq suggestions au plus, sans note ni compteur de
/// « problèmes » ; chacune se traite, se repousse d'un mois ou ne revient plus.
/// </summary>
public sealed class SuggestionsVM : Section
{
    private const int Affichees = 5;

    private ResultatExamen? _examen;
    private bool _enCours;
    private string _resume = "";
    private string _notes = "";
    private string _erreur = "";
    private Conseil? _conseil;
    private int _decalage;
    private bool _aDesEcartees;
    private string _reponse = "";
    private string? _demandee;
    private Dictionary<string, DateTime?> _avant = [];

    public SuggestionsVM()
    {
        // Ce qu'on est en train de cocher ne se décoche pas tout seul : la page se refera à la prochaine visite.
        VeilleLogiciels.Change += () =>
        {
            if (!Suggestions.Any(s => s.Elements.Any(e => e.EstCoche)))
                Montrer();
        };
        ExaminerCommande = new CommandeAsynchrone(ExaminerAsync, () => !EnCours);
        ToutReproposerCommande = new Commande(() => Ecarter(Reponses.ToutReproposer, "Tout est de nouveau proposé."));
        AnnulerCommande = new Commande(() =>
        {
            Regler(() => Preferences.Modifier(p => p.SuggestionsEcartees = _avant));
            Reponse = "";
            Montrer();
        });
        ConseilSuivantCommande = new Commande(() =>
        {
            _decalage++;
            ChoisirConseil();
        });
        ConseilComprisCommande = new Commande(() =>
        {
            if (_conseil is { } c)
                Regler(() => Preferences.Modifier(p => p.ConseilsCompris.Add(c.Id)));
            ChoisirConseil();
        });
    }

    public override string Titre => "Suggestions";
    public override string Icone => "";
    public override ICommand Rafraichir => ExaminerCommande;

    public ObservableCollection<SuggestionVM> Suggestions { get; } = [];
    public ICommand ExaminerCommande { get; }
    public ICommand ToutReproposerCommande { get; }

    /// <summary>Défait la dernière réponse, et elle seule.</summary>
    public ICommand AnnulerCommande { get; }

    /// <summary>Ce que la dernière réponse a changé ; vide, il n'y a rien à annuler.</summary>
    public string Reponse
    {
        get => _reponse;
        private set => Changer(ref _reponse, value);
    }
    public ICommand ConseilSuivantCommande { get; }
    public ICommand ConseilComprisCommande { get; }

    public bool EnCours
    {
        get => _enCours;
        private set => Changer(ref _enCours, value);
    }

    public string Resume
    {
        get => _resume;
        private set => Changer(ref _resume, value);
    }

    public string Notes
    {
        get => _notes;
        private set => Changer(ref _notes, value);
    }

    public string Erreur
    {
        get => _erreur;
        private set => Changer(ref _erreur, value);
    }

    public bool ADesEcartees
    {
        get => _aDesEcartees;
        private set => Changer(ref _aDesEcartees, value);
    }

    public string ConseilTitre => _conseil?.Titre ?? "";
    public string ConseilRaison => _conseil?.Raison ?? "";

    /// <summary>Déplie cette suggestion et y mène.</summary>
    public void Ouvrir(string id)
    {
        _demandee = id;
        Montrer();
    }

    public override void Activer()
    {
        Reponse = "";
        ChoisirConseil();
        if (EnCours)
            return;
        // L'Accueil a pu en faire un plus récent.
        if (Examen.Dernier() is { } dernier && (_examen is null || dernier.Date > _examen.Date))
            _examen = dernier;
        if (_examen is null || DateTime.Now - _examen.Date > TimeSpan.FromDays(1))
            ExaminerCommande.Execute(null);
        else
            _ = ActualiserAsync();
    }

    private async Task ActualiserAsync()
    {
        // Les images de la documentation montrent un PC inventé.
        if (Demonstration.Active)
        {
            Montrer();
            return;
        }
        var examen = _examen!;
        ResultatExamen actualise;
        try { actualise = await Task.Run(() => Examen.Actualiser(examen)); }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            // Les suggestions du dernier examen restent bonnes à lire.
            Suivi.NoterErreur("suggestions", e);
            actualise = examen;
        }
        // Un nouvel examen a pu finir entre-temps : il est plus juste.
        if (ReferenceEquals(_examen, examen))
            _examen = actualise;
        Montrer();
    }

    private async Task ExaminerAsync()
    {
        EnCours = true;
        Erreur = "";
        Resume = "Examen de tes dossiers et de tes programmes… Rien n'est modifié.";
        try { _examen = await Examen.ExecuterAsync(CancellationToken.None); }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            Suivi.NoterErreur("suggestions", e);
            Resume = "";
            Erreur = $"L'examen s'est arrêté : {e.Message.Trim()}" + (_examen is null ? "" : " Les suggestions affichées sont celles d'avant.");
        }
        finally { EnCours = false; }
        Montrer();
    }

    private void Montrer()
    {
        if (_examen is null || EnCours)
            return;
        var ouvertes = Suggestions.Where(s => s.EstOuverte).Select(s => s.Id).ToHashSet();
        var ecartees = Preferences.Lire().SuggestionsEcartees;
        var restantes = Reponses.Filtrer([.. VeilleLogiciels.Suggestions(), .. _examen.Suggestions], ecartees, DateTime.Now);
        Suggestions.Clear();
        foreach (var s in restantes.Take(Affichees))
            Suggestions.Add(new SuggestionVM(s, this, ouvertes.Contains(s.Id) || s.Id == _demandee) { EstDemandee = s.Id == _demandee });
        _demandee = null;
        int autres = restantes.Count - Suggestions.Count;
        Compte = restantes.Count == 0 ? "" : $"{restantes.Count}";
        Resume = (restantes.Count == 0 ? "Rien à proposer pour l'instant." : autres > 0 ? $"Les {Affichees} plus utiles ; {Mots.Nombre(autres, "autre viendra ensuite", "autres viendront ensuite")}." : "De la plus utile à la moins pressée.")
            + (Suggestion.GainTexte(restantes) is { Length: > 0 } gain ? $" {char.ToUpper(gain[0])}{gain[1..]}." : "")
            + $" Examiné le {_examen.Date:dd/MM/yyyy à HH:mm}.";
        Notes = string.Join("\n", _examen.Notes);
        ADesEcartees = ecartees.Keys.Any(id => Reponses.EstEcartee(ecartees, id, DateTime.Now));
        CommandManager.InvalidateRequerySuggested();
    }

    internal void Ecarter(Action reponse, string message)
    {
        _avant = new(Preferences.Lire().SuggestionsEcartees);
        Reponse = Regler(reponse) ? message : "";
        Montrer();
    }

    private bool Regler(Action changement)
    {
        try
        {
            changement();
            Erreur = "";
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Erreur = $"Ta réponse n'a pas pu être enregistrée : {e.Message.Trim()}";
            return false;
        }
    }

    internal void ApresEnvoi(int partis)
    {
        _ = ActualiserAsync().ContinueWith(_ => Resume = $"{Mots.Nombre(partis, "élément envoyé")} à la Corbeille. Vide-la pour récupérer réellement la place.",
            TaskScheduler.FromCurrentSynchronizationContext());
    }

    private void ChoisirConseil()
    {
        _conseil = Conseils.Choisir(Preferences.Lire().ConseilsCompris, DateTime.Now, _decalage);
        Signaler(nameof(ConseilTitre));
        Signaler(nameof(ConseilRaison));
    }
}
