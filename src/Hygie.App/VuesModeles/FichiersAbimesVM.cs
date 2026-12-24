using System.IO;
using System.Windows.Input;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.App.VuesModeles;

public sealed class FichierAbimeVM(FichierAbime abime, VersionSauvee? bonne, ExamenFichiersVM page)
{
    public string Nom => Path.GetFileName(abime.Chemin);
    public string Dossier => Path.GetDirectoryName(abime.Chemin) ?? "";
    public string Detail => $"{Dire(abime.Degat)} {FormatTaille.Texte(abime.Taille)}, modifié le {abime.Date:dd/MM/yyyy}.";
    public string Copie => bonne is null ? "" : $"Une bonne copie du {bonne.Modifie:dd/MM/yyyy} est dans ta sauvegarde.";
    public bool ACopie => bonne is not null;
    public ICommand RendreCommande { get; } = new CommandeAsynchrone(() => page.RendreAsync(abime, bonne!), () => page.Libre);
    public ICommand MontrerCommande { get; } = new Commande(() => { if (!Demonstration.Active) EnvoiCorbeille.Montrer(abime.Chemin); });

    internal static string Dire(Degat degat) => degat switch
    {
        Degat.Vide => "Vide.",
        Degat.Zeros => "Rempli de zéros, sans doute par une coupure de courant.",
        Degat.Coupe => "Il manque la fin.",
        Degat.Altere => "Le contenu a changé tout seul.",
        Degat.Illisible => "Le disque n'arrive plus à le lire.",
        _ => "Le contenu n'est pas celui que son nom annonce.",
    };

    public override string ToString() => $"{Nom}, {Detail}";
}

/// <summary>Trouver les photos, vidéos et documents qui ne s'ouvriront plus, tant qu'une bonne copie existe encore.</summary>
public sealed class FichiersAbimesVM : Section
{
    public override string Titre => "Fichiers abîmés";
    public override string Icone => "\uE7BA";
    public override ICommand Rafraichir => Examen.ChercherCommande;
    public override IEnumerable<(string, string, Action)> Contenu =>
        [("Vérifier que mes photos et documents s'ouvrent", "corrompu abîmé illisible endommagé jpg pdf word vidéo intégrité", () => { })];

    public ExamenFichiersVM Examen { get; } = new();

    public override void Activer() => Examen.Ouvrir();
}

public sealed class ExamenFichiersVM : TravailVM
{
    private const int Montres = 300;
    private IReadOnlyList<FichierAbimeVM> _abimes = [];
    private bool _chiffrement, _disque;

    public IReadOnlyList<FichierAbimeVM> Abimes { get => _abimes; private set => Changer(ref _abimes, value); }

    /// <summary>Trop de fichiers méconnaissables à la fois pour un simple accident.</summary>
    public bool Chiffrement { get => _chiffrement; private set => Changer(ref _chiffrement, value); }
    public bool Disque { get => _disque; private set => Changer(ref _disque, value); }
    public ICommand ChercherCommande { get; }
    public ICommand ChoisirCommande { get; }
    public ICommand ArnaqueCommande { get; } = new Commande(() => FenetrePrincipaleVM.Courante?.Aller("Ça ne marche pas › Une arnaque"));
    public ICommand MaterielCommande { get; } = new Commande(() => FenetrePrincipaleVM.Courante?.Aller("Ça ne marche pas › Essayer le matériel"));

    public ExamenFichiersVM()
    {
        ChercherCommande = new CommandeAsynchrone(() => ChercherAsync(FichierPerdu.DossiersPersonnels()), () => !EnCours);
        ChoisirCommande = new CommandeAsynchrone(ChoisirAsync, () => !EnCours);
    }

    public void Ouvrir()
    {
        if (!Demonstration.Active)
            return;
        var (bilan, copies) = Demonstration.Abimes();
        Message = Montrer(bilan, copies);
    }

    private async Task ChoisirAsync()
    {
        if (Demonstration.Active)
            return;
        var dialogue = new OpenFolderDialog { Title = Langue.T("Dossier à vérifier") };
        if (dialogue.ShowDialog() == true)
            await ChercherAsync([dialogue.FolderName]);
    }

    private Task ChercherAsync(IReadOnlyList<string> dossiers) => Demonstration.Active ? Task.CompletedTask : MenerAsync("fichiers abîmés", "Hygie fait la liste des photos, vidéos et documents…", async jeton =>
    {
        var avance = new Cadence<(int Vus, int Total)>(a => Avancer((double)a.Vus / a.Total, $"{a.Vus:N0} sur {a.Total:N0}"));
        var (bilan, copies) = await Task.Run(() =>
        {
            var b = FichiersAbimes.Chercher(dossiers, avance, jeton);
            return (b, FichiersAbimes.BonnesCopies(b.Abimes, jeton));
        }, jeton);
        return (Montrer(bilan, copies), bilan.Abimes.Count > 0);
    });

    private string Montrer(BilanAbimes bilan, IReadOnlyDictionary<string, VersionSauvee> copies)
    {
        // Ceux qu'on peut réparer d'abord.
        Abimes = bilan.Abimes.OrderByDescending(a => copies.ContainsKey(a.Chemin)).Take(Montres).Select(a => new FichierAbimeVM(a, copies.GetValueOrDefault(a.Chemin), this)).ToList();
        Chiffrement = bilan.RessembleAUnChiffrement;
        Disque = bilan.Abimes.Any(a => a.Degat == Degat.Illisible);
        var enLigne = bilan.EnLigne == 0 ? "" : $" {Mots.Nombre(bilan.EnLigne, "fichier gardé en ligne n'a pas été ouvert", "fichiers gardés en ligne n'ont pas été ouverts")}.";
        return (bilan.Regardes == 0 ? "Ni photo, ni vidéo, ni document dans ces dossiers."
            : bilan.Abimes.Count == 0 ? $"{Mots.Nombre(bilan.Regardes, "fichier regardé", "fichiers regardés")}, aucun d'abîmé."
            : $"{Mots.Nombre(bilan.Regardes, "fichier regardé", "fichiers regardés")}, {Mots.Nombre(bilan.Abimes.Count, "abîmé")}. {(copies.Count == 0 ? "Aucune bonne copie dans une sauvegarde branchée." : $"{Mots.Nombre(copies.Count, "a une bonne copie", "ont une bonne copie")} dans ta sauvegarde.")}"
                + (bilan.Abimes.Count > Montres ? $" Les {Montres} premiers sont montrés." : "")) + enLigne;
    }

    internal async Task RendreAsync(FichierAbime abime, VersionSauvee bonne)
    {
        if (Demonstration.Active || Produit.DonneesDEssai)
        {
            Message = "Données d'essai : rien n'est posé.";
            return;
        }
        await MenerAsync("fichiers abîmés", "Hygie la recopie…", async jeton => ($"Posée à côté de l'autre : {await Task.Run(() => RetrouverSauvegarde.Rendre(bonne, abime.Chemin), jeton)}. Ouvre-la, puis jette celle qui est abîmée.", false));
    }
}
