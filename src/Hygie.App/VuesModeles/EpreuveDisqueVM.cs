using System.Windows;
using System.Windows.Input;
using Hygie.Coeur.Entretien;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

/// <summary>Une clé, une carte ou un disque : est-il rapide, est-il aussi grand qu'il le dit, se relit-il encore ?</summary>
public sealed class EpreuveDisqueVM : TravailVM
{
    private const string Titre = "Vérifier un disque";
    private IReadOnlyList<Lecteur> _lecteurs = [];
    private Lecteur? _lecteur;
    private string _illisibles = "";

    public IReadOnlyList<Lecteur> Lecteurs { get => _lecteurs; private set => Changer(ref _lecteurs, value); }
    public Lecteur? Lecteur
    {
        get => _lecteur;
        set
        {
            if (!Changer(ref _lecteur, value))
                return;
            (Message, EstAlerte, Illisibles) = ("", false, "");
            Signaler(nameof(Refus));
        }
    }

    /// <summary>Pourquoi celui-ci ne peut pas être rempli ; vide s'il le peut.</summary>
    public string Refus => Lecteur is { } l ? EpreuveDisque.RefusCapacite(l) ?? "" : "";

    /// <summary>Les fichiers abîmés, un par ligne.</summary>
    public string Illisibles { get => _illisibles; private set => Changer(ref _illisibles, value); }

    public ICommand ActualiserCommande { get; }
    public ICommand MesurerCommande { get; }
    public ICommand RemplirCommande { get; }
    public ICommand RelireCommande { get; }

    public EpreuveDisqueVM()
    {
        ActualiserCommande = new Commande(Lister, () => !EnCours);
        MesurerCommande = new CommandeAsynchrone(MesurerAsync, () => !EnCours && Lecteur is not null);
        RemplirCommande = new CommandeAsynchrone(RemplirAsync, () => !EnCours && Lecteur is not null && Refus.Length == 0);
        RelireCommande = new CommandeAsynchrone(RelireAsync, () => !EnCours && Lecteur is not null);
    }

    public void Ouvrir()
    {
        if (!EnCours)
            Lister();
        if (Demonstration.Active)
            (Message, EstAlerte) = Demonstration.Epreuve();
    }

    private void Lister()
    {
        var avant = Lecteur;
        Lecteurs = Demonstration.Active ? Demonstration.Lecteurs() : Volumes.Lister();
        // Ce qu'on vient de brancher d'abord : c'est lui qu'on est venu vérifier.
        Lecteur = Lecteurs.FirstOrDefault(l => l.Volume == avant?.Volume) ?? Lecteurs.FirstOrDefault(l => l.Externe) ?? Lecteurs.FirstOrDefault();
    }

    private IProgress<AvanceEpreuve> Cadencer() => new Cadence<AvanceEpreuve>(a =>
        Avancer(a.Part, $"{a.Etape}, {FormatTaille.Texte(a.Octets)}" + (a.Reste > TimeSpan.FromSeconds(5) ? $", encore {Mots.Duree(a.Reste)} environ" : "")));

    private Task MesurerAsync() => Demonstration.Active ? Task.CompletedTask : MenerAsync("disque", $"Hygie écrit puis relit un gigaoctet sur {Lecteur!.Lettre}", async jeton =>
    {
        var (lecteur, avance) = (Lecteur!, Cadencer());
        return (EpreuveDisque.Phrase(await Task.Run(() => EpreuveDisque.Mesurer(lecteur, avance, jeton), jeton)), false);
    });

    private async Task RemplirAsync()
    {
        if (Demonstration.Active)
            return;
        var lecteur = Lecteur!;
        if (MessageBox.Show($"Vérifier la vraie taille de {lecteur.Lettre} ?\n\nHygie remplit la place libre ({FormatTaille.Texte(lecteur.Libre)}), la relit, puis efface ce qu'elle a écrit. Tes fichiers ne bougent pas. "
                + "Mais si ce disque ment sur sa taille, cet essai peut écraser ce qu'il contient déjà : fais-le sur un disque vide, ou dont tu as une copie.\n\nCela peut prendre des heures. Tu peux arrêter quand tu veux.",
                Titre, MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        await MenerAsync("disque", $"Hygie remplit la place libre de {lecteur.Lettre}, puis la relira. Ne le débranche pas.", async jeton =>
        {
            var avance = Cadencer();
            return EpreuveDisque.Phrase(await Task.Run(() => EpreuveDisque.Remplir(lecteur, avance, jeton), jeton));
        });
        Suivi.Noter("disque", $"Vraie taille : {Message}");
    }

    private Task RelireAsync() => Demonstration.Active ? Task.CompletedTask : MenerAsync("disque", $"Hygie relit chaque fichier de {Lecteur!.Lettre} sans rien y changer.", async jeton =>
    {
        var (lecteur, avance) = (Lecteur!, Cadencer());
        Illisibles = "";
        var r = await Task.Run(() => EpreuveDisque.Relire(lecteur, avance, jeton), CancellationToken.None);
        Illisibles = string.Join("\n", r.Illisibles);
        return EpreuveDisque.Phrase(r);
    });
}
