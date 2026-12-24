using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed class FichierSauveVM(FichierSauve fichier)
{
    public FichierSauve Fichier => fichier;
    public string Nom => fichier.Nom;
    public string Dossier => Path.GetDirectoryName(fichier.Relatif) ?? "";
    public string SurLePc => fichier.SurLePc ? "Oui" : "Non";
    public DateTime Dernier => fichier.Dernier;
    public string Versions => $"{fichier.Versions.Count}";

    public override string ToString() => $"{Nom}, {(fichier.SurLePc ? "encore sur le PC" : "plus sur le PC")}";
}

public sealed class VersionSauveeVM(VersionSauvee version)
{
    public VersionSauvee Version => version;
    public string Titre => version.Remplacee is null ? "Copie la plus récente" : $"Mise de côté le {version.Remplacee:dd/MM/yyyy à HH:mm}";
    public string Detail => $"Contenu du {version.Modifie:dd/MM/yyyy à HH:mm}, {FormatTaille.Texte(version.Taille)}";

    public override string ToString() => $"{Titre}. {Detail}";
}

/// <summary>Onglet « Retrouver » de la page Sauvegarde : chercher un fichier dans les copies, choisir sa version, le rendre au PC.</summary>
public sealed class RetrouverVM : ObservableObject
{
    private string _recherche = "";
    private string _resume = "";
    private string _message = "";
    private bool _occupe;
    private FichierSauveVM? _fichier;
    private VersionSauveeVM? _version;
    private CancellationTokenSource? _lecture;

    public ObservableCollection<FichierSauveVM> Fichiers { get; } = [];
    public ObservableCollection<VersionSauveeVM> Versions { get; } = [];

    public ICommand ChercherCommande { get; }
    public ICommand RendreCommande { get; }
    public ICommand RendreAilleursCommande { get; }
    public ICommand RendreManquantsCommande { get; }
    public ICommand MontrerCommande { get; }

    public RetrouverVM()
    {
        ChercherCommande = new CommandeAsynchrone(ChercherAsync, () => !Occupe);
        RendreCommande = new CommandeAsynchrone(() => RendreAsync(Fichier!.Fichier.Cible!), () => !Occupe && Version is not null && Fichier?.Fichier.Cible is not null);
        RendreAilleursCommande = new CommandeAsynchrone(RendreAilleursAsync, () => !Occupe && Version is not null);
        RendreManquantsCommande = new CommandeAsynchrone(RendreManquantsAsync, () => !Occupe && Manquants.Count > 0);
        MontrerCommande = new Commande(() => EnvoiCorbeille.Montrer(Version!.Version.Chemin), () => Version is not null);
    }

    public string Recherche
    {
        get => _recherche;
        set => Changer(ref _recherche, value);
    }

    public string Resume
    {
        get => _resume;
        private set => Changer(ref _resume, value);
    }

    /// <summary>Ce qu'une restauration vient de faire ; la recherche suivante l'efface.</summary>
    public string Message
    {
        get => _message;
        private set => Changer(ref _message, value);
    }

    public bool Occupe
    {
        get => _occupe;
        private set => Changer(ref _occupe, value);
    }

    public FichierSauveVM? Fichier
    {
        get => _fichier;
        set
        {
            if (!Changer(ref _fichier, value))
                return;
            Versions.Clear();
            foreach (var v in value?.Fichier.Versions ?? [])
                Versions.Add(new(v));
            Version = Versions.FirstOrDefault();
            Signaler(nameof(Explication));
        }
    }

    public VersionSauveeVM? Version
    {
        get => _version;
        set => Changer(ref _version, value);
    }

    /// <summary>Ce que « Rendre au PC » fera de ce fichier-ci.</summary>
    public string Explication => Fichier?.Fichier switch
    {
        null => "",
        { Cible: null } => "Son dossier n'est plus dans la liste des dossiers copiés : choisis où le poser avec « Ailleurs… ».",
        { SurLePc: true } f => $"Il est encore dans {Path.GetDirectoryName(f.Cible)} : la version choisie se posera à côté, sa date dans son nom. Rien n'est écrasé.",
        { } f => $"Il reviendra dans {Path.GetDirectoryName(f.Cible)}.",
    };

    private IReadOnlyList<FichierSauveVM> Manquants => Fichiers.Where(f => f.Fichier is { SurLePc: false, Cible: not null }).ToList();

    public string BoutonManquants => $"Rendre {Mots.Nombre(Manquants.Count, "fichier absent du PC", "fichiers absents du PC")}…";
    public bool ADesManquants => Manquants.Count > 1;

    /// <summary>Première visite de l'onglet : montre ce qui a bougé, sans attendre qu'on cherche.</summary>
    public void Ouvrir()
    {
        if (Fichiers.Count == 0 && !Occupe)
            _ = ChercherAsync();
    }

    public void Fermer() => _lecture?.Cancel();

    private async Task ChercherAsync()
    {
        Message = "";
        await LireAsync();
    }

