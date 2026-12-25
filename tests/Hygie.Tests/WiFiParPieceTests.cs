using System.Text;
using Hygie.Coeur.Reseau;

namespace Hygie.Tests;

[Collection("Sauvegardes")]
public sealed class WiFiParPieceTests : IDisposable
{
    private readonly string _bac = Directory.CreateTempSubdirectory("hygie-pieces-").FullName, _avant = WiFiParPiece.Carnet;
    private static readonly DateTime Midi = new(2026, 12, 25, 12, 0, 0);

    public WiFiParPieceTests() => WiFiParPiece.Carnet = Path.Combine(_bac, "wifi.json");

    public void Dispose()
    {
        WiFiParPiece.Carnet = _avant;
        Directory.Delete(_bac, recursive: true);
    }

    private static MesureWiFi Une(string piece, int force, string bande = "5 GHz", int voisins = 0, int meilleure = 0) => new(piece, Midi, "Maison", force, bande, 44, 400, voisins, meilleure);
    private static AntenneWiFi Antenne(string reseau, int force, int frequence, string adresse = "") => new(reseau, adresse.Length > 0 ? adresse : reseau + frequence, force, frequence);
    private static Task<MesureWiFi> Mesurer(params ReleveWiFi[] releves)
    {
        int i = 0;
        return WiFiParPiece.MesurerAsync("Bureau", Midi, null, CancellationToken.None, (_, _) => Task.FromResult(releves[Math.Min(i++, releves.Length - 1)]), TimeSpan.Zero);
    }

    private static byte[] Entree(string nom, byte[] adresse, int force, uint kilohertz)
    {
        // Aux places que donne la documentation de WLAN_BSS_ENTRY.
        var e = new byte[360];
        BitConverter.GetBytes(Encoding.UTF8.GetByteCount(nom)).CopyTo(e, 0);
        Encoding.UTF8.GetBytes(nom).CopyTo(e, 4);
        adresse.CopyTo(e, 40);
        BitConverter.GetBytes(force).CopyTo(e, 56);
        BitConverter.GetBytes(kilohertz).CopyTo(e, 92);
        return e;
    }

    [Fact]
    public void Les_antennes_se_lisent_a_leur_place()
    {
        byte[] adresse = [1, 2, 3, 4, 5, 0xAB];
        byte[] liste = [.. BitConverter.GetBytes(728), .. BitConverter.GetBytes(3), .. Entree("Maison", adresse, -52, 5_220_000), .. Entree("Voi\nsin\u202E", adresse, -70, 2_437_000)];

        var lues = SignalWiFi.LireAntennes(liste); // Trois annoncées, deux présentes.

        Assert.Equal([new AntenneWiFi("Maison", "0102030405AB", -52, 5220), new AntenneWiFi("Voisin", "0102030405AB", -70, 2437)], lues);
        Assert.Equal([("5 GHz", 44), ("2,4 GHz", 6)], lues.Select(a => (a.Bande, a.Canal)));
        Assert.Empty(SignalWiFi.LireAntennes([1, 2]));
    }

    [Theory]
    [InlineData(2412, "2,4 GHz", 1)]
    [InlineData(2484, "2,4 GHz", 14)]
    [InlineData(5180, "5 GHz", 36)]
    [InlineData(5825, "5 GHz", 165)]
    [InlineData(5955, "6 GHz", 1)]
    public void La_frequence_donne_la_bande_et_le_canal(int frequence, string bande, int canal) => Assert.Equal((bande, canal), (Antenne("x", -50, frequence).Bande, Antenne("x", -50, frequence).Canal));

    [Fact]
    public void La_connexion_se_lit_a_sa_place()
    {
        var brut = new byte[600];
        brut[0] = 1;
        new byte[] { 0xA, 0xB, 0xC, 1, 2, 3 }.CopyTo(brut, 560);
        BitConverter.GetBytes(866_700).CopyTo(brut, 580);
        Assert.Equal(("0A0B0C010203", 866), SignalWiFi.LireConnexion(brut));
        brut[0] = 4; // Déconnecté.
        Assert.Null(SignalWiFi.LireConnexion(brut));
        Assert.Null(SignalWiFi.LireConnexion(new byte[100]));
    }

    [Fact]
    public async Task La_mesure_prend_le_milieu_et_l_antenne_qui_a_le_plus_servi()
    {
        ReleveWiFi R(int force, string adresse) => new(EtatWiFi.Connecte, Antenne("Maison", force, 5220, adresse), 400, [Antenne("Maison", force, 5220, adresse)]);

        var m = await Mesurer(R(-60, "A"), R(-90, "A"), R(-62, "A"), R(-40, "B"), R(-61, "A"));

        Assert.Equal(("Bureau", -61, QualiteWiFi.Correcte), (m.Piece, m.Force, m.Qualite));
    }

