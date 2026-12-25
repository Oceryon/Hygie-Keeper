using System.IO;
using System.Windows.Input;
using Hygie.Coeur.Reseau;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed class PieceVM(MesureWiFi mesure, WiFiParPieceVM page)
{
    // De -90 dBm, presque rien, à -40, à côté de la box.
    private const double Rien = -90, Plein = -40;

    public string Nom => mesure.Piece;
    public double Part => Math.Clamp((mesure.Force - Rien) / (Plein - Rien) * 100, 2, 100);
    public bool EstFaible => mesure.EstFaible;
    public string Qualite => mesure.Qualite switch { QualiteWiFi.Bonne => "Bon", QualiteWiFi.Correcte => "Correct", QualiteWiFi.Faible => "Faible", _ => "Très faible" };
    public string Detail => $"{mesure.Force} dBm, {mesure.Bande}, canal {mesure.Canal}" + (mesure.Debit > 0 ? $", jusqu'à {mesure.Debit} Mbit/s" : "")
        + (mesure.Voisins == 0 ? "" : $", {Mots.Nombre(mesure.Voisins, "voisin sur ce canal", "voisins sur ce canal")}") + $", mesuré le {mesure.Date:dd/MM à HH:mm}";
    public ICommand RefaireCommande { get; } = new CommandeAsynchrone(() => page.MesurerAsync(mesure.Piece), () => page.Libre);
    public ICommand OublierCommande { get; } = new Commande(() => page.Oublier(mesure), () => page.Libre);

    public override string ToString() => $"{Nom}, {Qualite}, {Detail}";
}

public sealed class PiecesWiFiVM : Section
{
    public override string Titre => "Wi-Fi par pièce";
    public override string Icone => "\uE701";
    public WiFiParPieceVM Travail { get; } = new();

    public override void Activer() => Travail.Charger();
}

/// <summary>On se promène avec le portable, on nomme chaque pièce : Hygie dit où le Wi-Fi faiblit et quoi faire.</summary>
public sealed class WiFiParPieceVM : TravailVM
{
    private string _piece = "";
    private bool _localisation;
    private IReadOnlyList<PieceVM> _pieces = [];
    private IReadOnlyList<string> _conseils = [];

    public string Piece { get => _piece; set { if (Changer(ref _piece, value)) CommandManager.InvalidateRequerySuggested(); } }

    /// <summary>Windows cache la force du Wi-Fi tant que la localisation est coupée.</summary>
    public bool Localisation { get => _localisation; private set => Changer(ref _localisation, value); }
    public IReadOnlyList<PieceVM> Pieces { get => _pieces; private set => Changer(ref _pieces, value); }
    public IReadOnlyList<string> Conseils { get => _conseils; private set { if (Changer(ref _conseils, value)) Signaler(nameof(ADesConseils)); } }
    public bool ADesConseils => Conseils.Count > 0;

    public ICommand MesurerCommande { get; }
    public ICommand LocalisationCommande { get; } = new Commande(() => Lancement.Ouvrir("ms-settings:privacy-location"));

    public WiFiParPieceVM() => MesurerCommande = new CommandeAsynchrone(() => MesurerAsync(Piece), () => !EnCours && Piece.Trim().Length > 0);

    public void Charger() => Montrer(Demonstration.Active ? Demonstration.PiecesWiFi() : WiFiParPiece.Lire());

    private void Montrer(IReadOnlyList<MesureWiFi> mesures)
    {
        Pieces = mesures.Select(m => new PieceVM(m, this)).ToList();
        Conseils = WiFiParPiece.Conseiller(mesures);
    }

    internal Task MesurerAsync(string piece) => Demonstration.Active ? Task.CompletedTask : MenerAsync("Wi-Fi par pièce", "Hygie écoute le Wi-Fi, reste au même endroit une dizaine de secondes…", async jeton =>
    {
        Localisation = false;
        var avance = new Cadence<double>(part => Avancer(part, $"{part:P0}"));
        try
        {
            var mesure = await Task.Run(() => WiFiParPiece.MesurerAsync(piece, DateTime.Now, avance, jeton), jeton);
            WiFiParPiece.Noter(mesure);
            Piece = "";
            Montrer(WiFiParPiece.Lire());
            return ($"« {mesure.Piece} » est noté. Va dans la pièce suivante.", false);
        }
        catch (IOException e)
        {
            Localisation = e.Message == WiFiParPiece.Empechement(EtatWiFi.LocalisationRefusee);
            return (e.Message, true);
        }
    });

    internal void Oublier(MesureWiFi mesure)
    {
        if (Demonstration.Active)
            return;
        WiFiParPiece.Oublier(mesure);
        Montrer(WiFiParPiece.Lire());
    }
}
