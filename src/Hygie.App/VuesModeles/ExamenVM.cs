using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Input;
using Hygie.Coeur.Entretien;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.App.VuesModeles;

/// <summary>Une chose que seul l'utilisateur peut juger : il l'essaie, puis dit ce qu'il en est.</summary>
public sealed class EssaiMaterielVM(string nom, string detail, params (string Nom, Func<Task> Faire)[] gestes) : ObservableObject
{
    private ResultatEssai _resultat;
    private string _message = "";

    public string Nom => nom;
    public string Detail => detail;
    public IReadOnlyList<GesteMaterielVM> Gestes { get; } = gestes.Select(g => new GesteMaterielVM(g.Nom, new CommandeAsynchrone(g.Faire))).ToList();
    public string Message { get => _message; internal set => Changer(ref _message, value); }

    public ResultatEssai Resultat
    {
        get => _resultat;
        set
        {
            if (!Changer(ref _resultat, value))
                return;
            Signaler(nameof(Marche));
            Signaler(nameof(Defaut));
        }
    }

    public bool Marche { get => Resultat == ResultatEssai.Marche; set => Resultat = value ? ResultatEssai.Marche : ResultatEssai.PasEssaye; }
    public bool Defaut { get => Resultat == ResultatEssai.Defaut; set => Resultat = value ? ResultatEssai.Defaut : ResultatEssai.PasEssaye; }

    public override string ToString() => nom;
}

public sealed record GesteMaterielVM(string Nom, ICommand Commande)
{
    public override string ToString() => Nom;
}

/// <summary>Le tour d'un PC d'occasion, ou d'un PC neuf : ce que Windows sait, ce qu'on essaie soi-même, et une fiche à garder.</summary>
public sealed class ExamenVM : Section
{
    private static readonly TimeSpan Ecoute = TimeSpan.FromSeconds(4);

    private readonly EssaiMaterielVM _micro;
    private IReadOnlyList<ConstatVM> _constats = [];
    private IReadOnlyList<Constat> _lus = [];
    private IReadOnlyList<ThemeFiche> _fiche = [];
    private string _message = "", _remarques = "", _etatFiche = "";
    private bool _occupe;

    public override string Titre => "Examen du matériel";
    public override string Icone => "\uE9D9";
    public override ICommand Rafraichir => RegarderCommande;
    public override IEnumerable<(string, string, Action)> Contenu =>
    [
        ("PC d'occasion", "acheter vendre vérifier examiner matériel état fiche leboncoin garantie retour neuf", () => { }),
        ("Pixels morts", "écran point dalle couleur", () => { }), ("Essayer le clavier", "touche bloquée cassée souris clic", () => { }),
        ("Essayer les haut-parleurs et le micro", "son gauche droite voix écouter", () => { }),
    ];

    public IReadOnlyList<EssaiMaterielVM> Essais { get; }
    public ICommand RegarderCommande { get; }
    public ICommand CopierCommande { get; }
    public ICommand EnregistrerCommande { get; }
    public ICommand RelancerEnAdminCommande { get; } = new Commande(Elevation.Relancer);
    public bool PasAdmin { get; } = !Privileges.EstAdministrateur();

    public IReadOnlyList<ConstatVM> Constats { get => _constats; private set { Changer(ref _constats, value); Signaler(nameof(AFiche)); } }
    public bool AFiche => Constats.Count > 0;
    public string Message { get => _message; private set => Changer(ref _message, value); }
    public string EtatFiche { get => _etatFiche; private set => Changer(ref _etatFiche, value); }

    /// <summary>Ce qu'aucun essai ne dit : une rayure, un chargeur qui n'est pas d'origine.</summary>
    public string Remarques { get => _remarques; set => Changer(ref _remarques, value); }

