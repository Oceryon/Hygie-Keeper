using System.Text.Json;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Reseau;

public enum QualiteWiFi { Bonne, Correcte, Faible, Mauvaise }

/// <param name="Voisins">Réseaux d'autrui qui parlent sur le même canal, assez fort pour gêner.</param>
/// <param name="Meilleure">Écart, en décibels, avec une autre antenne du même réseau mieux entendue ici ; zéro sinon.</param>
public sealed record MesureWiFi(string Piece, DateTime Date, string Reseau, int Force, string Bande, int Canal, int Debit, int Voisins, int Meilleure)
{
    public QualiteWiFi Qualite => Force >= -60 ? QualiteWiFi.Bonne : Force >= -67 ? QualiteWiFi.Correcte : Force >= -75 ? QualiteWiFi.Faible : QualiteWiFi.Mauvaise;
    public bool EstFaible => Qualite >= QualiteWiFi.Faible;
}

/// <summary>
/// Le Wi-Fi, pièce après pièce : on porte le portable, on nomme la pièce, Hygie note la force du signal. Elle en déduit s'il
/// vaut mieux déplacer la box, poser un relais, ou seulement changer de canal. Les noms des pièces et du réseau restent ici.
/// </summary>
public static class WiFiParPiece
{
    public const int LongueurNom = 40;
    private const int Lectures = 5, Maximum = 60, GeneurMinimal = -82, EcartUtile = 10;

    internal static string Carnet { get; set; } = Path.Combine(Produit.Donnees, "wifi-pieces.json");

    /// <summary>Quelques secondes au même endroit : le signal bouge tout seul de plusieurs décibels d'un instant à l'autre.</summary>
    /// <exception cref="IOException">Pas de mesure : le texte dit pourquoi.</exception>
    public static async Task<MesureWiFi> MesurerAsync(string piece, DateTime maintenant, IProgress<double>? avance, CancellationToken jeton, Func<bool, CancellationToken, Task<ReleveWiFi>>? lire = null, TimeSpan? pause = null)
    {
        lire ??= SignalWiFi.LireAsync;
        var releves = new List<ReleveWiFi>();
        for (int i = 0; i < Lectures; i++)
        {
            if (i > 0)
                await Task.Delay(pause ?? TimeSpan.FromSeconds(1), jeton);
            var r = await lire(i == 0, jeton);
            if (Empechement(r.Etat) is { } non)
                throw new IOException(non);
            releves.Add(r);
            avance?.Report((i + 1.0) / Lectures);
        }
        // Celle qui a servi le plus souvent : le PC peut changer d'antenne en route.
        var servies = releves.GroupBy(r => r.Antenne!.Adresse).MaxBy(g => g.Count())!.ToList();
        var antenne = servies[^1].Antenne!;
        int force = servies.Select(r => r.Antenne!.Force).Order().ElementAt(servies.Count / 2);
        var autour = releves[0].Autour;
        return new(Nommer(piece), maintenant, antenne.Reseau, force, antenne.Bande, antenne.Canal, servies[^1].Debit, Voisins(antenne, autour), Meilleure(antenne, force, autour));
    }

    public static string? Empechement(EtatWiFi etat) => etat switch
    {
        EtatWiFi.Connecte => null,
        EtatWiFi.SansCarte => "Ce PC n'a pas de Wi-Fi, ou son service est arrêté.",
        EtatWiFi.LocalisationRefusee => "Windows ne dit la force du Wi-Fi que si la localisation est permise aux applications de bureau : les réseaux autour de toi disent où tu es.",
        _ => "Ce PC n'est pas connecté en Wi-Fi. Débranche le câble s'il y en a un, rejoins ton réseau, et recommence.",
    };

    internal static string Nommer(string piece) => string.Concat(piece.Where(c => !char.IsControl(c))).Trim() is { Length: > 0 } net ? net[..Math.Min(net.Length, LongueurNom)].TrimEnd() : throw new IOException("Donne d'abord un nom à la pièce.");

    /// <summary>
    /// Sur 2,4 GHz, un canal en couvre quatre de chaque côté : seuls 1, 6 et 11 ne se gênent pas. Sur 5 et 6 GHz, on ne compte
    /// que ceux du même bloc de quatre, la largeur la plus courante.
    /// </summary>
    internal static int Voisins(AntenneWiFi moi, IReadOnlyList<AntenneWiFi> autour) => autour.Where(a => a.Force >= GeneurMinimal && a.Bande == moi.Bande && a.Reseau != moi.Reseau
        && (moi.Bande == "2,4 GHz" ? Math.Abs(a.Canal - moi.Canal) <= 4 : Bloc(a) == Bloc(moi))).Select(a => a.Reseau.Length > 0 ? a.Reseau : a.Adresse).Distinct().Count();

    // 36 à 48, 52 à 64, 100 à 112… puis 149 à 161, décalés d'un ; en 6 GHz, 1 à 13, 17 à 29…
    private static int Bloc(AntenneWiFi a) => a.Bande == "6 GHz" ? (a.Canal - 1) / 16 : a.Canal >= 149 ? 100 + (a.Canal - 149) / 16 : (a.Canal - 36) / 16;

