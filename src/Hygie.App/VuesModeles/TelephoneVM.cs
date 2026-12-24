using System.IO;
using System.Windows.Input;
using Hygie.Coeur.Systeme;
using Hygie.Coeur.Telephone;
using Microsoft.Win32;

namespace Hygie.App.VuesModeles;

/// <summary>Les photos d'un mois encore sur l'appareil.</summary>
public sealed class MoisDePhotosVM(string mois, IReadOnlyList<PhotoAPrendre> photos) : ObservableObject
{
    private bool _estCoche = true;

    public string Nom => mois;
    public IReadOnlyList<PhotoAPrendre> Photos => photos;
    public string Resume => $"{Mots.Nombre(photos.Count, "photo ou vidéo", "photos ou vidéos")}, {FormatTaille.Texte(photos.Sum(p => p.Taille))}";
    public bool EstCoche { get => _estCoche; set => Cocher(ref _estCoche, value); }

    public override string ToString() => $"{Nom}, {Resume}";
}

/// <summary>Les nouvelles photos d'un téléphone branché, copiées dans Images et rangées par mois. Rien n'est retiré du téléphone.</summary>
public sealed class TelephoneVM : TravailVM
{
    private readonly PhotosDuTelephone _telephone = new();
    private IReadOnlyList<Appareil> _appareils = [];
    private Appareil? _appareil;
    private IReadOnlyList<MoisDePhotosVM> _mois = [];
    private string _dossier = "";

    public IReadOnlyList<Appareil> Appareils { get => _appareils; private set { Changer(ref _appareils, value); Signaler(nameof(APlusieurs)); Signaler(nameof(AAppareil)); } }
    public bool APlusieurs => Appareils.Count > 1;
    public bool AAppareil => Appareils.Count > 0;
    public IReadOnlyList<MoisDePhotosVM> Mois { get => _mois; private set => Changer(ref _mois, value); }

    /// <summary>Où elles iront.</summary>
    public string Dossier { get => _dossier; private set => Changer(ref _dossier, value); }

    public Appareil? Appareil
    {
        get => _appareil;
        set
        {
            if (Changer(ref _appareil, value))
                Mois = [];
        }
    }

    public ICommand BranchesCommande { get; }
    public ICommand ChercherCommande { get; }
    public ICommand CopierCommande { get; }
    public ICommand ChoisirCommande { get; }
    public ICommand OuvrirCommande { get; }

    public TelephoneVM()
    {
        BranchesCommande = new CommandeAsynchrone(ListerAsync, () => !EnCours);
        ChercherCommande = new CommandeAsynchrone(() => ChercherAsync(""), () => !EnCours && Appareil is not null);
        CopierCommande = new CommandeAsynchrone(CopierAsync, () => !EnCours && Mois.Any(m => m.EstCoche));
        ChoisirCommande = new Commande(Choisir, () => !EnCours);
        OuvrirCommande = new Commande(() => Lancement.Ouvrir(Dossier), () => !Demonstration.Active && Directory.Exists(Dossier));
    }

    public void Ouvrir()
    {
        if (Demonstration.Active)
        {
            Dossier = @"C:\Users\moi\Pictures\Téléphone";
            Appareils = [Demonstration.Telephone];
            Appareil = Appareils[0];
            Mois = Demonstration.PhotosDuTelephone().Select(m => new MoisDePhotosVM(m.Mois, m.Photos)).ToList();
            Message = Resume(Mois.Sum(m => m.Photos.Count), 1842);
            CommandManager.InvalidateRequerySuggested();
            return;
        }
        Dossier = Preferences.Lire().DossierTelephone is { Length: > 0 } d ? d : PhotosDuTelephone.DossierDOrigine;
        if (!EnCours && Mois.Count == 0)
            _ = ListerAsync();
    }

    private Task ListerAsync() => Demonstration.Active ? Task.CompletedTask : MenerAsync("téléphone", "Hygie regarde ce qui est branché…", async _ =>
    {
        var avant = Appareil;
        Appareils = await _telephone.ListerAsync();
        Appareil = Appareils.FirstOrDefault(a => a == avant) ?? Appareils.FirstOrDefault();
        return (Appareil is { } a ? $"« {a.Nom} » est branché."
            : "Aucun téléphone. Branche-le avec un câble qui ne fait pas que charger, déverrouille-le, puis accepte ce qu'il demande : « Autoriser » sur un iPhone, « Transfert de fichiers » sur un Android.", false);
    });

