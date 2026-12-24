using Hygie.Coeur.Supervision;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;
using Xunit.Abstractions;

namespace Hygie.Tests;

/// <summary>Coupures d'Internet et antenne Starlink, sans réseau : tout ce qui vient de Windows ou de l'antenne est joué.</summary>
public sealed class ReseauTests(ITestOutputHelper sortie) : IDisposable
{
    private static readonly DateTime Midi = new(2026, 12, 16, 12, 0, 0);
    private const string Cable = "cable", Wifi = "wifi";

    private readonly string _dossier = Directory.CreateTempSubdirectory("hygie-reseau-").FullName;
    private readonly MesuresCommunes _mesures = new();
    private readonly List<PassageReseau> _passages = [];
    private DateTime _maintenant;
    private int _seuil = 3;
    private string _cause = "";
    private int? _habitude = 0;

    public void Dispose()
    {
        _mesures.Dispose();
        Directory.Delete(_dossier, recursive: true);
    }

    private Contexte Contexte() => new(_dossier, "essai", () => _seuil, _mesures, () => []);

    private SondeCoupures Coupures() => new(Contexte(), d => _passages.Where(p => p.Quand > d && p.Quand <= _maintenant).OrderBy(p => p.Quand).ToList(),
        () => new Dictionary<string, ReseauActif> { [Cable] = new("STARLINK", false, true), [Wifi] = new("Téléphone", true, false) }, (_, _) => _cause, (_, _) => _habitude);

    private void Perdre(string carte, DateTime quand, bool reliee = true) => _passages.Add(new(quand, carte, true, false, reliee));
    private void Retrouver(string carte, DateTime quand) => _passages.Add(new(quand, carte, false, true, true));

    /// <summary>Passe tous les quarts de minute, comme le superviseur, et rend tout ce qui a été dit.</summary>
    private List<Vu> Passer(Sonde sonde, DateTime de, DateTime a)
    {
        var vus = new List<Vu>();
        for (_maintenant = de; _maintenant <= a; _maintenant = _maintenant.AddSeconds(15))
            vus.AddRange(sonde.Observer(_maintenant));
        return vus;
    }

    // --- Coupures ---

    [Fact]
    public void Coupure_DonneSaDureeEtSaCause()
    {
        _cause = "obstacle devant l'antenne";
        Perdre(Cable, Midi.AddSeconds(61));
        Retrouver(Cable, Midi.AddSeconds(79));
        var vu = Assert.Single(Passer(Coupures(), Midi, Midi.AddMinutes(5)));
        Assert.Equal(Gravite.Information, vu.Gravite);
        Assert.Equal("Internet coupé pendant 18 s", vu.Titre);
        Assert.Equal("STARLINK, de 12:01:01 à 12:01:19. Cause : obstacle devant l'antenne.", vu.Detail);
    }

    // --- Où est la panne ---

    private static readonly System.Net.IPAddress LaBox = System.Net.IPAddress.Parse("192.168.1.1");

    private SondeCoupures Situees(Func<string, EtatLiaison?> liaison, List<CoupurePassee> notees) => new(Contexte(),
        d => _passages.Where(p => p.Quand > d && p.Quand <= _maintenant).OrderBy(p => p.Quand).ToList(), () => new Dictionary<string, ReseauActif> { [Cable] = new("Fibre", false, true) },
        (_, _) => "", (_, _) => 0, notees.Add, new VigieBox((carte, _) => liaison(carte)));

    private bool EnPanne => _maintenant >= Midi.AddMinutes(1) && _maintenant < Midi.AddMinutes(9);

    [Theory]
    [InlineData(true, false, true, LieuPanne.Ligne)]
    [InlineData(true, false, false, LieuPanne.Box)]
    [InlineData(false, true, false, LieuPanne.SansFil)]
    [InlineData(false, false, false, LieuPanne.Cable)]
    public void Lieu_SeDitPendantPuisSeGarde(bool reliee, bool sansFil, bool repond, string lieu)
    {
        Perdre(Cable, Midi.AddMinutes(1));
        Retrouver(Cable, Midi.AddMinutes(9));
        var notees = new List<CoupurePassee>();
        var vus = Passer(Situees(_ => EnPanne ? new(reliee, sansFil, LaBox, repond) : new(true, sansFil, LaBox, true), notees), Midi, Midi.AddMinutes(12));
        Assert.Contains(LieuPanne.Phrase(lieu), vus[0].Detail);
        Assert.Contains($"Où : {lieu}.", vus[1].Detail);
        Assert.Equal(lieu, Assert.Single(notees).Lieu);
    }

