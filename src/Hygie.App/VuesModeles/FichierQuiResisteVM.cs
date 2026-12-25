using System.IO;
using System.Windows;
using System.Windows.Input;
using Hygie.Coeur.Depannage;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.App.VuesModeles;

public sealed class TeneurVM(Teneur teneur, ResistanceVM page)
{
    public string Nom => teneur.Nom;
    public string Detail => teneur.Genre switch
    {
        GenreTeneur.Fenetre => "Enregistre ton travail, puis ferme-le.",
        GenreTeneur.Service => "Un service de Windows ou d'un logiciel. Il rend souvent le fichier de lui-même ; sinon, redémarre le PC.",
        GenreTeneur.Explorateur => "Ferme les fenêtres ouvertes sur ce dossier et le volet d'aperçu ; sinon, redémarre le PC.",
        GenreTeneur.Windows => "Windows lui-même. Redémarre le PC : il le rendra.",
        _ => "Il tourne sans fenêtre : quitte-le depuis son icône près de l'horloge, ou redémarre le PC.",
    };
    public bool SeFerme => teneur.Genre == GenreTeneur.Fenetre;
    public ICommand FermerCommande { get; } = new CommandeAsynchrone(() => page.FermerAsync(teneur), () => page.Libre);

    public override string ToString() => $"{Nom}. {Detail}";
}

public sealed class ObstacleVM(Obstacle obstacle, string examine, ResistanceVM page)
{
    /// <summary>Dans un dossier, dire lequel de ses fichiers est en cause.</summary>
    public string Fichier => obstacle.Chemin == examine ? "" : Path.GetFileName(obstacle.Chemin);
    public string Texte => obstacle.Texte;
    public bool EstAlerte => obstacle.Genre == ObstacleFichier.Deguise;
    public string NomPropose => obstacle.NomPropose ?? "";
    public ICommand RenommerCommande { get; } = new CommandeAsynchrone(() => page.RenommerAsync(obstacle), () => page.Libre);

    public override string ToString() => Fichier.Length == 0 ? Texte : $"{Fichier}. {Texte}";
}

/// <summary>Un fichier qui ne s'ouvre pas, ne se renomme pas ou ne se supprime pas.</summary>
public sealed class FichierQuiResisteVM : Section
{
    public override string Titre => "Un fichier qui résiste";
    public override string Icone => "\uE72E";
    public override ICommand Rafraichir => Examen.RevoirCommande;
    public override IEnumerable<(string, string, Action)> Contenu =>
        [("Supprimer un fichier utilisé par un autre programme", "impossible effacer ouvert bloqué verrouillé en cours d'utilisation accès refusé renommer déplacer", () => { }),
         ("Ouvrir un fichier que rien n'ouvre", "extension inconnue heic pages format logiciel avec quoi nom trop long chemin", () => { })];

    public ResistanceVM Examen { get; } = new();

    public override void Activer() => Examen.Ouvrir();
}

public sealed class ResistanceVM : TravailVM
{
    private string _chemin = "";
    private IReadOnlyList<TeneurVM> _teneurs = [];
    private IReadOnlyList<ObstacleVM> _obstacles = [];

    public string Chemin { get => _chemin; private set { Changer(ref _chemin, value); Signaler(nameof(EstChoisi)); } }
    public bool EstChoisi => Chemin.Length > 0;
    public IReadOnlyList<TeneurVM> Teneurs { get => _teneurs; private set { Changer(ref _teneurs, value); Signaler(nameof(EstTenu)); } }
    public bool EstTenu => Teneurs.Count > 0;
    public IReadOnlyList<ObstacleVM> Obstacles { get => _obstacles; private set => Changer(ref _obstacles, value); }

    public ICommand FichierCommande { get; }
    public ICommand DossierCommande { get; }
    public ICommand RevoirCommande { get; }
    public ICommand MontrerCommande { get; }

    public ResistanceVM()
    {
        FichierCommande = new CommandeAsynchrone(ChoisirFichierAsync, () => !EnCours);
        DossierCommande = new CommandeAsynchrone(ChoisirDossierAsync, () => !EnCours);
        RevoirCommande = new CommandeAsynchrone(() => ExaminerAsync(Chemin), () => !EnCours && EstChoisi);
        MontrerCommande = new Commande(() => { if (!Demonstration.Active) EnvoiCorbeille.Montrer(Chemin); }, () => EstChoisi);
    }

    public void Ouvrir()
    {
        if (Demonstration.Active)
            Message = Montrer(Demonstration.Resistance());
    }

