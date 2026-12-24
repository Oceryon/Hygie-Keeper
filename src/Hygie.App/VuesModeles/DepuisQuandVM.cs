using System.Windows.Input;
using Hygie.Coeur.Depannage;
using Hygie.Coeur.Systeme;
using Genre = Hygie.Coeur.Depannage.Souci;
using Dates = Hygie.Coeur.Depannage.DepuisQuand;

namespace Hygie.App.VuesModeles;

public sealed record ChoixSouci(string Nom, Souci Valeur);

public sealed class ChangementVM(Changement changement)
{
    public string Nom => changement.Nom;
    public string Detail => changement.Detail;
    public string Quand
    {
        get
        {
            var date = changement.JourSeul ? $"{changement.Date:dd/MM}" : $"{changement.Date:dd/MM à HH:mm}";
            return changement.Genre switch
            {
                GenreChangement.Windows => $"Mise à jour de Windows posée le {date}",
                GenreChangement.Pilote => $"Pilote changé le {date}",
                GenreChangement.MisAJour => $"Mis à jour le {date}",
                GenreChangement.Retire => $"Désinstallé le {date}",
                GenreChangement.Service => $"Vu par Hygie le {date}",
                GenreChangement.Hygie => $"Fait par Hygie le {date}",
                _ => $"Installé le {date}",
            };
        }
    }

    /// <summary>Le geste qui permet d'écarter ce suspect, sans rien décider à la place de personne.</summary>
    public string Essai => changement.Genre switch
    {
        GenreChangement.Pilote => "Pour essayer sans : Gestionnaire de périphériques, l'appareil, Propriétés, onglet Pilote, « Restaurer le pilote ».",
        GenreChangement.Windows => "Pour essayer sans : dans l'historique de Windows Update, « Désinstaller des mises à jour ».",
        GenreChangement.Service => "Pour essayer sans : page Démarrage, mets ce service en « Manuel », puis redémarre.",
        GenreChangement.Hygie => "L'Historique dit ce qu'Hygie a fait ce jour-là, et rend ce qu'elle a sauvegardé.",
        _ => "",
    };

    public string Bouton => changement.Genre switch
    {
        GenreChangement.Pilote => "Gestionnaire de périphériques",
        GenreChangement.Windows => "Historique de Windows Update",
        GenreChangement.Service => "Démarrage",
        GenreChangement.Hygie => "Historique",
        _ => "Programmes",
    };

    public ICommand OuvrirCommande => new Commande(() =>
    {
        switch (changement.Genre)
        {
            case GenreChangement.Pilote when !Demonstration.Active: Lancement.Ouvrir("devmgmt.msc"); break;
            case GenreChangement.Windows when !Demonstration.Active: Lancement.Ouvrir("ms-settings:windowsupdate-history"); break;
            case GenreChangement.Service: FenetrePrincipaleVM.Courante?.Aller("Démarrage"); break;
            case GenreChangement.Hygie: FenetrePrincipaleVM.Courante?.Aller("Historique"); break;
            case GenreChangement.Installe or GenreChangement.MisAJour or GenreChangement.Retire: FenetrePrincipaleVM.Courante?.Aller("Programmes › Programmes"); break;
        }
    });

    public override string ToString() => $"{Nom}, {Quand}";
}

/// <summary>« Ça marchait hier » : ce qui a changé sur le PC juste avant que le souci commence.</summary>
public sealed class DepuisQuandVM : Section
{
    public override string Titre => "Depuis quand ?";
    public override string Icone => "\uE787";
    public override ICommand Rafraichir => Enquete.ChercherCommande;
    public override IEnumerable<(string, string, Action)> Contenu =>
        [("Ce qui a changé avant que ça ne marche plus", "hier marchait avant pilote mise à jour installé changement date commencé cause", () => { })];

    public EnqueteDatesVM Enquete { get; } = new();

    public override void Activer() => Enquete.Ouvrir();
}

public sealed class EnqueteDatesVM : TravailVM
{
    private Epoque _epoque;
    private IReadOnlyList<Epoque> _epoques;
    private ChoixSouci _souci;
    private IReadOnlyList<Changement> _tous = [];
    private Rapprochement _montre = new([], []);
    private string _notes = "";
    private bool _cherche;