    /// <summary>Des box ne répondent jamais à cette question : leur silence pendant une panne ne les accuse pas.</summary>
    [Fact]
    public void Lieu_UneBoxToujoursMuetteNEstPasAccusee()
    {
        Perdre(Cable, Midi.AddMinutes(1));
        Retrouver(Cable, Midi.AddMinutes(9));
        var notees = new List<CoupurePassee>();
        Passer(Situees(_ => new(true, false, LaBox, false), notees), Midi, Midi.AddMinutes(12));
        Assert.Equal("", Assert.Single(notees).Lieu);
    }

    /// <summary>La ligne tombe, puis on redémarre la box par acquit de conscience : c'est la ligne.</summary>
    [Fact]
    public void Lieu_RedemarrerLaBoxNeLAccusePas()
    {
        Perdre(Cable, Midi.AddMinutes(1));
        Retrouver(Cable, Midi.AddMinutes(9));
        var notees = new List<CoupurePassee>();
        Passer(Situees(_ => new(true, false, LaBox, !EnPanne || _maintenant < Midi.AddMinutes(6)), notees), Midi, Midi.AddMinutes(12));
        Assert.Equal(LieuPanne.Ligne, Assert.Single(notees).Lieu);
    }

    [Fact]
    public void Lieu_LeReleveLeDitEtLHistoriqueLeGarde()
    {
        var une = new CoupurePassee(Midi, Midi.AddMinutes(3), "Fibre", Lieu: LieuPanne.Ligne);
        var releve = HistoriqueConnexion.Releve([une, new(Midi.AddHours(1), Midi.AddHours(1.1), "Fibre")], Midi.Date, Midi.Date);
        Assert.Contains("Où : ligne ou fournisseur (1), inconnu (1).", releve);
        Assert.Contains("12:03:00, 3 min, ligne ou fournisseur", releve);
        Assert.Contains("la box répondait à ce PC", releve);
        // Le journal de Windows raconte la même coupure sans le savoir.
        Assert.Equal(une, Assert.Single(HistoriqueConnexion.Fusionner([une with { Lieu = "" }], [une], Midi.AddDays(-1))));
        Assert.Equal(une, Assert.Single(HistoriqueConnexion.Fusionner([une], [une with { Lieu = "", Debut = Midi.AddSeconds(-1) }], Midi.AddDays(-1))));
    }

