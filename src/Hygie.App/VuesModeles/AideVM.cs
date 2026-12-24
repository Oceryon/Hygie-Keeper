using System.IO;
using System.Windows.Input;
using Hygie.Coeur.Depannage;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.App.VuesModeles;

/// <summary>« Demander de l'aide » : un seul texte à relire puis à donner à qui sait aider. Hygie ne l'envoie à personne.</summary>
public sealed class AideVM : Section
{
    private string _probleme = "", _texte = "", _message = "";
    private bool _occupe;

    public override string Titre => DossierAide.Page;
    public override string Icone => "\uE897";
    public override IEnumerable<(string, string, Action)> Contenu => [("Demander de l'aide", "forum ami dépanneur envoyer résumé fiche diagnostic support partager", () => { })];

    public ICommand PreparerCommande { get; }
    public ICommand CopierCommande { get; }
    public ICommand EnregistrerCommande { get; }

    public string Probleme { get => _probleme; set => Changer(ref _probleme, value); }

    /// <summary>Ce qui partira, tel quel : l'utilisateur peut en retirer ce qu'il veut.</summary>
    public string Texte { get => _texte; set { Changer(ref _texte, value); Signaler(nameof(EstPret)); } }
    public bool EstPret => Texte.Length > 0;
    public string Message { get => _message; private set => Changer(ref _message, value); }

    public AideVM()
    {
        PreparerCommande = new CommandeAsynchrone(PreparerAsync, () => !_occupe);
        CopierCommande = new Commande(() => Message = PressePapiers.Copier(Texte) ? "Copié. Colle-le dans ton message." : "Un autre programme tient le presse-papiers : réessaie.", () => EstPret);
        EnregistrerCommande = new Commande(Enregistrer, () => EstPret);
    }

    public override void Activer()
    {
        if (!Demonstration.Active || EstPret)
            return;
        Probleme = Langue.T("Depuis hier, l'image se fige quand je lance un jeu.");
        _ = PreparerAsync();
    }

    private async Task PreparerAsync()
    {
        _occupe = true;
        Message = "Hygie réunit ce qu'il faut…";
        try
        {
            var maintenant = DateTime.Now;
            var releves = Demonstration.Active ? Demonstration.Aide() : await Task.Run(() => DossierAide.Lire(maintenant));
            var identite = Demonstration.Active ? [] : await Task.Run(DossierAide.Identite);
            // Traduit avant d'être nettoyé : les crochets qui remplacent un nom ne sont pas des mots à traduire.
            Texte = DossierAide.Nettoyer(Langue.T(DossierAide.EnTexte(Probleme, releves, maintenant)), identite);
            Message = "Relis-le avant de l'envoyer. Les noms de personne, de PC et de réseau en sont retirés quand Hygie les reconnaît ; ceux de tes programmes y restent.";
        }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            Suivi.NoterErreur("aide", e);
            Message = $"Windows n'a pas répondu : {e.Message.Trim()}";
        }
        finally
        {
            _occupe = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private void Enregistrer()
    {
        var dialogue = new SaveFileDialog { Title = Langue.T("Enregistrer la demande d'aide"), Filter = Langue.T("Texte (*.txt)|*.txt"), FileName = Langue.T($"Demande d'aide {DateTime.Now:yyyy-MM-dd}.txt") };
        if (dialogue.ShowDialog() != true)
            return;
        try
        {
            File.WriteAllText(dialogue.FileName, Texte);
            Message = "Enregistré. Joins ce fichier à ton message.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Message = $"Pas enregistré : {e.Message.Trim()}"; }
    }
}
