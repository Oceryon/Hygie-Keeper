using System.Windows.Input;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

/// <summary>
/// L'affichage simple : quatre gros boutons à la place du menu, pour qui n'a pas envie d'apprendre Hygie. Les pages
/// derrière sont les mêmes ; rien n'est interdit, seulement rangé.
/// </summary>
public sealed class SimpleVM : ObservableObject
{
    private bool _verifie;

    /// <summary>C'est lui qui vérifie, et qui sait où en est le PC.</summary>
    public AccueilVM Accueil { get; }

    /// <summary>Les gestes que la famille propose, et de quoi lui demander de l'aide.</summary>
    public AideRecueVM Aide { get; } = new();

    public ICommand VerifierCommande { get; }
    public ICommand PanneCommande { get; }
    public ICommand FichierCommande { get; }
    public ICommand ArnaqueCommande { get; }
    public ICommand CompletCommande { get; }

    /// <summary>L'état du PC se montre une fois demandé : personne n'a à lire un bilan en arrivant.</summary>
    public bool MontreEtat { get => _verifie; private set => Changer(ref _verifie, value); }

    public SimpleVM(FenetrePrincipaleVM fenetre, AccueilVM accueil)
    {
        Accueil = accueil;
        VerifierCommande = new Commande(() =>
        {
            Vider();
            MontreEtat = true;
            // Celle de l'heure suffit : la refaire prend une minute pour redire la même chose.
            if (!Demonstration.Active && !(DerniereVerification.Lire() is { } d && DateTime.Now - d.Date < TimeSpan.FromHours(1)))
                accueil.VerifierCommande.Execute(null);
        });
        PanneCommande = new Commande(() => Partir("Ça ne marche pas"));
        ArnaqueCommande = new Commande(() => Partir(Hygie.Coeur.Securite.Arnaque.Page));
        FichierCommande = new Commande(() => Partir("Ça ne marche pas › Un fichier perdu"));
        CompletCommande = new Commande(() => fenetre.ChoisirSimple(false));

        void Partir(string lieu)
        {
            Vider();
            fenetre.Aller(lieu);
        }
    }

    /// <summary>Lu à voix haute par un lecteur d'écran.</summary>
    public override string ToString() => "Affichage simple";

    internal void Vider()
    {
        MontreEtat = false;
        Aide.Ouvrir();
    }
}