    private async Task LireAsync()
    {
        Occupe = true;
        Resume = "Lecture de la sauvegarde…";
        var jeton = (_lecture = new CancellationTokenSource()).Token;
        try
        {
            var cherche = Recherche;
            var (trouvaille, refus) = Demonstration.Active ? (Demonstration.Retrouves(), "") : await Task.Run(() => Chercher(cherche, jeton));
            var choisi = Fichier?.Fichier.Relatif;
            Fichiers.Clear();
            foreach (var f in trouvaille?.Fichiers ?? [])
                Fichiers.Add(new(f));
            Fichier = Fichiers.FirstOrDefault(f => f.Fichier.Relatif == choisi) ?? Fichiers.FirstOrDefault();
            Signaler(nameof(BoutonManquants));
            Signaler(nameof(ADesManquants));
            Resume = trouvaille is null ? refus : Dire(trouvaille, cherche.Trim().Length > 0);
        }
        catch (OperationCanceledException) { Resume = "Recherche arrêtée."; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Resume = $"La sauvegarde ne se laisse pas lire : {e.Message}"; }
        finally
        {
            Occupe = false;
            _lecture.Dispose();
            _lecture = null;
        }
    }

    private static (TrouvailleSauvegarde? Trouvaille, string Refus) Chercher(string cherche, CancellationToken jeton)
    {
        if (Preferences.Lire().Sauvegarde is not { EstChoisie: true } reglage)
            return (null, "Aucune sauvegarde n'est réglée : commence par l'onglet « Copier ».");
        // Le premier endroit absent, le second fait aussi bien l'affaire.
        var presente = Preferences.Lire().Sauvegardes.Select(s => (Reglage: s, Lecteur: Volumes.Retrouver(s.Volume))).FirstOrDefault(s => s.Lecteur is not null);
        if (presente.Lecteur is not { } lecteur)
            return (null, $"{reglage.ARetablir}, puis « Chercher ».");
        reglage = presente.Reglage;
        return (RetrouverSauvegarde.Chercher(ReglageSauvegarde.Racine(lecteur), reglage.Dossiers, cherche, jeton), "");
    }

    private static string Dire(TrouvailleSauvegarde t, bool recherche) => t.Total == 0
        ? recherche ? "Rien de ce nom dans la sauvegarde." : "Rien n'a été modifié ni effacé depuis la première copie. Cherche un nom pour voir tous les fichiers."
        : (recherche ? $"{Mots.Nombre(t.Total, "fichier trouvé", "fichiers trouvés")}" : $"{Mots.Nombre(t.Total, "fichier modifié ou effacé", "fichiers modifiés ou effacés")} dont la sauvegarde garde une ancienne version")
            + (t.Total > t.Fichiers.Count ? $", les {t.Fichiers.Count} premiers sont montrés : précise le nom ou le dossier." : ".") + " Ceux qui ne sont plus sur le PC d'abord.";

    private async Task RendreAsync(string cible)
    {
        var version = Version!.Version;
        // Un essai automatique ne pose rien sur le vrai PC.
        if (Demonstration.Active || Produit.DonneesDEssai)
        {
            Message = "Données d'essai : rien n'est posé.";
            return;
        }
        Occupe = true;
        try
        {
            var pose = await Task.Run(() => RetrouverSauvegarde.Rendre(version, cible));
            Message = $"Rendu au PC : {pose}";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Message = $"Pas rendu : {e.Message}"; }
        finally { Occupe = false; }
        await LireAsync();
    }

    private async Task RendreAilleursAsync()
    {
        var dialogue = new OpenFolderDialog { Title = Langue.T("Où poser ce fichier ?") };
        if (dialogue.ShowDialog() == true)
            await RendreAsync(Path.Combine(dialogue.FolderName, Fichier!.Nom));
    }

    private async Task RendreManquantsAsync()
    {
        var manquants = Manquants;
        long octets = manquants.Sum(f => f.Fichier.Versions[0].Taille);
        if (MessageBox.Show($"Rendre au PC {Mots.Nombre(manquants.Count, "fichier de cette liste, absent aujourd'hui", "fichiers de cette liste, absents aujourd'hui")} ({FormatTaille.Texte(octets)}) ?\n\n"
                + "Chacun revient dans son dossier, dans sa dernière version. Un fichier que tu avais effacé exprès revient aussi : précise la recherche pour n'en prendre qu'une partie.",
                "Sauvegarde", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        if (Demonstration.Active || Produit.DonneesDEssai)
        {
            Message = "Données d'essai : rien n'est posé.";
            return;
        }
        Occupe = true;
        int rendus = 0;
        var refus = "";
        try
        {
            foreach (var f in manquants)
            {
                Resume = $"{rendus} sur {manquants.Count} : {f.Nom}…";
                try
                {
                    await Task.Run(() => RetrouverSauvegarde.Rendre(f.Fichier.Versions[0], f.Fichier.Cible!));
                    rendus++;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { refus = e.Message; }
            }
        }
        finally { Occupe = false; }
        Message = $"{Mots.Nombre(rendus, "fichier rendu au PC", "fichiers rendus au PC")} sur {manquants.Count}." + (refus.Length == 0 ? "" : $" Dernier refus : {refus}");
        await LireAsync();
    }
}
