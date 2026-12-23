using System.IO;
using System.Windows.Input;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

/// <summary>Onglet « Essayer » de la page Sauvegarde : rendre quelques fichiers au hasard, les ouvrir, dire s'ils sont bons.</summary>
public sealed class EssaiVM : ObservableObject
{
    private string _message = "";
    private string _quand = "";
    private bool _occupe;
    private EssaiRendu? _rendu;

    public ICommand CommencerCommande { get; }
    public ICommand OuvrirCommande { get; }
    public ICommand ToutVaBienCommande { get; }
    public ICommand ProblemeCommande { get; }

    public EssaiVM()
    {
        CommencerCommande = new CommandeAsynchrone(CommencerAsync, () => !Occupe);
        OuvrirCommande = new Commande(() => Lancement.Ouvrir("explorer.exe", $"\"{Rendu!.Dossier}\""), () => ARendu && !Demonstration.Active);
        ToutVaBienCommande = new Commande(ToutVaBien, () => ARendu);
        ProblemeCommande = new Commande(Probleme, () => ARendu);
    }

    public EssaiRendu? Rendu
    {
        get => _rendu;
        private set
        {
            if (Changer(ref _rendu, value))
                Signaler(nameof(ARendu));
        }
    }

    public bool ARendu => Rendu is not null;

    public bool Occupe
    {
        get => _occupe;
        private set => Changer(ref _occupe, value);
    }

    public string Message
    {
        get => _message;
        private set => Changer(ref _message, value);
    }

    /// <summary>À quand remonte le dernier essai.</summary>
    public string Quand
    {
        get => _quand;
        private set => Changer(ref _quand, value);
    }

    public void Relire() => Quand = Preferences.Lire().Sauvegarde is not { EstChoisie: true } s ? "Aucune sauvegarde n'est réglée : commence par l'onglet « Copier »."
        : s.DernierEssai is { } d ? $"Dernier essai réussi le {d:dd/MM/yyyy}. Hygie en repropose un au bout d'un an."
        : "Aucun essai encore. Hygie en propose un par an sur l'Accueil.";

    private async Task CommencerAsync()
    {
        Rendu = null;
        if (Demonstration.Active)
        {
            Rendu = new(@"C:\Users\moi\Documents\Essai de restauration", ["plage au soir.jpg", "bail.pdf", "chapitre 12.docx", "budget maison.xlsx", "anniversaire.mp4"], []);
            return;
        }
        Occupe = true;
        Message = "Choix de quelques fichiers au hasard…";
        try
        {
            var dossier = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), $"Essai de restauration {DateTime.Now:yyyy-MM-dd HH-mm}");
            (Rendu, Message) = await Task.Run(() => Essayer(dossier));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Message = $"L'essai s'est arrêté : {e.Message}"; }
        finally { Occupe = false; }
    }

    private static (EssaiRendu?, string) Essayer(string dossier)
    {
        if (Preferences.Lire().Sauvegarde is not { EstChoisie: true } reglage)
            return (null, "Aucune sauvegarde n'est réglée : commence par l'onglet « Copier ».");
        if (Volumes.Retrouver(reglage.Volume) is not { } lecteur)
            return (null, $"{reglage.ARetablir}, puis recommence.");
        if (Produit.DonneesDEssai)
            return (null, "Données d'essai : rien n'est posé.");
        var choisis = EssaiRestauration.Choisir(ReglageSauvegarde.Racine(lecteur), Random.Shared, CancellationToken.None);
        if (choisis.Count == 0)
            return (null, "La sauvegarde ne contient encore ni photo, ni document, ni film à ouvrir.");
        var rendu = EssaiRestauration.Rendre(choisis, dossier, CancellationToken.None);
        return rendu.Fautes.Count == 0 ? (rendu, "")
            : (rendu.Fichiers.Count == 0 ? null : rendu, $"Le disque de sauvegarde a mal rendu {string.Join(", ", rendu.Fautes)}. Lance « Contrôler les copies » dans l'onglet « Copier », et prévois un second endroit.");
    }

    private void ToutVaBien()
    {
        var maintenant = DateTime.Now;
        Preferences.Modifier(p => { if (p.Sauvegarde is { } s) s.DernierEssai = maintenant; });
        // Ce ne sont que des copies : elles partent à la Corbeille, d'où elles reviennent encore.
        if (!Demonstration.Active && Rendu is { } rendu && Directory.Exists(rendu.Dossier))
            Corbeille.Envoyer([rendu.Dossier]);
        Rendu = null;
        Message = "Noté : ta sauvegarde sait rendre tes fichiers. Ces copies d'essai sont dans la Corbeille.";
        Relire();
    }

    private void Probleme() => Message = "Ouvre le même fichier à sa place d'origine sur le PC. S'il ne s'ouvre pas non plus, la copie est fidèle et c'est l'original qui est abîmé : cherche une version plus ancienne dans « Retrouver ». "
        + "S'il s'ouvre, lance « Contrôler les copies » dans l'onglet « Copier » : le disque de sauvegarde est à surveiller, ou à remplacer.";
}
