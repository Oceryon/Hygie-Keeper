using System.Windows.Input;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

/// <summary>Onglet « Hygie Keeper » de la page Mises à jour.</summary>
public sealed class VersionHygieVM : ObservableObject
{
    private string _etat = "";
    private bool _telecharge, _echec;
    private double _avance;

    public string Installee { get; } = $"Installée : {Produit.Version}";

    public string Titre => VeilleVersion.Disponible is { } v ? $"La version {v.Version} est disponible" : $"{Produit.Nom} {Produit.Version}";
    public bool ADisponible => VeilleVersion.Disponible is not null;
    public string TexteInstaller => $"Installer la version {VeilleVersion.Disponible?.Version}";

    public string Detail => VeilleVersion.Disponible is { } v
        ? $"Publiée le {v.Date}, {FormatTaille.Texte(v.Taille)}. Hygie se ferme, change de version et se rouvre ; réglages et historique sont gardés."
        : "";

    /// <summary>Le journal des versions est écrit en Markdown ; l'essentiel se lit sans.</summary>
    public string Notes => VeilleVersion.Disponible is { } v ? Alleger(v.Notes) : "";

    public string Etat
    {
        get => _etat;
        private set => Changer(ref _etat, value);
    }

    public bool Echec
    {
        get => _echec;
        private set => Changer(ref _echec, value);
    }

    public bool Telecharge
    {
        get => _telecharge;
        private set => Changer(ref _telecharge, value);
    }

    public double Avance
    {
        get => _avance;
        private set => Changer(ref _avance, value);
    }

    public bool ChercherSeule
    {
        get => Preferences.Lire().ChercherVersions;
        set
        {
            Preferences.Modifier(p => p.ChercherVersions = value);
            Signaler(nameof(ChercherSeule));
        }
    }

    public bool InstallerSeule
    {
        get => Preferences.Lire().InstallerVersions;
        set
        {
            Preferences.Modifier(p => p.InstallerVersions = value);
            Signaler(nameof(InstallerSeule));
        }
    }

    public ICommand ChercherCommande { get; }
    public ICommand InstallerCommande { get; }
    public ICommand VoirCommande { get; } = new Commande(() => Lancement.Ouvrir("https://github.com/Oceryon/Hygie-Keeper/releases"));

    public VersionHygieVM()
    {
        ChercherCommande = new CommandeAsynchrone(ChercherAsync, () => !Telecharge);
        InstallerCommande = new CommandeAsynchrone(InstallerAsync, () => ADisponible);
        VeilleVersion.Change += Montrer;
        Montrer();
    }

    private void Montrer()
    {
        foreach (var nom in new[] { nameof(Titre), nameof(ADisponible), nameof(TexteInstaller), nameof(Detail), nameof(Notes) })
            Signaler(nom);
        if (Telecharge)
            return;
        Echec = false;
        Etat = Preferences.Lire().DerniereRechercheVersion is not { } date ? "Pas encore cherché."
            : (ADisponible ? "" : "Hygie est à jour. ") + $"Dernière recherche le {date:dd/MM/yyyy à HH:mm}.";
    }

    private async Task ChercherAsync()
    {
        Echec = false;
        Etat = "Recherche sur GitHub…";
        try { await VeilleVersion.ChercherAsync(); }
        catch (ErreurMiseAJour e) { Rater(e); }
    }

    private async Task InstallerAsync()
    {
        if (VeilleVersion.Empechement() is { } raison)
        {
            (Echec, Etat) = (true, raison);
            return;
        }
        (Echec, Avance, Telecharge) = (false, 0, true);
        Etat = "Téléchargement, puis contrôle de la signature…";
        try { await VeilleVersion.InstallerAsync(VeilleVersion.Disponible!, new Progress<double>(a => Avance = a)); }
        catch (ErreurMiseAJour e) { Rater(e); }
        finally { Telecharge = false; }
    }

    private void Rater(ErreurMiseAJour e)
    {
        Suivi.NoterErreur("nouvelle version", e);
        (Echec, Etat) = (true, e.Message);
    }

    internal static string Alleger(string notes) =>
        string.Join("\n", notes.Split('\n').Select(l => l.StartsWith('#') ? l.TrimStart('#', ' ') : l.StartsWith("- ", StringComparison.Ordinal) ? "•  " + l[2..] : l)
            .Select(l => l.Replace("**", "").Replace("`", ""))).Trim();
}
