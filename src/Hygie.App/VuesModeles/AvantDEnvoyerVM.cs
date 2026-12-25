using System.IO;
using System.Windows.Input;
using Hygie.Coeur.Confidentialite;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.App.VuesModeles;

public sealed class InfoCacheeVM(InfoCachee info)
{
    public string Quoi => info.Quoi;
    public string Valeur => info.Valeur;

    /// <summary>Le français seul met une espace avant les deux-points.</summary>
    public string DeuxPoints => Langue.Code == "fr" ? " : " : ": ";

    public string Reste => info.Reste;

    /// <summary>L'endroit où l'on était, et souvent où l'on habite : à voir en premier.</summary>
    public bool EstAlerte => info.Genre == GenreCache.Lieu;

    public override string ToString() => $"{Quoi} : {Valeur}. {Reste}";
}

public sealed class FichierAEnvoyerVM(FichierAEnvoyer fichier) : ObservableObject
{
    private string _copie = "";

    public FichierAEnvoyer Fichier => fichier;
    public string Nom => fichier.Nom;
    public string Etat => fichier.Refus.Length > 0 ? fichier.Refus : fichier.Infos.Count == 0 ? "Rien de caché qu'Hygie sache lire." : "";
    public IReadOnlyList<InfoCacheeVM> Infos { get; } = fichier.Infos.Select(i => new InfoCacheeVM(i)).ToList();
    public bool Nettoyable => fichier.Nettoyable && Copie.Length == 0;

    /// <summary>Le nom de la copie faite ; vide tant qu'il n'y en a pas.</summary>
    public string Copie { get => _copie; set { Changer(ref _copie, value); Signaler(nameof(Nettoyable)); } }
    public string CheminCopie { get; set; } = "";
    public ICommand MontrerCommande => new Commande(() => { if (!Demonstration.Active) EnvoiCorbeille.Montrer(CheminCopie); });

    public override string ToString() => $"{Nom}. {Etat}";
}

/// <summary>Ce qu'un fichier raconte sans le montrer, et une copie qui ne le raconte plus.</summary>
public sealed class AvantDEnvoyerVM : Section
{
    public override string Titre => "Avant d'envoyer";
    public override string Icone => "\uE724";
    public override IEnumerable<(string, string, Action)> Contenu =>
        [("Retirer le lieu d'une photo", "gps position exif géolocalisation métadonnées vendre annonce publier partager", () => { }),
         ("Retirer l'auteur d'un document", "métadonnées propriétés word excel nom entreprise candidature anonyme", () => { })];

    public EnvoiVM Envoi { get; } = new();

    public override void Activer() => Envoi.Ouvrir();
}

public sealed class EnvoiVM : TravailVM
{
    private const int Maximum = 200;
    private IReadOnlyList<FichierAEnvoyerVM> _fichiers = [];

    public IReadOnlyList<FichierAEnvoyerVM> Fichiers { get => _fichiers; private set => Changer(ref _fichiers, value); }
    public ICommand ChoisirCommande { get; }
    public ICommand CopierCommande { get; }

    public EnvoiVM()
    {
        ChoisirCommande = new CommandeAsynchrone(ChoisirAsync, () => !EnCours);
        CopierCommande = new CommandeAsynchrone(CopierAsync, () => !EnCours && Fichiers.Any(f => f.Nettoyable));
    }

    public void Ouvrir()
    {
        if (!Demonstration.Active)
            return;
        Fichiers = Demonstration.AEnvoyer().Select(f => new FichierAEnvoyerVM(f)).ToList();
        Message = Resumer();
        CommandManager.InvalidateRequerySuggested();
    }

    private async Task ChoisirAsync()
    {
        if (Demonstration.Active)
            return;
        var dialogue = new OpenFileDialog { Title = Langue.T("Quels fichiers vas-tu envoyer ?"), Multiselect = true, Filter = $"{Langue.T("Photos, vidéos et documents")}|{string.Join(";", AvantDEnvoyer.Extensions.Select(x => "*" + x))}" };
        if (dialogue.ShowDialog() == true)
            await ExaminerAsync(dialogue.FileNames);
    }

    internal Task ExaminerAsync(IReadOnlyList<string> chemins) => Demonstration.Active || EnCours ? Task.CompletedTask : MenerAsync("avant d'envoyer", "Hygie lit ce qu'ils contiennent…", async jeton =>
    {
        var choisis = chemins.Where(File.Exists).Take(Maximum).ToList();
        Fichiers = await Task.Run(() => choisis.Select(c =>
        {
            jeton.ThrowIfCancellationRequested();
            return new FichierAEnvoyerVM(AvantDEnvoyer.Examiner(c));
        }).ToList(), jeton);
        return (choisis.Count == 0 ? "Choisis des fichiers, pas un dossier." : Resumer() + (chemins.Count > Maximum ? $" Les {Maximum} premiers seulement." : ""), false);
    });

    private string Resumer()
    {
        int lieux = Fichiers.Count(f => f.Fichier.Infos.Any(i => i.Genre == GenreCache.Lieu)), bavards = Fichiers.Count(f => f.Infos.Count > 0);
        return bavards == 0 ? $"{Mots.Nombre(Fichiers.Count, "fichier lu", "fichiers lus")}, rien de caché qu'Hygie sache lire."
            : $"{Mots.Nombre(Fichiers.Count, "fichier lu", "fichiers lus")}, {Mots.Nombre(bavards, "en dit plus que ce qu'il montre", "en disent plus que ce qu'ils montrent")}." + (lieux == 0 ? "" : $" {Mots.Nombre(lieux, "donne un lieu", "donnent un lieu")}.");
    }

    private Task CopierAsync() => MenerAsync("avant d'envoyer", "Hygie écrit les copies, puis les relit…", async jeton =>
    {
        if (Demonstration.Active || Produit.DonneesDEssai)
            return ("Données d'essai : rien n'est posé.", false);
        int faites = 0;
        var refus = "";
        var aFaire = Fichiers.Where(f => f.Nettoyable).ToList();
        foreach (var f in aFaire)
        {
            jeton.ThrowIfCancellationRequested();
            Avancer((double)faites / aFaire.Count, $"{faites + 1:N0} sur {aFaire.Count:N0}");
            try
            {
                f.CheminCopie = await Task.Run(() => AvantDEnvoyer.FaireLaCopie(f.Fichier.Chemin), jeton);
                f.Copie = Path.GetFileName(f.CheminCopie);
                faites++;
            }
            catch (Exception e) when (ErreurWindows.Est(e)) { refus = $" {f.Nom} : {e.Message.Trim()}"; }
        }
        return ($"{Mots.Nombre(faites, "copie prête", "copies prêtes")} à côté de l'original, qui n'a pas changé. Envoie celle qui finit par « (à envoyer) ».{refus}", refus.Length > 0);
    });
}