    public ExamenVM()
    {
        _micro = new("Micro", "Parle quatre secondes : Hygie te fait réentendre. Rien n'est enregistré sur le disque.", ("Parler", EcouterAsync));
        Essais =
        [
            new("Écran", "Des pages d'une seule couleur, en plein écran : cherche un point qui n'a pas la même, une tache, un bord qui bave.", ("Voir les couleurs", Fenetre(() => new FenetreEcran()))),
            new("Clavier et souris", "Appuie sur chaque touche : elle se colore. Aucune ne fait rien d'autre pendant l'essai, sauf la touche Windows.", ("Essayer les touches", Fenetre(() => new FenetreClavier()))),
            new("Haut-parleurs", "Une note à gauche, puis à droite. Rien, ou des deux côtés à la fois : regarde d'abord le volume et le casque.",
                ("Gauche", () => JouerAsync(SonsEssai.Note(SonsEssai.Cote.Gauche))), ("Droite", () => JouerAsync(SonsEssai.Note(SonsEssai.Cote.Droite)))),
            _micro,
            new("Caméra", "L'application Caméra de Windows s'ouvre : l'image est-elle nette, le voyant s'allume-t-il ?", ("Ouvrir la caméra", () => { Ouvrir("microsoft.windows.camera:"); return Task.CompletedTask; })),
            new("Prises et chargeur", "Une clé USB dans chaque prise, un écran, un casque, le chargeur : bouge un peu le fil, la charge ne doit pas s'interrompre."),
            new("Charnière, coque et bruit", "Ouvre et ferme l'écran, passe la main dessous après dix minutes, écoute le ventilateur."),
        ];
        RegarderCommande = new CommandeAsynchrone(RegarderAsync, () => !_occupe);
        CopierCommande = new Commande(() => EtatFiche = PressePapiers.Copier(Texte()) ? "Fiche copiée." : "Un autre programme tient le presse-papiers : réessaie.", () => AFiche);
        EnregistrerCommande = new Commande(Enregistrer, () => AFiche);
    }

    public override void Activer()
    {
        if (Demonstration.Active && !AFiche)
            _ = RegarderAsync();
    }

    private static void Ouvrir(string adresse)
    {
        if (!Demonstration.Active)
            Lancement.Ouvrir(adresse);
    }

    private static Func<Task> Fenetre(Func<Window> creer) => () =>
    {
        var fenetre = creer();
        fenetre.Owner = Application.Current.MainWindow;
        fenetre.ShowDialog();
        return Task.CompletedTask;
    };

    private static Task JouerAsync(byte[] son) => Task.Run(() =>
    {
        using var lecteur = new SoundPlayer(new MemoryStream(son));
        lecteur.PlaySync();
    });

    private async Task EcouterAsync()
    {
        if (Demonstration.Active)
            return;
        try
        {
            _micro.Message = "Parle maintenant…";
            var entendu = await Task.Run(() => SonsEssai.Ecouter(Ecoute, CancellationToken.None));
            if (SonsEssai.Force(entendu) < SonsEssai.Silence)
            {
                _micro.Message = "Rien entendu. Regarde s'il est coupé (une touche ou un bouton du casque), et si Windows le laisse aux applications : Paramètres, Confidentialité, Microphone.";
                return;
            }
            _micro.Message = "Voici ce qu'il a entendu…";
            await JouerAsync(SonsEssai.Voix(entendu));
            _micro.Message = "Si ta voix était claire, il marche.";
        }
        catch (InvalidOperationException e) { _micro.Message = e.Message; }
    }

    private async Task RegarderAsync()
    {
        _occupe = true;
        Message = "Hygie regarde ce PC…";
        try
        {
            if (Demonstration.Active)
                (_lus, _fiche) = (Demonstration.ExamenDuPc(), Demonstration.Fiche());
            else
            {
                var (releve, nonLus) = await ExamenMateriel.LireAsync(CancellationToken.None);
                _fiche = await Task.Run(FichePc.Lire);
                _lus = ExamenMateriel.Juger(releve, DateTime.Now);
                Message = Lectures.Dire(nonLus);
            }
            Constats = _lus.Select(c => new ConstatVM(c)).ToList();
            if (Demonstration.Active)
                Message = "";
            else if (Message.EndsWith('…'))
                Message = "";
        }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            Suivi.NoterErreur("examen", e);
            Message = $"Windows n'a pas répondu : {e.Message.Trim()}";
        }
        finally
        {
            _occupe = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private string Texte() => ExamenMateriel.EnTexte(DateTime.Now, _fiche, _lus, Essais.Select(e => (e.Nom, e.Resultat)).ToList(), Remarques);

    private void Enregistrer()
    {
        var dialogue = new SaveFileDialog { Title = Langue.T("Enregistrer la fiche"), Filter = Langue.T("Texte (*.txt)|*.txt"), FileName = Langue.T($"Examen du PC {DateTime.Now:yyyy-MM-dd}.txt") };
        if (dialogue.ShowDialog() != true)
            return;
        try
        {
            File.WriteAllText(dialogue.FileName, Langue.T(Texte()));
            EtatFiche = "Fiche enregistrée. Garde-la : elle dit dans quel état était le PC ce jour-là.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { EtatFiche = $"Pas enregistrée : {e.Message.Trim()}"; }
    }
}