    private static int Meilleure(AntenneWiFi moi, int force, IReadOnlyList<AntenneWiFi> autour) =>
        moi.Reseau.Length > 0 && autour.Where(a => a.Reseau == moi.Reseau && a.Adresse != moi.Adresse && a.Bande == moi.Bande).Select(a => a.Force - force).DefaultIfEmpty(0).Max() is >= EcartUtile and var ecart ? ecart : 0;

    /// <summary>Ce qu'il faut faire, le plus utile d'abord.</summary>
    public static IReadOnlyList<string> Conseiller(IReadOnlyList<MesureWiFi> mesures)
    {
        if (mesures.Count == 0)
            return [];
        var avis = new List<string>();
        string Pieces(IEnumerable<MesureWiFi> liste) => string.Join(", ", liste.Select(m => m.Piece));
        // Ici, c'est le PC qui s'accroche à la mauvaise antenne : bouger la box n'y ferait rien.
        var accroche = mesures.Where(m => m.EstFaible && m.Meilleure > 0).ToList();
        if (accroche.Count > 0)
            avis.Add($"{Pieces(accroche)} : une autre antenne de ton réseau y est bien mieux entendue, mais le PC reste sur la première. Coupe le Wi-Fi et rallume-le sur place : il prendra la plus proche.");
        var faibles = mesures.Where(m => m.EstFaible && m.Meilleure == 0).ToList();
        if (faibles.Count == 0)
        {
            if (accroche.Count == 0)
                avis.Add(mesures.Count == 1 ? "Le signal est bon ici. Mesure les autres pièces pour savoir où il baisse." : "Le signal suffit partout où tu l'as mesuré : la box est bien placée.");
        }
        else if (mesures.Count == 1)
            avis.Add("Le signal est faible ici. Mesure aussi la pièce où est la box, et celles entre les deux : c'est ce qui dira quoi faire.");
        else if (faibles.Count * 2 > mesures.Count)
            avis.Add($"Faible dans {Mots.Nombre(faibles.Count, "pièce")} sur {mesures.Count} : la box est mal placée. Rapproche-la du milieu du logement, en hauteur, hors d'un meuble, loin d'un micro-ondes ou d'une grande masse de métal. Mesure de nouveau avant d'acheter quoi que ce soit.");
        else
        {
            var proche = mesures.Where(m => m.Qualite == QualiteWiFi.Correcte).MinBy(m => m.Force) ?? mesures.Where(m => !m.EstFaible).MinBy(m => m.Force);
            avis.Add($"Bon ailleurs, faible à ces endroits : {Pieces(faibles)}. Essaie d'abord de rapprocher la box ; si elle ne peut pas bouger, un relais posé à mi-chemin{(proche is null ? "" : $", vers « {proche.Piece} »,")} suffit. Dans la pièce faible elle-même, il ne répéterait qu'un signal faible.");
        }
        if (faibles.Where(m => m.Bande != "2,4 GHz").ToList() is { Count: > 0 } hautes)
            avis.Add($"{Pieces(hautes)} : le PC y est en {hautes[0].Bande}, rapide mais vite arrêté par les murs. En 2,4 GHz, il irait moins vite et tiendrait mieux.");
        if (mesures.Where(m => m.Bande == "2,4 GHz" && !m.EstFaible).ToList() is { Count: > 0 } basses)
            avis.Add($"{Pieces(basses)} : le signal est bon, mais en 2,4 GHz. Si ta box a aussi du 5 GHz, le PC y serait plus rapide.");
        if (mesures.MaxBy(m => m.Voisins) is { Voisins: >= 3 } charge)
            avis.Add($"{Mots.Nombre(charge.Voisins, "réseau voisin parle", "réseaux voisins parlent")} sur le même canal ({charge.Canal}, {charge.Bande}) dans « {charge.Piece} ». "
                + (charge.Bande == "2,4 GHz" ? "Dans les réglages de la box, essaie le canal 1, 6 ou 11 le moins chargé, ou laisse-la choisir." : "Un autre canal, dans les réglages de la box, sera plus calme."));
        return avis;
    }

    // --- Ce qui a été mesuré ---

    /// <summary>Une seule mesure par pièce, la dernière ; un carnet illisible vaut un carnet vide.</summary>
    public static IReadOnlyList<MesureWiFi> Lire()
    {
        try
        {
            return new FileInfo(Carnet) is { Exists: true, Length: < 1 << 20 }
                ? (JsonSerializer.Deserialize<List<MesureWiFi?>>(File.ReadAllText(Carnet)) ?? []).OfType<MesureWiFi>().Where(m => m is { Piece.Length: > 0 and <= LongueurNom, Reseau: not null, Bande: not null }).Take(Maximum).ToList() : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { return []; }
    }

    public static void Noter(MesureWiFi mesure) => Ecrire([.. Lire().Where(m => !Meme(m, mesure)), mesure]);

    public static void Oublier(MesureWiFi mesure) => Ecrire(Lire().Where(m => !Meme(m, mesure)));

    private static bool Meme(MesureWiFi a, MesureWiFi b) => string.Equals(a.Piece, b.Piece, StringComparison.CurrentCultureIgnoreCase);

    private static void Ecrire(IEnumerable<MesureWiFi> toutes) => DossierDonnees.Ecrire(Carnet, JsonSerializer.Serialize(toutes.TakeLast(Maximum).ToList()));
}