    public IReadOnlyList<Epoque> Epoques { get => _epoques; private set => Changer(ref _epoques, value); }
    public IReadOnlyList<ChoixSouci> Soucis { get; } =
    [
        new("autre chose", Genre.Autre), new("le son", Genre.Son), new("l'image, l'écran, les jeux", Genre.Image), new("Internet, le Wi-Fi, le Bluetooth", Genre.Reseau), new("l'imprimante", Genre.Impression),
        new("un appareil branché", Genre.Appareil), new("le PC est lent", Genre.Lenteur), new("un logiciel", Genre.Logiciel),
    ];

    public Epoque Epoque { get => _epoque; set { if (value is not null && Changer(ref _epoque, value) && _cherche) ChercherCommande.Execute(null); } }
    public ChoixSouci Souci { get => _souci; set { if (value is not null && Changer(ref _souci, value) && _cherche) Montrer(); } }
    public string Notes { get => _notes; private set => Changer(ref _notes, value); }
    public IReadOnlyList<ChangementVM> Premiers => _montre.Premiers.Select(c => new ChangementVM(c)).ToList();
    public IReadOnlyList<ChangementVM> Autres => _montre.Autres.Select(c => new ChangementVM(c)).ToList();
    public bool APremiers => _montre.Premiers.Count > 0;
    public bool AAutres => _montre.Autres.Count > 0;
    public string TitreAutres => APremiers ? "Le reste, au cas où" : "Ce qui a changé";

    public ICommand ChercherCommande { get; }
    public ICommand RestaurerCommande { get; } = new Commande(() => { if (!Demonstration.Active) Lancement.Ouvrir("rstrui.exe"); });

    public EnqueteDatesVM()
    {
        _epoques = Dates.Epoques(DateTime.Now);
        (_epoque, _souci) = (_epoques[1], Soucis[0]);
        ChercherCommande = new CommandeAsynchrone(ChercherAsync, () => !EnCours);
    }

    public void Ouvrir()
    {
        if (!Demonstration.Active || _cherche)
            return;
        (_souci, _tous, _cherche) = (Soucis[1], Demonstration.Changements(), true);
        Signaler(nameof(Souci));
        Montrer();
    }

    /// <summary>Un jour précis, donné par une autre page.</summary>
    public void Le(DateTime jour, Souci souci)
    {
        var precis = Dates.Le(jour);
        Epoques = [precis, .. Dates.Epoques(DateTime.Now)];
        _cherche = false;
        (Epoque, Souci) = (precis, Soucis.First(s => s.Valeur == souci));
        ChercherCommande.Execute(null);
    }

    private Task ChercherAsync() => Demonstration.Active ? Task.CompletedTask : MenerAsync("depuis quand", "Hygie relit ce que Windows a noté ces jours-là…", async jeton =>
    {
        // Hygie peut rester ouverte des jours : « hier » se recalcule.
        int rang = Epoques.ToList().IndexOf(Epoque) - (Epoques.Count - Dates.Epoques(DateTime.Now).Count);
        var epoque = rang >= 0 ? Dates.Epoques(DateTime.Now)[rang] : Epoque;
        var (changements, nonLus) = await Task.Run(() => Dates.Lire(epoque), jeton);
        (_tous, _cherche) = (changements, true);
        Notes = Lectures.Dire(nonLus);
        Montrer();
        return (Message, false);
    });

    private void Montrer()
    {
        _montre = Dates.Rapprocher(_tous, Souci.Valeur);
        foreach (var nom in (string[])[nameof(Premiers), nameof(Autres), nameof(APremiers), nameof(AAutres), nameof(TitreAutres)])
            Signaler(nom);
        Message = _tous.Count == 0 ? "Windows n'a rien noté de changé dans les quatre jours d'avant. La cause est sans doute ailleurs : un câble, un réglage, l'appareil lui-même."
            : $"{Mots.Nombre(_tous.Count, "changement")} dans les quatre jours d'avant." + (Souci.Valeur == Genre.Autre ? "" : APremiers ? $" {Mots.Nombre(_montre.Premiers.Count, "peut toucher", "peuvent toucher")} à ce souci." : " Aucun ne touche clairement à ce souci.");
        CommandManager.InvalidateRequerySuggested();
    }
}