    [Theory]
    [InlineData("192.168.1.1", true)]
    [InlineData("10.0.0.1", true)]
    [InlineData("172.20.10.1", true)]
    [InlineData("100.64.0.1", true)]
    [InlineData("fe80::1", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("8.8.8.8", false)]
    [InlineData("2001:4860:4860::8888", false)]
    public void Lieu_RienNeSortDeLaMaison(string adresse, bool maison) => Assert.Equal(maison, VigieBox.EstDeLaMaison(System.Net.IPAddress.Parse(adresse)));

    /// <summary>Sur ce PC : ne doit ni échouer ni durer, quelle que soit la carte.</summary>
    [Fact]
    public void Lieu_SeLitSurCePc()
    {
        var vigie = new VigieBox();
        var cartes = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().Where(c => c.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up).Select(c => JournalConnexions.Cle(c.Id)).ToList();
        vigie.Apprendre(cartes);
        foreach (var carte in cartes)
            sortie.WriteLine($"{carte} : {vigie.Situer(carte)}");
        Assert.Equal("", vigie.Situer("absente"));
    }

    /// <summary>L'après-midi du 16/12/2026 : le téléphone prenait le relais, et l'ancien veilleur ne voyait rien.</summary>
    [Fact]
    public void Coupure_SeVoitMemeQuandUneAutreConnexionPrendLeRelais()
    {
        Perdre(Cable, Midi.AddSeconds(60));
        Retrouver(Wifi, Midi.AddSeconds(76));
        Retrouver(Cable, Midi.AddSeconds(95));
        Perdre(Wifi, Midi.AddSeconds(126), reliee: false);
        var vu = Assert.Single(Passer(Coupures(), Midi, Midi.AddMinutes(10)));
        Assert.Equal("STARLINK coupé pendant 35 s, relais par « Téléphone »", vu.Titre);
        Assert.Contains("son forfait", vu.Detail);
    }

    [Fact]
    public void Coupure_DebrancherUneCarteEnTropNEnEstPasUne()
    {
        Retrouver(Wifi, Midi.AddSeconds(20));
        Perdre(Cable, Midi.AddSeconds(60), reliee: false);
        Assert.Empty(Passer(Coupures(), Midi, Midi.AddMinutes(10)));
    }

    [Fact]
    public void Coupure_UneNuitEteinteNEnEstPasUne()
    {
        var sonde = Coupures();
        Passer(sonde, Midi, Midi.AddMinutes(1));
        Perdre(Cable, Midi.AddMinutes(2), reliee: false);
        Retrouver(Cable, Midi.AddHours(8));
        Assert.Empty(Passer(sonde, Midi.AddHours(8).AddMinutes(1), Midi.AddHours(8).AddMinutes(9)));
    }

    [Fact]
    public void Coupure_LongueSeDitPendantPuisApres()
    {
        _cause = SondeCoupures.CauseParmi(null, Midi, Midi);
        Perdre(Cable, Midi.AddMinutes(1));
        Retrouver(Cable, Midi.AddMinutes(13));
        var vus = Passer(Coupures(), Midi, Midi.AddMinutes(20));
        Assert.Equal(["Plus d'Internet depuis 5 min", "Internet coupé pendant 12 min"], vus.Select(v => v.Titre));
        Assert.Equal(Gravite.Attention, vus[0].Gravite);
        Assert.Contains("son câble", vus[0].Detail);
    }

    [Fact]
    public void Coupures_EnSerieUneSeuleAlertePuisUnBilan()
    {
        _cause = "recherche des satellites";
        for (int i = 0; i < 11; i++)
        {
            Perdre(Cable, Midi.AddMinutes(1 + 15 * i));
            Retrouver(Cable, Midi.AddMinutes(1 + 15 * i).AddSeconds(40));
        }
        var vus = Passer(Coupures(), Midi, Midi.AddHours(5));
        foreach (var v in vus)
            sortie.WriteLine($"{v.Gravite} | {v.Titre} | {v.Detail}");
        Assert.Equal(5, vus.Count);
        var alerte = Assert.Single(vus, v => v.Gravite != Gravite.Information);
        Assert.Equal("Connexion instable : 3 coupures en une heure", alerte.Titre);
        Assert.Contains("Aucune dans les 30 jours d'avant.", alerte.Detail);
        Assert.Equal("Connexion de nouveau stable, après 11 coupures", vus[^1].Titre);
        Assert.Contains("7 min 20 en tout, la plus longue de 40 s", vus[^1].Detail);
        Assert.Contains("recherche des satellites (11)", vus[^1].Detail);
    }

    [Fact]
    public void Coupures_EspaceesNAlertentPas()
    {
        for (int i = 0; i < 5; i++)
        {
            Perdre(Cable, Midi.AddMinutes(1 + 45 * i));
            Retrouver(Cable, Midi.AddMinutes(2 + 45 * i));
        }
        Assert.DoesNotContain(Passer(Coupures(), Midi, Midi.AddHours(4)), v => v.Gravite != Gravite.Information);
    }

    /// <summary>Hygie relancée pendant la série : ni seconde alerte, ni bilan perdu.</summary>
    [Fact]
    public void Coupures_LaSerieSurvitAUnRedemarrage()
    {
        for (int i = 0; i < 4; i++)
        {
            Perdre(Cable, Midi.AddMinutes(1 + 10 * i));
            Retrouver(Cable, Midi.AddMinutes(2 + 10 * i));
        }
        Assert.Contains(Passer(Coupures(), Midi, Midi.AddMinutes(40)), v => v.Gravite == Gravite.Attention);
        Perdre(Cable, Midi.AddMinutes(50));
        Retrouver(Cable, Midi.AddMinutes(51));
        Assert.Equal("Connexion de nouveau stable, après 5 coupures", Assert.Single(Passer(Coupures(), Midi.AddMinutes(45), Midi.AddHours(3))).Titre);
    }

    [Fact]
    public void Cause_RetientLaPlusLongueAutourDeLaCoupure()
    {
        CoupureAntenne[] notees =
        [
            new(Midi.AddMinutes(-5), TimeSpan.FromMinutes(3), "surchauffe de l'antenne"),
            new(Midi.AddSeconds(-8), TimeSpan.FromSeconds(3), "obstacle devant l'antenne"),
            new(Midi.AddSeconds(-4), TimeSpan.FromSeconds(30), "recherche des satellites"),
        ];
        Assert.Equal("recherche des satellites", SondeCoupures.CauseParmi(notees, Midi, Midi.AddSeconds(20)));
        Assert.Equal("", SondeCoupures.CauseParmi(notees, Midi.AddHours(1), Midi.AddHours(1).AddSeconds(20)));
    }

    // --- Antenne ---

    private static readonly Orientation Voulue = new(-25, 66), Couchee = new(-63.7, 64.2);

    private static EtatAntenne Etat(Orientation vise, params string[] alertes) => new(vise, Voulue, Fiable: true, Motorisee: false, alertes);

    private static List<Vu> Suivre(SondeAntenne sonde, DateTime de, TimeSpan duree)
    {
        var vus = new List<Vu>();
        for (var t = de; t <= de + duree; t = t.AddMinutes(1))
            vus.AddRange(sonde.Observer(t));
        return vus;
    }

    /// <summary>Les valeurs mêmes du 16/12/2026, après le coup de vent.</summary>
    [Fact]
    public void Antenne_RenverseeParLeVent()
    {
        _seuil = 5;
        EtatAntenne? etat = Etat(new(-24, 65));
        var sonde = new SondeAntenne(Contexte(), () => etat);
        Assert.StartsWith("Position de l'antenne", Assert.Single(Suivre(sonde, Midi, TimeSpan.FromHours(2))).Titre);
        etat = Etat(Couchee);
        var vu = Assert.Single(Suivre(sonde, Midi.AddHours(3), TimeSpan.FromHours(5)));
        Assert.Equal(Gravite.Alerte, vu.Gravite);
        Assert.Matches(@"a bougé de 1\d°", vu.Titre);
        Assert.Contains("tourner d'environ 39° dans le sens des aiguilles d'une montre", vu.Detail);
        etat = Etat(new(-24.5, 65.3));
        Assert.Equal("L'antenne Starlink a retrouvé sa place", Assert.Single(Suivre(sonde, Midi.AddHours(9), TimeSpan.FromHours(2))).Titre);
    }

    /// <summary>Hygie mise à jour alors que l'antenne est déjà de travers : elle le dit, et n'apprend pas la mauvaise place.</summary>
    [Fact]
    public void Antenne_DejaDeTraversNEstPasRetenue()
    {
        _seuil = 5;
        EtatAntenne? etat = Etat(Couchee);
        var sonde = new SondeAntenne(Contexte(), () => etat);
        Assert.Equal("Antenne Starlink mal orientée : 16° d'écart", Assert.Single(Suivre(sonde, Midi, TimeSpan.FromHours(6))).Titre);
        // Relancée, elle ne le répète pas.
        sonde = new SondeAntenne(Contexte(), () => etat);
        Assert.Empty(Suivre(sonde, Midi.AddHours(7), TimeSpan.FromHours(1)));
        etat = Etat(new(-27, 65));
        Assert.StartsWith("Position de l'antenne", Assert.Single(Suivre(sonde, Midi.AddHours(9), TimeSpan.FromHours(1))).Titre);
    }

    [Fact]
    public void Antenne_UneRafaleOuUnTremblementNAlertentPas()
    {
        _seuil = 5;
        EtatAntenne? etat = Etat(Voulue);
        var sonde = new SondeAntenne(Contexte(), () => etat);
        Suivre(sonde, Midi, TimeSpan.FromMinutes(20));
        for (int i = 0; i < 30; i++)
        {
            etat = Etat(i % 2 == 0 ? new(-25, 75) : new(-26.5, 66.5));
            Assert.Empty(sonde.Observer(Midi.AddMinutes(30 + i)));
        }
    }

    [Fact]
    public void Antenne_RedresseeVersLaBonneDirectionNInquietePas()
    {
        _seuil = 5;
        EtatAntenne? etat = Etat(Couchee);
        var sonde = new SondeAntenne(Contexte(), () => etat);
        Suivre(sonde, Midi, TimeSpan.FromMinutes(5));
        Assert.Contains("retenue", Assert.Single(sonde.Observer(Midi.AddDays(4))).Titre);
        etat = Etat(Voulue);
        var vus = Suivre(sonde, Midi.AddDays(5), TimeSpan.FromHours(1));
        Assert.All(vus, v => Assert.Equal(Gravite.Information, v.Gravite));
        Assert.Equal(2, vus.Count);
    }

    [Fact]
    public void Antenne_PerdueOuMotoriseeNeSeComparePas()
    {
        _seuil = 5;
        Assert.Empty(Suivre(new SondeAntenne(Contexte(), () => Etat(Couchee) with { Fiable = false }), Midi, TimeSpan.FromHours(1)));
        Assert.Empty(Suivre(new SondeAntenne(Contexte(), () => Etat(Couchee) with { Motorisee = true }), Midi, TimeSpan.FromHours(1)));
    }

    [Fact]
    public void Antenne_DitSesPropresPlaintesUneFois()
    {
        _seuil = 5;
        var sonde = new SondeAntenne(Contexte(), () => Etat(Voulue, "mât trop penché"));
        Assert.Equal("Antenne Starlink : mât trop penché", Assert.Single(Suivre(sonde, Midi, TimeSpan.FromMinutes(5))).Titre);
    }

    [Fact]
    public void Antenne_AbsenteNEstRedemandeeQuUneFoisParHeure()
    {
        int demandes = 0;
        var sonde = new SondeAntenne(Contexte(), () => { demandes++; return null; });
        Assert.Empty(Suivre(sonde, Midi, TimeSpan.FromHours(3)));
        Assert.Equal(4, demandes);
        Assert.Empty(Directory.GetFiles(_dossier));
    }

    [Fact]
    public void Antenne_VeilleurCoupePlusRienNeLInterroge()
    {
        bool lachee = false;
        var veilleurs = new[] { new Veilleur("essai", "g", "n", "d", TimeSpan.FromMinutes(1), c => new SondeAntenne(c, () => null, () => lachee = true)) };
        using var superviseur = new Superviseur(veilleurs, new JournalSupervision(_dossier));
        superviseur.Appliquer(new Preferences());
        superviseur.Passer(Midi);
        Assert.False(lachee);
        superviseur.Appliquer(new Preferences { Veilleurs = { ["essai"] = new(false, false) } });
        superviseur.Passer(Midi.AddMinutes(1));
        Assert.True(lachee);
    }

    [Fact]
    public void Orientation_PresDeLaVerticaleLAzimutNePesePas()
    {
        Assert.True(new Orientation(0, 89).Ecart(new(180, 89)) < 2.1);
        Assert.Equal(90, new Orientation(0, 0).Ecart(new(90, 0)), 3);
        Assert.Equal(20, new Orientation(170, 60).Rotation(new(-170, 60)), 3);
        Assert.Equal("", SondeAntenne.Remede(new(0, 88), new(120, 87)));
        Assert.Contains("sens inverse des aiguilles", SondeAntenne.Remede(new(10, 60), new(-20, 60)));
    }

    // --- Ce que l'antenne répond ---

    private static byte[] Champ(int numero, byte genre, IEnumerable<byte> contenu) => [.. Varint((ulong)numero << 3 | genre), .. contenu];
    private static byte[] Nombre(int numero, ulong valeur) => Champ(numero, 0, Varint(valeur));
    private static byte[] Decimal(int numero, float valeur) => Champ(numero, 5, BitConverter.GetBytes(valeur));
    private static byte[] Message(int numero, params byte[][] contenu) => Champ(numero, 2, [.. Varint((ulong)contenu.Sum(c => c.Length)), .. contenu.SelectMany(c => c)]);

    private static IEnumerable<byte> Varint(ulong v)
    {
        for (; v > 127; v >>= 7)
            yield return (byte)(v & 127 | 128);
        yield return (byte)v;
    }

    [Fact]
    public void Reponse_EtatDeLAntenne()
    {
        var message = Message(2004, Decimal(1011, -63.5f), Decimal(1012, 64.25f), Nombre(1023, 2), Message(1005, Nombre(5, 1), Nombre(8, 1)),
            Message(1027, Nombre(6, 2), Decimal(8, -25f), Decimal(9, 66f)));
        byte[] reponse = [0, 0, 0, (byte)(message.Length >> 8), (byte)message.Length, .. message];
        var etat = AntenneStarlink.Etat(AntenneStarlink.Contenu(reponse)!.Message(2004)!);
        Assert.Equal(new Orientation(-63.5, 64.25), etat.Vise);
        Assert.Equal(new Orientation(-25, 66), etat.Voulue);
        Assert.True(etat is { Fiable: true, Motorisee: false });
        Assert.Equal(["mât trop penché"], etat.Alertes);
    }

    [Fact]
    public void Reponse_HistoriqueDesCoupures()
    {
        // 1 449 000 000 s de GPS : le 7 décembre 2025, 19 h 59 min 42 s en temps universel.
        var c = Assert.Single(AntenneStarlink.Historique(new Protobuf(Message(1009, Nombre(1, 13), Nombre(2, 1_449_000_000_000_000_000), Nombre(3, 35_500_000_000)))));
        Assert.Equal(new DateTime(1980, 1, 6, 0, 0, 0, DateTimeKind.Utc).AddSeconds(1_449_000_000 - 18), c.Debut.ToUniversalTime());
        Assert.Equal(35.5, c.Duree.TotalSeconds);
        Assert.Equal("recherche des satellites", c.Cause);
    }

    [Fact]
    public void Reponse_AbimeeOuTropCourte()
    {
        Assert.Null(AntenneStarlink.Contenu([]));
        Assert.Null(AntenneStarlink.Contenu([0, 0, 0, 1, 0, 8]));
        Assert.Null(AntenneStarlink.Contenu([1, 0, 0, 0, 0]));
        Assert.Throws<InvalidDataException>(() => new Protobuf(new byte[] { 0x0A, 0x7F, 1 }));
        Assert.Throws<InvalidDataException>(() => new Protobuf(new byte[] { 0x08, 0xFF }));
        Assert.Throws<InvalidDataException>(() => new Protobuf(new byte[] { 0x0B }));
    }

    [Fact]
    public void Question_TelleQueLAntenneLAttend() => Assert.Equal(new byte[] { 0, 0, 0, 0, 3, 0xE2, 0x3E, 0 }, AntenneStarlink.Question(1004));

    /// <summary>Windows ne répond pas à la sortie de veille : la reprise est à refaire, sinon la nuit passerait pour une coupure.</summary>
    [Fact]
    public void Reprise_RateeSeRefait()
    {
        bool muet = true;
        var sonde = new SondeCoupures(Contexte(), _ => [], () => muet ? throw new InvalidOperationException("muet") : new Dictionary<string, ReseauActif> { ["a"] = new("Fibre", false, true) },
            (_, _) => "", (_, _) => null);
        Assert.Throws<InvalidOperationException>(() => sonde.Observer(Midi));
        Assert.Throws<InvalidOperationException>(() => sonde.Observer(Midi.AddSeconds(30)));
        muet = false;
        Assert.Empty(sonde.Observer(Midi.AddMinutes(1)));
    }

    // --- Sur ce PC ---

    [Fact]
    public void JournalDesConnexions_SeLitSurCePc()
    {
        var journal = new JournalConnexions(() => true);
        Assert.All(journal.Depuis(DateTime.Now.AddDays(-30)), p => Assert.True(Guid.TryParse(p.Carte, out _)));
        Assert.True(journal.Compter(DateTime.Now.AddDays(-30), DateTime.Now) is null or >= 0);
        _ = JournalConnexions.Actifs();
    }

    /// <summary>La journée du poste, rejouée avec ses vraies coupures et sa vraie antenne. À lire, rien n'y est vérifié.</summary>
    [EssaiReel("HYGIE_RESEAU")]
    public void Journee_RejoueeSurCePc()
    {
        using var antenne = new AntenneStarlink();
        sortie.WriteLine($"Antenne : {antenne.Lire()}");
        var notees = antenne.Coupures();
        var journal = new JournalConnexions(() => true);
        var jour = journal.Depuis(DateTime.Today);
        foreach (var (carte, reseau) in JournalConnexions.Actifs())
            sortie.WriteLine($"Réseau {carte} : {reseau}");
        var sonde = new SondeCoupures(Contexte(), d => jour.Where(p => p.Quand > d && p.Quand <= _maintenant).ToList(), JournalConnexions.Actifs,
            (debut, fin) => SondeCoupures.CauseParmi(notees, debut, fin), journal.Compter);
        long depart = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < 20; i++)
            _ = journal.Depuis(DateTime.Now);
        sortie.WriteLine($"Lecture du journal : {System.Diagnostics.Stopwatch.GetElapsedTime(depart).TotalMilliseconds / 20:N1} ms");
        _seuil = 3;
        foreach (var v in Passer(sonde, DateTime.Today.AddHours(7), DateTime.Now))
            sortie.WriteLine($"{v.Gravite} | {v.Titre} | {v.Detail}");
        _seuil = 5;
        foreach (var v in Suivre(new SondeAntenne(Contexte(), antenne.Lire), DateTime.Now, TimeSpan.FromMinutes(3)))
            sortie.WriteLine($"{v.Gravite} | {v.Titre} | {v.Detail}");
    }
}