    [Theory]
    [InlineData(EtatWiFi.SansCarte, "pas de Wi-Fi")]
    [InlineData(EtatWiFi.PasConnecte, "pas connecté")]
    [InlineData(EtatWiFi.LocalisationRefusee, "localisation")]
    public async Task Sans_signal_on_dit_pourquoi(EtatWiFi etat, string dit) => Assert.Contains(dit, (await Assert.ThrowsAsync<IOException>(() => Mesurer(new ReleveWiFi(etat, null, 0, [])))).Message);

    [Fact]
    public void Seuls_les_voisins_du_meme_canal_et_assez_forts_comptent()
    {
        var moi = Antenne("Maison", -50, 2437);
        AntenneWiFi[] autour = [moi, Antenne("Maison", -60, 2437, "relais"), Antenne("a", -60, 2437), Antenne("a", -61, 2437, "a2"), Antenne("b", -60, 2427), Antenne("c", -60, 2462), Antenne("d", -90, 2437), Antenne("e", -60, 5220)];

        Assert.Equal(2, WiFiParPiece.Voisins(moi, autour)); // « c », sur le canal 11, est à cinq canaux.
        Assert.Equal(1, WiFiParPiece.Voisins(Antenne("Maison", -50, 5180), autour)); // 36 et 44, même bloc.
        Assert.Equal(0, WiFiParPiece.Voisins(Antenne("Maison", -50, 5260), autour));
    }

    [Fact]
    public async Task Une_meilleure_antenne_du_meme_reseau_se_remarque()
    {
        var loin = Antenne("Maison", -78, 5220, "loin");
        var m = await Mesurer(new ReleveWiFi(EtatWiFi.Connecte, loin, 40, [loin, Antenne("Maison", -50, 5500, "pres"), Antenne("Voisin", -40, 5220)]));

        Assert.Equal(28, m.Meilleure);
        Assert.Contains("rallume-le sur place", Assert.Single(WiFiParPiece.Conseiller([m]), t => t.Contains("antenne")));
    }

    [Fact]
    public void Le_conseil_suit_ce_qui_est_mesure()
    {
        Assert.Empty(WiFiParPiece.Conseiller([]));
        Assert.Contains("autres pièces", WiFiParPiece.Conseiller([Une("Salon", -50)])[0]);
        Assert.Contains("bien placée", WiFiParPiece.Conseiller([Une("Salon", -50), Une("Bureau", -60)])[0]);
        Assert.Contains("Mesure aussi", WiFiParPiece.Conseiller([Une("Chambre", -80)])[0]);

        var relais = WiFiParPiece.Conseiller([Une("Salon", -45), Une("Couloir", -65), Une("Chambre", -80)]);
        Assert.Contains("vers « Couloir »", relais[0]);
        Assert.Contains("endroits : Chambre.", relais[0]);
        Assert.Contains("2,4 GHz", relais[1]);

        Assert.Contains("mal placée", WiFiParPiece.Conseiller([Une("Entrée", -45), Une("Salon", -70), Une("Chambre", -80)])[0]);
        Assert.Contains("canal", WiFiParPiece.Conseiller([Une("Salon", -45, voisins: 3), Une("Bureau", -50)])[^1]);
        Assert.DoesNotContain(WiFiParPiece.Conseiller([Une("Salon", -45, voisins: 2), Une("Bureau", -50)]), t => t.Contains("canal"));
    }

    [Fact]
    public void Une_piece_ne_garde_que_sa_derniere_mesure()
    {
        WiFiParPiece.Noter(Une("Salon", -70));
        WiFiParPiece.Noter(Une("Bureau", -50));
        WiFiParPiece.Noter(Une("salon", -55));

        Assert.Equal([("Bureau", -50), ("salon", -55)], WiFiParPiece.Lire().Select(m => (m.Piece, m.Force)));
        WiFiParPiece.Oublier(Une("SALON", 0));
        Assert.Equal("Bureau", Assert.Single(WiFiParPiece.Lire()).Piece);
        File.WriteAllText(WiFiParPiece.Carnet, "[null, {\"Piece\":null}, 3]");
        Assert.Empty(WiFiParPiece.Lire());
    }

    [Fact]
    public void Le_nom_d_une_piece_tient_sur_une_ligne()
    {
        Assert.Equal("Salon", WiFiParPiece.Nommer(" Sa\nlon "));
        Assert.Equal(WiFiParPiece.LongueurNom, WiFiParPiece.Nommer(new string('a', 90)).Length);
        Assert.Throws<IOException>(() => WiFiParPiece.Nommer(" \t"));
    }

    [Fact]
    public async Task Lire_le_signal_ne_plante_pas() => Assert.True(Enum.IsDefined((await SignalWiFi.LireAsync(false, CancellationToken.None)).Etat));
}