    private static string Resume(int nouvelles, int deja) => (nouvelles == 0 ? "Rien de nouveau." : $"{Mots.Nombre(nouvelles, "nouvelle photo ou vidéo", "nouvelles photos ou vidéos")}.")
        + (deja > 0 ? $" {Mots.Nombre(deja, "autre est déjà passée", "autres sont déjà passées")} sur ce PC." : "");

    private async Task ChercherAsync(string dit)
    {
        if (Demonstration.Active || Appareil is not { } appareil)
            return;
        var cible = Dossier;
        await MenerAsync("téléphone", $"Hygie lit les photos de « {appareil.Nom} »…", async jeton =>
        {
            var avance = new Cadence<int>(n => Avancer(0, $"{Mots.Nombre(n, "photo vue", "photos vues")}"));
            var r = await _telephone.ChercherAsync(appareil, cible, [Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)], avance, jeton);
            Mois = r.Nouvelles.GroupBy(p => p.Mois).OrderByDescending(g => g.Key).Select(g => new MoisDePhotosVM(g.Key, g.ToList())).ToList();
            return r.Accessible ? ($"{dit} {Resume(r.Nouvelles.Count, r.DejaPrises)}".TrimStart(), false)
                : ("L'appareil ne montre rien. Déverrouille-le, accepte ce qu'il demande (« Autoriser », ou « Transfert de fichiers »), puis cherche de nouveau.", true);
        });
    }

    private async Task CopierAsync()
    {
        if (Demonstration.Active)
            return;
        var photos = Mois.Where(m => m.EstCoche).SelectMany(m => m.Photos).OrderBy(p => p.Date).ToList();
        var cible = Dossier;
        BilanPhotos? bilan = null;
        await MenerAsync("téléphone", "Les photos arrivent. Laisse le téléphone branché et déverrouillé.", async jeton =>
        {
            var avance = new Cadence<AvancePhotos>(a => Avancer(a.OctetsTotal > 0 ? a.Octets / (double)a.OctetsTotal : 0, $"{a.Faites:N0} sur {a.Total:N0}, {FormatTaille.Texte(a.Octets)} sur {FormatTaille.Texte(a.OctetsTotal)}"));
            bilan = await _telephone.CopierAsync(photos, cible, avance, jeton);
            return ("", false);
        });
        if (bilan is not { } b)
            return;
        Suivi.Noter("téléphone", $"{b.Copiees} photo(s) copiée(s), {b.Refusees} refusée(s), {b.Incompletes} incomplète(s)");
        var dit = $"{Mots.Nombre(b.Copiees, "photo ou vidéo copiée", "photos ou vidéos copiées")}. Rien n'a été retiré du téléphone."
            + (b.Refusees > 0 ? $" {Mots.Nombre(b.Refusees, "n'a pas pu l'être", "n'ont pas pu l'être")}." : "")
            // Un iPhone réglé sur « Automatique » convertit en route, et n'annonce pas la bonne taille.
            + (b.Incompletes > 0 ? $" {Mots.Nombre(b.Incompletes, "est arrivée incomplète et a été écartée", "sont arrivées incomplètes et ont été écartées")}. Sur un iPhone, choisis Réglages › Photos › « Conserver les originaux »." : "")
            + (b.Arret.Length > 0 ? $" {b.Arret}" : "");
        if (b.Arret.Length > 0)
            (Message, EstAlerte) = (dit, b.Copiees == 0);
        else
            await ChercherAsync(dit);
    }

    private void Choisir()
    {
        var dialogue = new OpenFolderDialog { Title = Langue.T("Où ranger les photos du téléphone"), InitialDirectory = Directory.Exists(Dossier) ? Dossier : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) };
        if (Demonstration.Active || dialogue.ShowDialog() != true)
            return;
        Dossier = dialogue.FolderName;
        Mois = [];
        Preferences.Modifier(p => p.DossierTelephone = Dossier);
    }
}
