using System.IO;
using System.Windows.Input;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.App.VuesModeles;

public sealed class PisteVM(Piste piste, RecherchePerduVM page)
{
    private readonly string? _retour = FichierPerdu.Destination(piste);

    public string Nom => piste.Nom;
    public string Dossier => piste.Origine.Length > 0 ? Path.GetDirectoryName(piste.Origine) ?? "" : piste.Source;

    /// <summary>Le dossier ne se traduit pas ; le nom d'un logiciel ou « jamais enregistré », si.</summary>
    public bool ADossier => piste.Origine.Length > 0;
    public string Source => ADossier ? "" : piste.Source;
    public string Detail => $"{(piste.Lieu == LieuPerdu.Corbeille ? "Jeté le" : "Version du")} {piste.Date:dd/MM/yyyy à HH:mm}, {FormatTaille.Texte(piste.Taille)}";
    public bool ARetour => _retour is not null;
    public bool ARendre => piste.Lieu != LieuPerdu.SurLePc;
    public ICommand RendreCommande { get; } = new CommandeAsynchrone(() => page.RendreAsync(piste, null), () => page.Libre);
    public ICommand AilleursCommande { get; } = new CommandeAsynchrone(() => page.AilleursAsync(piste), () => page.Libre);
    public ICommand MontrerCommande { get; } = new Commande(() => { if (!Demonstration.Active) EnvoiCorbeille.Montrer(piste.Chemin); });
    /// <summary>La Corbeille et les instantanés ne s'ouvrent pas à cet endroit dans l'Explorateur.</summary>
    public bool SeMontre => piste.Lieu is LieuPerdu.SurLePc or LieuPerdu.Sauvegarde or LieuPerdu.Recuperation or LieuPerdu.Temporaire;

    public override string ToString() => $"{Nom}, {Detail}";
}

public sealed record LieuPerduVM(string Nom, string Aide, IReadOnlyList<PisteVM> Pistes)
{
    public override string ToString() => Nom;
}

/// <summary>Chercher d'un coup, dans tous les endroits où il a pu rester une copie, un fichier que l'on ne trouve plus.</summary>
public sealed class FichierPerduVM : Section
{
    public override string Titre => "Un fichier perdu";
    public override string Icone => "\uE8E5";
    public override ICommand Rafraichir => Recherche.ChercherCommande;
    public override IEnumerable<(string, string, Action)> Contenu =>
        [("Retrouver un fichier perdu", "effacé supprimé corbeille récupérer document disparu ancienne version word excel non enregistré", () => { }),
         ("Chercher un mot écrit dans un document ou un scan", "texte contenu ocr reconnaissance image facture capture d'écran lire photo", () => { })];

    public RecherchePerduVM Recherche { get; } = new();

    /// <summary>Quand on se rappelle ce qu'il disait, et pas comment il s'appelait.</summary>
    public EcritsVM Ecrits { get; } = new(TexteEcrit.DossiersDOrigine);

    public override void Activer()
    {
        Recherche.Ouvrir();
        if (Demonstration.Active)
            Ecrits.Ouvrir(Demonstration.Ecrits(), "chaudière");
    }
}

public sealed class RecherchePerduVM : TravailVM
{
    private string _texte = "", _notes = "";
    private IReadOnlyList<LieuPerduVM> _lieux = [];

    public string Texte { get => _texte; set => Changer(ref _texte, value); }
    public string Notes { get => _notes; private set => Changer(ref _notes, value); }
    public IReadOnlyList<LieuPerduVM> Lieux { get => _lieux; private set => Changer(ref _lieux, value); }

    public ICommand ChercherCommande { get; }
    public ICommand OneDriveCommande { get; } = new Commande(() => Lancement.Ouvrir("https://onedrive.live.com/?qt=recyclebin"));

    public RecherchePerduVM() => ChercherCommande = new CommandeAsynchrone(ChercherAsync, () => !EnCours);

    public void Ouvrir()
    {
        if (!Demonstration.Active)
            return;
        Texte = "budget";
        Montrer(Demonstration.FichiersPerdus());
        CommandManager.InvalidateRequerySuggested();
    }

    private Task ChercherAsync() => Demonstration.Active ? Task.CompletedTask : MenerAsync("fichier perdu", "Hygie regarde partout où il a pu en rester une copie…", async jeton =>
    {
        var (cherche, avance) = (Texte, new Progress<string>(quoi => Avancer(0, $"{quoi}…")));
        var enquete = await Task.Run(() => FichierPerdu.Chercher(cherche, avance, jeton), jeton);
        Montrer(enquete);
        return (Message, false);
    });

    private void Montrer(Enquete enquete)
    {
        Lieux = enquete.Pistes.GroupBy(p => p.Lieu).Select(g => new LieuPerduVM(Nommer(g.Key), Aider(g.Key), g.Select(p => new PisteVM(p, this)).ToList())).ToList();
        Notes = string.Join("\n", enquete.NonLus);
        Message = enquete.Total == 0 ? "Rien de ce nom. Essaie un seul mot, ou la fin du nom. Un fichier effacé de la Corbeille ne se retrouve en général plus, surtout sur un SSD."
            : $"{Mots.Nombre(enquete.Total, "piste")}." + (enquete.Total > enquete.Pistes.Count ? $" Les {enquete.Pistes.Count} plus récentes sont montrées : précise le nom." : "");
    }

    internal static string Nommer(LieuPerdu lieu) => lieu switch
    {
        LieuPerdu.SurLePc => "Toujours sur le PC",
        LieuPerdu.Corbeille => "Dans la Corbeille",
        LieuPerdu.Sauvegarde => "Dans ta sauvegarde",
        LieuPerdu.AncienneVersion => "Anciennes versions gardées par Windows",
        LieuPerdu.Recuperation => "Gardés par tes logiciels",
        _ => "Dans les fichiers temporaires",
    };

    internal static string Aider(LieuPerdu lieu) => lieu switch
    {
        LieuPerdu.SurLePc => "Il a peut-être seulement changé de dossier.",
        LieuPerdu.Corbeille => "Hygie en recopie un exemplaire ; celui de la Corbeille y reste.",
        LieuPerdu.Sauvegarde => "La copie la plus récente. Les versions d'avant sont dans Sauvegarde, « Retrouver ».",
        LieuPerdu.AncienneVersion => "Le fichier tel qu'il était ce jour-là.",
        LieuPerdu.Recuperation => "Word, Excel et les éditeurs de texte gardent leur travail en route. Un « .asd » s'ouvre depuis Word : Fichier, Ouvrir.",
        _ => "Une pièce jointe ouverte depuis Outlook puis modifiée finit souvent là. Windows les efface un jour ou l'autre : rends-la vite.",
    };

    internal async Task AilleursAsync(Piste piste)
    {
        if (Demonstration.Active)
            return;
        var dialogue = new OpenFolderDialog { Title = Langue.T("Où poser ce fichier ?") };
        if (dialogue.ShowDialog() == true)
            await RendreAsync(piste, Path.Combine(dialogue.FolderName, piste.Nom));
    }

    /// <param name="cible">Nul : sa place d'origine.</param>
    internal async Task RendreAsync(Piste piste, string? cible)
    {
        if (Demonstration.Active || Produit.DonneesDEssai)
        {
            Message = "Données d'essai : rien n'est posé.";
            return;
        }
        if ((cible ?? FichierPerdu.Destination(piste)) is { } destination)
            await MenerAsync("fichier perdu", "Hygie le recopie…", async jeton => ($"Rendu au PC : {await Task.Run(() => FichierPerdu.Rendre(piste, destination), jeton)}", false));
    }
}
