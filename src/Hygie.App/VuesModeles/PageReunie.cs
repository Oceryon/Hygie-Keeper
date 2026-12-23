using System.Windows.Input;

namespace Hygie.App.VuesModeles;

/// <summary>
/// Un onglet d'une page réunie : une partie d'Hygie entière, ou l'un des onglets de cette partie.
/// </summary>
/// <param name="rang">L'onglet de la partie que celui-ci montre ; 0 si elle n'en a pas.</param>
/// <param name="voisins">D'autres mots par lesquels la recherche y mène.</param>
public sealed class Volet(string titre, Section partie, int rang = 0, string voisins = "") : ObservableObject
{
    public string Titre => titre;
    public Section Partie => partie;
    public int Rang => rang;
    public string Voisins => voisins;

    /// <summary>Ce qui attend ici ; une partie qui ne détaille pas son nombre le montre sur son premier onglet.</summary>
    public string Compte => partie.Comptes.Count > rang ? partie.Comptes[rang] : rang == 0 ? partie.Compte : "";

    internal void Recompter() => Signaler(nameof(Compte));

    /// <summary>Nom lu par les lecteurs d'écran.</summary>
    public override string ToString() => titre;
}

/// <summary>
/// Une page qui en réunit plusieurs sous une seule rangée d'onglets : le menu reste court, et chaque partie garde son
/// code, sa vue et son nom, par lequel les liens et la recherche la trouvent toujours.
/// </summary>
public sealed class PageReunie : Section
{
    private int _rang;

    public PageReunie(string titre, string icone, params Volet[] volets)
    {
        (Titre, Icone, Volets) = (titre, icone, volets);
        Onglets = volets.Select(v => v.Titre).ToList();
        foreach (var partie in Parties)
            partie.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(Onglet))
                    Suivre(partie);
                else if (e.PropertyName is nameof(Compte) or nameof(Comptes))
                    Recompter();
            };
    }

    public override string Titre { get; }
    public override string Icone { get; }
    public IReadOnlyList<Volet> Volets { get; }
    public IEnumerable<Section> Parties => Volets.Select(v => v.Partie).Distinct();
    public Volet Volet => Volets[_rang];

    /// <summary>Le grand titre ; vide sur l'Accueil, dont la première carte en tient lieu.</summary>
    public string Entete { get; init; } = "";

    public override IReadOnlyList<string> Onglets { get; }

    public override int Onglet
    {
        get => _rang;
        set
        {
            if (value < 0 || value >= Volets.Count || value == _rang)
                return;
            _rang = value;
            // La partie d'abord : la page qui s'affiche s'ouvre sur le bon onglet.
            Volet.Partie.Onglet = Volet.Rang;
            Signaler(nameof(Onglet));
            Signaler(nameof(Volet));
        }
    }

    public override ICommand? Rafraichir => Volet.Partie.Rafraichir;

    /// <summary>Ouvre cette partie, sur son onglet de ce nom s'il est donné.</summary>
    public void Montrer(Section partie, string? onglet = null)
    {
        if (onglet is not null)
            partie.Onglet = Math.Max(0, partie.Onglets.ToList().IndexOf(onglet));
        if (Volet.Partie != partie)
            Onglet = RangDe(partie);
    }

    /// <summary>Une partie change parfois d'onglet elle-même : la rangée de la page la suit.</summary>
    private void Suivre(Section partie)
    {
        if (Volet.Partie == partie)
            Onglet = RangDe(partie);
    }

    private int RangDe(Section partie)
    {
        var volets = Volets.ToList();
        int rang = volets.FindIndex(v => v.Partie == partie && v.Rang == partie.Onglet);
        return rang >= 0 ? rang : volets.FindIndex(v => v.Partie == partie);
    }

    private void Recompter()
    {
        foreach (var v in Volets)
            v.Recompter();
        var pleins = Volets.Where(v => v.Compte.Length > 0).ToList();
        DetailCompte = pleins.Count == 0 ? null : string.Join(", ", pleins.Select(v => $"{v.Titre} : {v.Compte}"));
        Signaler(nameof(DetailCompte));
        // « 99+ » ne s'additionne pas.
        Compte = pleins.Count == 1 ? pleins[0].Compte : pleins.Count == 0 ? "" : pleins.All(v => int.TryParse(v.Compte, out _)) ? $"{pleins.Sum(v => int.Parse(v.Compte, System.Globalization.CultureInfo.InvariantCulture))}" : "99+";
    }

    public override void Activer() => Volet.Partie.Activer();
    public override void Desactiver() => Volet.Partie.Desactiver();
}