    private async Task ChoisirFichierAsync()
    {
        if (Demonstration.Active)
            return;
        // Sans vérification, un nom que Windows refuse ou un raccourci se choisit quand même : ce sont eux qu'on cherche.
        var dialogue = new OpenFileDialog { Title = Langue.T("Quel fichier résiste ?"), DereferenceLinks = false, ValidateNames = false };
        if (dialogue.ShowDialog() == true)
            await ExaminerAsync(dialogue.FileName);
    }

    private async Task ChoisirDossierAsync()
    {
        if (Demonstration.Active)
            return;
        var dialogue = new OpenFolderDialog { Title = Langue.T("Quel dossier résiste ?") };
        if (dialogue.ShowDialog() == true)
            await ExaminerAsync(dialogue.FolderName);
    }

    /// <summary>Un fichier glissé sur la page.</summary>
    internal Task ExaminerAsync(string chemin) => Demonstration.Active || EnCours ? Task.CompletedTask : MenerAsync("fichier qui résiste", "Hygie regarde ce qui le retient…", async jeton =>
    {
        (Teneurs, Obstacles, Chemin) = ([], [], chemin);
        var etat = await Task.Run(() => FichierQuiResiste.Examiner(chemin, jeton), jeton);
        return (Montrer(etat), etat.Obstacles.Any(o => o.Genre == ObstacleFichier.Deguise));
    });

    private string Montrer(EtatResistance etat)
    {
        Chemin = etat.Chemin;
        Teneurs = etat.Teneurs.Select(t => new TeneurVM(t, this)).ToList();
        // Les programmes ont leur propre liste : le redire serait de trop.
        Obstacles = etat.Obstacles.Where(o => o.Genre != ObstacleFichier.Tenu).Select(o => new ObstacleVM(o, etat.Chemin, this)).ToList();
        return (etat.Teneurs.Count > 0 ? $"{Mots.Nombre(etat.Teneurs.Count, "programme le tient ouvert", "programmes le tiennent ouvert")} : tant que c'est le cas, Windows refuse de le supprimer, de le renommer ou de le déplacer."
            : Obstacles.Count > 0 ? "Aucun programme ne le tient. Voici ce qu'Hygie a vu."
            : "Rien ne le retient : aucun programme ne le tient, et son contenu est ce que son nom annonce. Si Windows refuse encore, redémarre le PC et réessaie.")
            + (etat.Limite ? " Ce dossier est très grand : seuls ses 2 000 premiers fichiers ont été vérifiés." : "");
    }

    internal async Task FermerAsync(Teneur teneur)
    {
        if (Refuser())
            return;
        await MenerAsync("fichier qui résiste", "Hygie lui demande de se fermer…", async jeton =>
        {
            if (!await Task.Run(() => FichierQuiResiste.DemanderDeFermer(teneur), jeton))
                return ($"{teneur.Nom} n'a plus de fenêtre à fermer. Quitte-le depuis son icône près de l'horloge, ou redémarre le PC.", false);
            // Le temps qu'il propose d'enregistrer, et qu'il rende le fichier.
            for (int i = 0; i < 20; i++)
            {
                await Task.Delay(500, jeton);
                var etat = await Task.Run(() => FichierQuiResiste.Examiner(Chemin, jeton), jeton);
                if (etat.Teneurs.All(t => t.Numero != teneur.Numero))
                    return (Montrer(etat), false);
            }
            return ($"{teneur.Nom} est toujours ouvert : il attend sans doute ta réponse. Regarde sa fenêtre, puis clique sur « Regarder de nouveau ».", false);
        });
    }

    internal async Task RenommerAsync(Obstacle obstacle)
    {
        if (Refuser() || obstacle.NomPropose is not { } nom)
            return;
        if (MessageBox.Show($"Le renommer ainsi ?\n\n{Path.GetFileName(obstacle.Chemin)}\n{nom}", "Un fichier qui résiste", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        var examine = Chemin;
        string? nouveau = null;
        await MenerAsync("fichier qui résiste", "Hygie le renomme…", async jeton =>
        {
            nouveau = await Task.Run(() => FichierQuiResiste.Renommer(obstacle.Chemin, nom), jeton);
            return ("", false);
        });
        if (nouveau is null)
            return;
        await ExaminerAsync(obstacle.Chemin == examine ? nouveau : examine);
        Message = $"Renommé : {Path.GetFileName(nouveau)}. {Message}";
    }

    private bool Refuser()
    {
        if (!Demonstration.Active && !Produit.DonneesDEssai)
            return false;
        Message = "Données d'essai : rien n'est posé.";
        return true;
    }
}
