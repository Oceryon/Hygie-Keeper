using System.Windows.Input;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed class EcritVM(EcritTrouve ecrit)
{
    public string Nom => ecrit.Nom;
    public string Dossier => System.IO.Path.GetDirectoryName(ecrit.Chemin) ?? "";
    public string Extrait => ecrit.Extrait;
    public string Detail => $"Modifié le {ecrit.Date:dd/MM/yyyy}, {FormatTaille.Texte(ecrit.Taille)}";
    public ICommand OuvrirCommande { get; } = new Commande(() => { if (!Demonstration.Active) Lancement.Ouvrir(ecrit.Chemin); });
    public ICommand MontrerCommande { get; } = new Commande(() => { if (!Demonstration.Active) EnvoiCorbeille.Montrer(ecrit.Chemin); });

    public override string ToString() => $"{Nom}, {Extrait}";
}

/// <summary>Chercher un mot dans le texte des documents, des scans et des captures d'écran : le même geste sur deux pages.</summary>
public sealed class EcritsVM : TravailVM
{
    private readonly Func<IReadOnlyList<string>> _dossiers;
    private string _texte = "";
    private IReadOnlyList<EcritVM> _trouves = [];

    public string Texte { get => _texte; set => Changer(ref _texte, value); }
    public IReadOnlyList<EcritVM> Trouves { get => _trouves; private set => Changer(ref _trouves, value); }
    public ICommand ChercherCommande { get; }

    public EcritsVM(Func<IReadOnlyList<string>> dossiers)
    {
        _dossiers = dossiers;
        ChercherCommande = new CommandeAsynchrone(ChercherAsync, () => !EnCours && Texte.Trim().Length > 1);
    }

    public void Ouvrir(BilanEcrits exemple, string cherche)
    {
        Texte = cherche;
        Message = Montrer(exemple);
        CommandManager.InvalidateRequerySuggested();
    }

    private Task ChercherAsync() => Demonstration.Active ? Task.CompletedTask : MenerAsync("texte écrit", "Hygie fait la liste des documents et des images…", async jeton =>
    {
        Trouves = [];
        var (cherche, avance) = (Texte, new Cadence<(int Vus, int Total)>(a => Avancer((double)a.Vus / a.Total, $"{a.Vus:N0} sur {a.Total:N0}")));
        return (Montrer(await Task.Run(() => TexteEcrit.ChercherAsync(_dossiers(), cherche, avance, jeton), jeton)), false);
    });

    private string Montrer(BilanEcrits bilan)
    {
        Trouves = bilan.Trouves.Select(t => new EcritVM(t)).ToList();
        return (bilan.Trouves.Count == 0 ? $"Pas trouvé dans {Mots.Nombre(bilan.Lus, "document ou image", "documents et images")}. Essaie un seul mot, ou un mot plus court : sur un scan, une lettre se lit parfois de travers."
            : $"Trouvé dans {Mots.Nombre(bilan.Trouves.Count, "fichier")}, sur {bilan.Lus:N0} lus.")
            + (bilan.NonLus == 0 || bilan.SansMoteur ? "" : $" {Mots.Nombre(bilan.NonLus, "n'a pas pu être lu", "n'ont pas pu être lus")}.")
            + (bilan.EnLigne == 0 ? "" : $" {Mots.Nombre(bilan.EnLigne, "fichier gardé en ligne n'a pas été ouvert", "fichiers gardés en ligne n'ont pas été ouverts")}.")
            + (bilan.SansMoteur ? " Windows ne sait lire aucune image dans ta langue : ajoute la langue dans Paramètres, Heure et langue, avec sa « Reconnaissance optique de caractères »." : "");
    }
}
