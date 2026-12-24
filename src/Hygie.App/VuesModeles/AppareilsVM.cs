using System.Windows;
using System.Windows.Input;
using Hygie.Coeur.Reseau;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed class AppareilVM(AppareilReseau appareil, AppareilConnu? connu, bool nouveau, string reseau) : ObservableObject
{
    private string _nom = connu?.Nom ?? "";

    /// <summary>Le nom que tu lui donnes ; il reste sur ce PC.</summary>
    public string Nom
    {
        get => _nom;
        set
        {
            if (!Changer(ref _nom, value.Trim()))
                return;
            Signaler(nameof(Titre));
            if (!Demonstration.Active)
                Appareils.Nommer(reseau, appareil.Adresse, _nom);
        }
    }

    public string Titre => Nom.Length > 0 ? Nom : Annonce;
    private string Annonce => appareil.EstCePc ? "Ce PC" : appareil.EstLaBox ? "Ta box" : appareil.Annonce.Length > 0 ? appareil.Annonce : connu?.Annonce is { Length: > 0 } a ? a : "Appareil sans nom";
    public bool EstNouveau => nouveau;
    public string Adresses => $"{appareil.Ip} · {appareil.Adresse}";
    public string Note => appareil.Changeante && !appareil.EstCePc ? "Adresse tirée au hasard : le plus souvent un téléphone, une tablette ou un PC récent."
        : connu is { Premier: var p } && p != default ? $"Vu la première fois le {p:dd/MM/yyyy}." : "";

    public override string ToString() => $"{Titre}, {Adresses}";
}

/// <summary>Qui est branché sur le réseau de la maison, et qui y est nouveau.</summary>
public sealed class AppareilsVM : Section
{
    public override string Titre => "Appareils";
    public override string Icone => "\uE772";
    public override ICommand Rafraichir => Maison.ChercherCommande;
    public override IEnumerable<(string, string, Action)> Contenu =>
        [("Qui est sur mon Wi-Fi", "réseau maison appareils connectés inconnu voisin intrus box adresse ip", () => { })];

    public MaisonVM Maison { get; } = new();

    public override void Activer() => Maison.Ouvrir();
}

public sealed class MaisonVM : TravailVM
{
    private IReadOnlyList<AppareilVM> _appareils = [];

    public IReadOnlyList<AppareilVM> Trouves { get => _appareils; private set { Changer(ref _appareils, value); Signaler(nameof(ADesAppareils)); } }
    public bool ADesAppareils => Trouves.Count > 0;
    public ICommand ChercherCommande { get; }
    public ICommand BoxCommande { get; }
    private string _box = "";

    public MaisonVM()
    {
        ChercherCommande = new CommandeAsynchrone(ChercherAsync, () => !EnCours);
        BoxCommande = new Commande(() => { if (!Demonstration.Active) Lancement.Ouvrir($"http://{_box}/"); }, () => _box.Length > 0);
    }

    public void Ouvrir()
    {
        if (!Demonstration.Active)
            return;
        var (vus, connus, nouveau) = Demonstration.AppareilsMaison();
        _box = vus[0].Ip;
        Montrer(vus, connus, new HashSet<string> { nouveau }, "");
    }

    private async Task ChercherAsync()
    {
        if (Demonstration.Active)
            return;
        var (reseau, refus) = await Task.Run(Appareils.Ici);
        if (reseau is null)
        {
            (Message, EstAlerte) = (refus, true);
            return;
        }
        if (Appareils.ADemander(reseau) && MessageBox.Show("Est-ce bien ton réseau ?\n\nWindows ne sait pas dire si celui-ci est privé. Hygie va appeler chacune de ses adresses pour voir qui répond : fais-le chez toi, jamais au travail, à l'hôtel ou sur le Wi-Fi d'un autre.",
                "Appareils", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        await MenerAsync("appareils", "Hygie appelle chaque adresse de ton réseau…", async jeton =>
        {
            var avance = new Cadence<double>(part => Avancer(part, $"{part:P0}"));
            var (ici, vus) = await Task.Run(() => Appareils.ChercherAsync(reseau, avance, jeton), jeton);
            var nouveaux = Appareils.Noter(ici, vus, DateTime.Now);
            _box = ici.Passerelle.ToString();
            Montrer(vus, Appareils.Connus(ici.Cle), nouveaux, ici.Cle);
            return (Message, false);
        });
    }

    private void Montrer(IReadOnlyList<AppareilReseau> vus, IReadOnlyList<AppareilConnu> connus, IReadOnlySet<string> nouveaux, string reseau)
    {
        Trouves = vus.OrderByDescending(a => nouveaux.Contains(a.Adresse))
            .Select(a => new AppareilVM(a, connus.FirstOrDefault(c => string.Equals(c.Adresse, a.Adresse, StringComparison.OrdinalIgnoreCase)), nouveaux.Contains(a.Adresse), reseau)).ToList();
        Message = $"{Mots.Nombre(vus.Count, "appareil")} sur ton réseau en ce moment" + (nouveaux.Count == 0 ? "." : $", dont {Mots.Nombre(nouveaux.Count, "jamais vu ici", "jamais vus ici")}.") + " Un appareil éteint ou en veille n'apparaît pas.";
    }
}
