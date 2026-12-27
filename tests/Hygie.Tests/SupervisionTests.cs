using Hygie.Coeur.Supervision;
using Hygie.Coeur.Systeme;
using Xunit.Abstractions;

namespace Hygie.Tests;

public sealed class SupervisionTests(ITestOutputHelper sortie) : IDisposable
{
    private static readonly DateTime Midi = new(2026, 12, 15, 12, 0, 0);
    private readonly string _dossier = Directory.CreateTempSubdirectory("hygie-supervision-").FullName;
    private readonly MesuresCommunes _mesures = new();
    private int _seuil = 50;

    public void Dispose()
    {
        _mesures.Dispose();
        Directory.Delete(_dossier, recursive: true);
    }

    private Contexte Contexte(string id = "essai", params string[] dossiers) => new(_dossier, id, () => _seuil, _mesures, () => dossiers);

    private static Vu Dire(Changement c) => new(Gravite.Attention, $"{c.Nature} {c.Cle}", $"{c.Avant}>{c.Apres}");

    // --- Sonde d'état ---

    [Fact]
    public void Etat_PrendSesReperesPuisDitCeQuiChange()
    {
        var etat = new Dictionary<string, string> { ["a"] = "1", ["b"] = "1" };
        var sonde = new SondeEtat(Contexte(), () => etat, Dire);
        Assert.Empty(sonde.Observer(Midi));
        Assert.Empty(sonde.Observer(Midi));
        etat["a"] = "2";
        etat["c"] = "1";
        Assert.Equal(["Modifie a", "Apparu c"], sonde.Observer(Midi).Select(v => v.Titre));
        Assert.Empty(sonde.Observer(Midi));
    }

    [Fact]
    public void Etat_UneDisparitionSeConfirme()
    {
        var etat = new Dictionary<string, string> { ["a"] = "1", ["b"] = "1" };
        var sonde = new SondeEtat(Contexte(), () => etat, Dire);
        sonde.Observer(Midi);
        etat.Remove("b");
        Assert.Empty(sonde.Observer(Midi));
        Assert.True(sonde.ARelire);
        etat["b"] = "1";
        Assert.Empty(sonde.Observer(Midi));
        Assert.False(sonde.ARelire);
        etat.Remove("b");
        Assert.Empty(sonde.Observer(Midi));
        Assert.Equal("Disparu b", Assert.Single(sonde.Observer(Midi)).Titre);
        Assert.False(sonde.ARelire);
        Assert.Empty(sonde.Observer(Midi));
    }

    [Fact]
    public void Etat_VoitCeQuiAChangePendantQueLApplicationEtaitFermee()
    {
        var etat = new Dictionary<string, string> { ["a"] = "1" };
        new SondeEtat(Contexte(), () => etat, Dire).Observer(Midi);
        etat["a"] = "2";
        var rouverte = new SondeEtat(Contexte(), () => etat, Dire);
        Assert.EndsWith(SondeEtat.Fermee, Assert.Single(rouverte.Observer(Midi.AddDays(1))).Detail);
        etat["a"] = "3";
        Assert.DoesNotContain(SondeEtat.Fermee, Assert.Single(rouverte.Observer(Midi.AddDays(1))).Detail);
    }

    [Fact]
    public void Etat_UneSourceSoudainVideEstEnPanne()
    {
        var etat = new Dictionary<string, string> { ["a"] = "1", ["b"] = "1" };
        var sonde = new SondeEtat(Contexte(), () => etat, Dire);
        sonde.Observer(Midi);
        etat.Clear();
        Assert.Empty(sonde.Observer(Midi));
        Assert.Empty(sonde.Observer(Midi));
    }

    [Fact]
    public void Etat_DitAuDepartCeQuiEstDejaCoupe()
    {
        var sonde = new SondeEtat(Contexte(), () => new Dictionary<string, string> { ["pare-feu"] = "coupé", ["antivirus"] = "actif" }, Dire,
            (cle, valeur) => valeur == "coupé" ? new(Gravite.Attention, cle) : null);
        Assert.Equal("pare-feu", Assert.Single(sonde.Observer(Midi)).Titre);
        Assert.Empty(sonde.Observer(Midi));
    }

    [Fact]
    public void Etat_UnFichierAbimeRedevientUnPremierPassage()
    {
        File.WriteAllText(Path.Combine(_dossier, "essai.json"), "{ cassé");
        Assert.Empty(new SondeEtat(Contexte(), () => new Dictionary<string, string> { ["a"] = "1" }, Dire).Observer(Midi));
    }

    // --- Nouveauté, dépassement, quota ---

    [Fact]
    public void Nouveaute_NeDitQuUneFois()
    {
        var presents = new List<string> { "a" };
        IEnumerable<(string, Vu)> Lire() => presents.Select(p => (p, new Vu(Gravite.Information, p)));
        var sonde = new SondeNouveaute(Contexte(), Lire);
        Assert.Empty(sonde.Observer(Midi));
        var apres = Midi + SondeNouveaute.Apprentissage;
        presents.Add("b");
        Assert.Equal("b", Assert.Single(sonde.Observer(apres)).Titre);
        Assert.Empty(sonde.Observer(apres));
        Assert.Empty(new SondeNouveaute(Contexte(), Lire).Observer(apres));
    }

    [Fact]
    public void Nouveaute_ApprendEnSilenceSaufCeQuiEstSuspect()
    {
        var presents = new List<(string, Vu)>();
        var sonde = new SondeNouveaute(Contexte(), () => presents);
        sonde.Observer(Midi);
        presents.Add(("habitué", new Vu(Gravite.Information, "habitué")));
        presents.Add(("douteux", new Vu(Gravite.Attention, "douteux")));
        Assert.Equal("douteux", Assert.Single(sonde.Observer(Midi.AddHours(1))).Titre);
        // Appris pendant ces jours-là : il ne ressort pas ensuite.
        Assert.Empty(sonde.Observer(Midi.AddDays(5)));
    }

    [Fact]
    public void Etat_UneMiseAJourDeVersionNEstPasUnChangement()
    {
        Assert.Equal("GoogleUpdaterTaskUser", Releves.SansVersion("GoogleUpdaterTaskUser160.0.8193.0{D7276774-978C-4CA3-BB11-0123456789AB}"));
        Assert.Equal("Exemple 2", Releves.SansVersion("Exemple 2"));
        var etat = new Dictionary<string, string> { ["Discord"] = @"C:\D\app-1.0.9\Discord.exe" };
        var sonde = new SondeEtat(Contexte(), () => etat, Dire, memeValeur: Releves.AVersionPres);
        sonde.Observer(Midi);
        etat["Discord"] = @"C:\D\app-1.0.10\Discord.exe";
        Assert.Empty(sonde.Observer(Midi));
        etat["Discord"] = @"C:\Temp\autre.exe";
        Assert.Single(sonde.Observer(Midi));
    }

    [Fact]
    public void Depassement_AttendLaDureePuisSeTait()
    {
        double part = 80;
        var sonde = new SondeDepassement(Contexte(), TimeSpan.FromMinutes(2), () => new Dictionary<string, double> { ["x"] = part }, (n, v) => new(Gravite.Attention, $"{n} {v:N0}"));
        int dits = 0;
        for (int i = 0; i <= 3; i++)
            dits += sonde.Observer(Midi.AddSeconds(30 * i)).Count();
        Assert.Equal(0, dits);
        Assert.Equal("x 80", Assert.Single(sonde.Observer(Midi.AddSeconds(120))).Titre);
        Assert.Empty(sonde.Observer(Midi.AddSeconds(150)));
    }

    [Fact]
    public void Depassement_UneRetombeeOuUneVeilleRemetLeCompteAZero()
    {
        double part = 80;
        var sonde = new SondeDepassement(Contexte(), TimeSpan.FromMinutes(1), () => new Dictionary<string, double> { ["x"] = part }, (n, _) => new(Gravite.Attention, n));
        sonde.Observer(Midi);
        part = 10;
        sonde.Observer(Midi.AddSeconds(30));
        part = 80;
        Assert.Empty(sonde.Observer(Midi.AddSeconds(60)));
        // Dix heures de veille : le PC n'a pas travaillé dix heures.
        Assert.Empty(sonde.Observer(Midi.AddHours(10)));
    }

    [Fact]
    public void Depassement_LeSeuilChangeSansRelancer()
    {
        var sonde = new SondeDepassement(Contexte(), TimeSpan.Zero, () => new Dictionary<string, double> { ["x"] = 40 }, (n, _) => new(Gravite.Attention, n));
        Assert.Empty(sonde.Observer(Midi));
        _seuil = 30;
        Assert.Single(sonde.Observer(Midi.AddMinutes(5)));
    }

    [Fact]
    public void Quota_AdditionneSurUneHeureEtOublieLeReste()
    {
        _seuil = 10;
        const long Go = 1L << 30;
        long ecrit = 500 * Go;
        var sonde = new SondeQuota(Contexte(), () => new Dictionary<(string, string), long> { [("x", "1")] = ecrit }, (n, o) => new(Gravite.Attention, $"{n} {o / Go}"));
        Assert.Empty(sonde.Observer(Midi));
        ecrit += 6 * Go;
        Assert.Empty(sonde.Observer(Midi.AddMinutes(10)));
        ecrit += 3 * Go;
        Assert.Empty(sonde.Observer(Midi.AddMinutes(75)));  // les six premiers sont sortis de l'heure
        ecrit += 8 * Go;
        Assert.Equal("x 11", Assert.Single(sonde.Observer(Midi.AddMinutes(90))).Titre);
    }

    // --- Sondes particulières ---

    [Fact]
    public void ChuteDePlace_DitLaPerteUneFois()
    {
        _seuil = 10;
        long libre = 100L << 30;
        var sonde = new SondeChuteDePlace(Contexte(), () => new Dictionary<string, long> { ["C:"] = libre });
        Assert.Empty(sonde.Observer(Midi));
        libre -= 12L << 30;
        Assert.StartsWith("C: a perdu", Assert.Single(sonde.Observer(Midi.AddMinutes(5))).Titre);
        Assert.Empty(sonde.Observer(Midi.AddMinutes(10)));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void Fuite_SeulementSiLaMemoireNeRedescendJamais(bool monte, int attendus)
    {
        _seuil = 100;
        long memoire = 1L << 30;
        var sonde = new SondeFuite(Contexte(), () => [new ProcessusVu(1, "x", TimeSpan.Zero, memoire, memoire, 0, 1)]);
        int dits = 0;
        for (int heure = 0; heure < 8; heure++)
        {
            // Un programme qui travaille monte autant, puis rend tout.
            dits += sonde.Observer(Midi.AddHours(heure)).Count();
            memoire += 200L << 20;
            sonde.Observer(Midi.AddHours(heure).AddMinutes(20));
            if (!monte)
                memoire = 1L << 30;
            sonde.Observer(Midi.AddHours(heure).AddMinutes(40));
        }
        Assert.Equal(attendus, dits);
    }

    [Fact]
    public void Appareils_DistingueLeNouveauDeLHabitue()
    {
        var presents = new Dictionary<string, string> { ["clavier"] = "Clavier" };
        var sonde = new SondeAppareils(Contexte(), () => presents);
        Assert.Empty(sonde.Observer(Midi));
        presents["cle"] = "Clé USB";
        Assert.Equal(Gravite.Attention, Assert.Single(sonde.Observer(Midi)).Gravite);
        presents.Remove("cle");
        Assert.Equal("Clé USB débranché", Assert.Single(sonde.Observer(Midi)).Titre);
        presents["cle"] = "Clé USB";
        Assert.Equal(Gravite.Information, Assert.Single(sonde.Observer(Midi)).Gravite);
    }

    [Fact]
    public void Usage_FaitUnBilanParJour()
    {
        var sonde = new SondeUsage(Contexte(), TimeSpan.FromMinutes(1), () => "Éditeur");
        for (int i = 0; i < 90; i++)
            Assert.Empty(sonde.Observer(Midi.AddMinutes(i)));
        var bilan = Assert.Single(new SondeUsage(Contexte(), TimeSpan.FromMinutes(1), () => null).Observer(Midi.AddDays(1)));
        Assert.Equal("Temps d'écran du 15/12 : 1 h 30", bilan.Titre);
        Assert.Contains("Éditeur 1 h 30", bilan.Detail);
    }

    // --- Dossiers ---

    private static async Task<List<Vu>> Attendre(Sonde sonde, DateTime? quand = null)
    {
        var vus = new List<Vu>();
        for (int i = 0; i < 200 && vus.Count == 0; i++)
        {
            await Task.Delay(100);
            vus.AddRange(sonde.Observer(quand ?? DateTime.Now));
        }
        return vus;
    }

    [Fact]
    public async Task DossiersChoisis_VoitUnFichierCree()
    {
        var surveille = Directory.CreateDirectory(Path.Combine(_dossier, "surveille")).FullName;
        using var sonde = new SondeDossiersChoisis(Contexte("dossiers", surveille));
        Assert.Empty(sonde.Observer(Midi));
        File.WriteAllText(Path.Combine(surveille, "note.txt"), "bonjour");
        var vu = Assert.Single(await Attendre(sonde));
        Assert.Equal("note.txt créé", vu.Titre);
    }

    [Fact]
    public async Task DossiersChoisis_SeTaitPendantUnePageDiscrete()
    {
        var surveille = Directory.CreateDirectory(Path.Combine(_dossier, "surveille")).FullName;
        using var sonde = new SondeDossiersChoisis(Contexte("dossiers", surveille));
        sonde.Observer(Midi);
        using (Suivi.Taire())
        {
            File.WriteAllText(Path.Combine(surveille, "secret.txt"), "x");
            await Task.Delay(2000);
        }
        Assert.Empty(sonde.Observer(DateTime.Now));
    }

    [Fact]
    public async Task Rafale_AlerteAuDelaDuSeuil()
    {
        _seuil = 20;
        var surveille = Directory.CreateDirectory(Path.Combine(_dossier, "docs")).FullName;
        for (int i = 0; i < 40; i++)
            File.WriteAllText(Path.Combine(surveille, $"{i}.txt"), "x");
        using var sonde = new SondeRafale(Contexte(), [surveille]);
        Assert.Empty(sonde.Observer(Midi));
        for (int i = 0; i < 40; i++)
            File.Move(Path.Combine(surveille, $"{i}.txt"), Path.Combine(surveille, $"{i}.chiffre"));
        // Dans la même minute : tant que le seuil n'est pas atteint, la sonde garde ce qu'elle a compté.
        Assert.Equal(Gravite.Alerte, Assert.Single(await Attendre(sonde, Midi.AddSeconds(30))).Gravite);
    }

    [Fact]
    public async Task Telechargements_AttendLeFichierComplet()
    {
        var dossier = Directory.CreateDirectory(Path.Combine(_dossier, "dl")).FullName;
        using var sonde = new SondeTelechargements(() => dossier);
        sonde.Observer(Midi);
        var partiel = Path.Combine(dossier, "jeu.exe.crdownload");
        File.WriteAllText(partiel, "contenu");
        await Task.Delay(300);
        Assert.Empty(sonde.Observer(Midi));
        Assert.Empty(sonde.Observer(Midi));
        File.Move(partiel, Path.Combine(dossier, "jeu.exe"));
        var vu = Assert.Single(await Attendre(sonde));
        Assert.Equal("Programme téléchargé : jeu.exe", vu.Titre);
    }

    // --- Descriptions ---

    [Fact]
    public void Capteur_PremiereFoisPuisFin()
    {
        long debut = Midi.ToFileTime(), fin = Midi.AddMinutes(12).ToFileTime();
        const string Cle = @"le micro | C:\Programmes\Appel.exe";
        var premier = CatalogueSupervision.Capteur(new(NatureChangement.Apparu, Cle, "", $@"{debut} | 0 | C:\Programmes\Appel.exe"));
        Assert.Equal((Gravite.Attention, "Appel utilise le micro pour la première fois", "En cours."), (premier!.Gravite, premier.Titre, premier.Detail));
        var termine = CatalogueSupervision.Capteur(new(NatureChangement.Modifie, Cle, $@"{debut} | 0 | C:\Programmes\Appel.exe", $@"{debut} | {fin} | C:\Programmes\Appel.exe"));
        Assert.Equal((Gravite.Information, "Pendant 12 min."), (termine!.Gravite, termine.Detail));
    }

    [Fact]
    public void MiseAJour_UneApplicationOuverteNEstPasUnePanne()
    {
        Assert.Null(CatalogueSupervision.DecrireMiseAJour("Définitions (KB2267602)", null));
        var reportee = CatalogueSupervision.DecrireMiseAJour("9NMPJ99VJBWV-Microsoft.YourPhone", unchecked((int)0x80073D02))!;
        Assert.Equal((Gravite.Information, "Mise à jour remise à plus tard : Microsoft.YourPhone"), (reportee.Gravite, reportee.Titre));
        Assert.Equal(Gravite.Attention, CatalogueSupervision.DecrireMiseAJour("Pilote", unchecked((int)0x80246007))!.Gravite);
    }

    [Fact]
    public void Lancement_UneMiseAJourNEstPasUnInconnu()
    {
        Assert.Equal(CatalogueSupervision.Lancements.Cle(@"C:\A\app-1.0.9\x.exe"), CatalogueSupervision.Lancements.Cle(@"C:\A\app-1.0.10\x.exe"));
        Assert.Equal(Gravite.Attention, CatalogueSupervision.Lancements.Decrire("x", Path.Combine(Path.GetTempPath(), "x.exe")).Gravite);
        Assert.Equal(Gravite.Information, CatalogueSupervision.Lancements.Decrire("x", @"C:\Program Files\X\x.exe").Gravite);
    }

    [Theory]
    [InlineData("192.168.1.10", false)]
    [InlineData("172.20.0.1", false)]
    [InlineData("127.0.0.1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("::ffff:10.0.0.1", false)]
    [InlineData("203.0.113.5", true)]
    [InlineData("2001:db8::1", true)]
    public void SurInternet_EcarteLaMaison(string adresse, bool attendu) => Assert.Equal(attendu, TableConnexions.SurInternet(System.Net.IPAddress.Parse(adresse)));

    [Theory]
    [InlineData(@"USB\VID_046D&PID_C077\5&1", true)]
    [InlineData(@"USB\VID_046D&PID_C077&MI_01\5&1", false)]
    [InlineData(@"USB\ROOT_HUB30\4&1", false)]
    [InlineData(@"DISPLAY\GSM5B55\5&1", true)]
    [InlineData(@"PCI\VEN_1002\1", false)]
    public void Appareil_UneLigneParAppareilPhysique(string id, bool attendu) => Assert.Equal(attendu, Releves.Interessant(id));

    // --- Journal ---

    [Fact]
    public void Journal_LitDuPlusRecentEtSauteUneLigneAbimee()
    {
        var journal = new JournalSupervision(_dossier);
        journal.Ajouter([new(Midi.AddMonths(-1), "a", Gravite.Information, "vieux"), new(Midi, "a", Gravite.Alerte, "récent", "détail", @"C:\x")]);
        File.AppendAllText(Directory.GetFiles(_dossier, "journal-202612.jsonl").Single(), "{\"Date\":\n");
        Assert.Equal(["récent", "vieux"], journal.Lire(Midi.AddMonths(-2)).Select(e => e.Titre));
        Assert.Equal("récent", Assert.Single(journal.Lire(Midi.AddDays(-1))).Titre);
        journal.Oublier(Midi.AddDays(-1));
        Assert.Single(Directory.GetFiles(_dossier, "journal-*.jsonl"));
        journal.Effacer();
        Assert.Empty(journal.Lire(DateTime.MinValue));
    }

    [Fact]
    public void Journal_NeGardePasLeNomDUnFichierBroye()
    {
        var journal = new JournalSupervision(_dossier);
        journal.Ajouter([
            new(Midi, "t", Gravite.Information, "Téléchargé : a", "", @"C:\D\a.txt"),
            new(Midi, "t", Gravite.Information, "Cité", @"Avant : C:\D\a.txt."),
            new(Midi, "t", Gravite.Information, "Dedans", "", @"C:\Secret\b.txt"),
            new(Midi, "t", Gravite.Information, "Autre", "", @"C:\D\ab.txt")]);
        journal.Retirer([@"C:\D\a.txt", @"C:\Secret"]);
        Assert.Equal("Autre", Assert.Single(journal.Lire(DateTime.MinValue)).Titre);
    }

    // --- Superviseur et réglages ---

    [Fact]
    public void Superviseur_ResumeUnChangementEnMasse()
    {
        var etat = Enumerable.Range(0, 30).ToDictionary(i => $"service {i}", _ => "avant");
        var journal = new JournalSupervision(_dossier);
        using var superviseur = new Superviseur([new("a", "", "Services", "", TimeSpan.FromMinutes(1), c => new SondeEtat(c, () => etat, Dire))], journal);
        superviseur.Appliquer(new Preferences());
        superviseur.Passer(Midi);
        etat = etat.ToDictionary(e => e.Key, _ => "après");
        superviseur.Passer(Midi.AddMinutes(2));
        Assert.Equal("Services : 30 changements d'un coup", Assert.Single(journal.Lire(DateTime.MinValue)).Titre);
    }

    [Fact]
    public void Superviseur_ContinueQuandLHorlogeRecule()
    {
        int passages = 0;
        using var superviseur = new Superviseur([Essai("a", () => { passages++; return []; })], new JournalSupervision(_dossier));
        superviseur.Appliquer(new Preferences());
        superviseur.Passer(Midi);
        Assert.Equal(1, passages);
        superviseur.Passer(Midi.AddSeconds(5));
        Assert.Equal(1, passages);
        superviseur.Passer(Midi.AddHours(-1));
        Assert.Equal(2, passages);
    }

    [Fact]
    public void Superviseur_TaitLesDossiersProteges()
    {
        var journal = new JournalSupervision(_dossier);
        var dits = new System.Collections.Concurrent.ConcurrentQueue<string>();
        using var superviseur = new Superviseur([Essai("a", () =>
            [
                new(Gravite.Attention, "Programme", "", @"C:\Secret\outil.exe"),
                new(Gravite.Attention, "Commande", "\"C:\\secret\\outil.exe\" --fond"),
                new(Gravite.Attention, "Autre", "", @"C:\Public\outil.exe"),
            ])], journal, () => [@"C:\Secret"]);
        superviseur.Prevenir += (_, e) => { foreach (var x in e) dits.Enqueue(x.Titre); };
        superviseur.Appliquer(new Preferences());
        superviseur.Demarrer();
        Assert.True(SpinWait.SpinUntil(() => !dits.IsEmpty, TimeSpan.FromSeconds(20)));
        Assert.Equal("Autre", Assert.Single(dits));
        Assert.Equal("Autre", Assert.Single(journal.Lire(DateTime.MinValue)).Titre);
    }

    private sealed class SondeEssai(Func<IEnumerable<Vu>> observer, Action? fin = null) : Sonde
    {
        public override IEnumerable<Vu> Observer(DateTime maintenant) => observer();
        public override void Dispose() => fin?.Invoke();
    }

    private static Veilleur Essai(string id, Func<IEnumerable<Vu>> observer, Action? fin = null) =>
        new(id, "", id, "", TimeSpan.FromMinutes(1), _ => new SondeEssai(observer, fin)) { NotifieDOrigine = true };

    [Fact]
    public void Superviseur_UnVeilleurEnPanneNArretePasLesAutres()
    {
        int passages = 0;
        using var superviseur = new Superviseur([
            Essai("casse", () => { passages++; throw new InvalidOperationException("cassé"); }),
            Essai("bon", () => [new(Gravite.Alerte, "vu")])], new JournalSupervision(_dossier));
        var notes = new List<string>();
        superviseur.Prevenir += (v, e) => notes.Add($"{v.Id} {e.Count}");
        superviseur.Appliquer(new Preferences { JoursSupervision = 36500 });
        superviseur.Passer(Midi);
        superviseur.Passer(Midi.AddSeconds(5));
        Assert.Equal("cassé", superviseur.Etat("casse")!.Panne);
        Assert.Null(superviseur.Etat("bon")!.Panne);
        Assert.Equal(["bon 1"], notes);
        // En panne, il attend deux minutes au lieu d'une.
        superviseur.Passer(Midi.AddSeconds(70));
        Assert.Equal(1, passages);
        superviseur.Passer(Midi.AddSeconds(130));
        Assert.Equal(2, passages);
    }

    [Fact]
    public void Superviseur_UneInformationNeNotifieJamais()
    {
        using var superviseur = new Superviseur([Essai("a", () => [new(Gravite.Information, "vu")])], new JournalSupervision(_dossier));
        bool prevenu = false, arrive = false;
        superviseur.Prevenir += (_, _) => prevenu = true;
        superviseur.Arrivee += () => arrive = true;
        superviseur.Appliquer(new Preferences());
        superviseur.Passer(DateTime.Now);
        Assert.True(arrive);
        Assert.False(prevenu);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-30)]
    public void Superviseur_BorneJoursSupervisionAvantDePurger(int jours)
    {
        var journal = new JournalSupervision(_dossier);
        journal.Ajouter([new Evenement(Midi.AddHours(-2), "a", Gravite.Information, "récent", "")]);
        using var superviseur = new Superviseur([], journal);
        superviseur.Appliquer(new Preferences { JoursSupervision = jours });
        superviseur.Passer(Midi);
        Assert.Single(journal.Lire(Midi.AddDays(-1)));
    }

    [Fact]
    public void Superviseur_CouperUnVeilleurEffaceSesReperes_PasLaPause()
    {
        bool fini = false;
        var etat = new Dictionary<string, string> { ["a"] = "1" };
        var v = new Veilleur("etat", "", "", "", TimeSpan.FromMinutes(1), c => new SondeEtat(c, () => etat, Dire));
        using var superviseur = new Superviseur([v, Essai("b", () => [], () => fini = true)], new JournalSupervision(_dossier));
        var preferences = new Preferences();
        superviseur.Appliquer(preferences);
        superviseur.Passer(Midi);
        var repere = Path.Combine(_dossier, "reperes", "etat.json");
        Assert.True(File.Exists(repere));
        superviseur.Appliquer(new Preferences { SupervisionActive = false });
        superviseur.Passer(Midi.AddMinutes(1));
        Assert.True(fini);
        Assert.True(File.Exists(repere));
        Assert.Null(superviseur.Etat("etat"));
        superviseur.Appliquer(preferences);
        superviseur.Passer(Midi.AddMinutes(2));
        v.Regler(preferences, v.DOrigine with { Actif = false });
        superviseur.Passer(Midi.AddMinutes(3));
        Assert.False(File.Exists(repere));
    }

    [Fact]
    public void Reglage_NeGardeQueLesEcarts_EtSuitLAncienneAlerteDeDisque()
    {
        var p = new Preferences { SeuilDisque = 15, AlerteDisque = false };
        var place = CatalogueSupervision.Tous.Single(v => v.Id == "place");
        Assert.Equal(new(true, false, 15), place.Reglage(p));
        place.Regler(p, new(true, true, 5));
        Assert.True(p.AlerteDisque);
        Assert.Equal(5, p.SeuilDisque);
        var v = CatalogueSupervision.Tous.Single(v => v.Id == "processeur");
        v.Regler(p, v.DOrigine with { Seuil = 75 });
        Assert.Equal(75, v.Reglage(p).Seuil);
        v.Regler(p, v.DOrigine);
        Assert.False(p.Veilleurs.ContainsKey("processeur"));
    }

    [Fact]
    public void Retenue_SeptiemeRenvoieALaPagePuisSilence()
    {
        var retenue = new Retenue();
        for (int i = 0; i < 6; i++)
            Assert.True(retenue.Demander(Midi));
        Assert.Null(retenue.Demander(Midi));
        Assert.False(retenue.Demander(Midi));
        Assert.True(retenue.Demander(Midi.AddHours(2)));
    }

    // --- Sur ce PC ---

    [Fact]
    public void Catalogue_IdentifiantsUniquesEtSeuilsProposes()
    {
        Assert.Equal(CatalogueSupervision.Tous.Count, CatalogueSupervision.Tous.Select(v => v.Id).Distinct().Count());
        Assert.All(CatalogueSupervision.Tous.Where(v => v.Seuils.Count > 0), v =>
        {
            Assert.Contains(v.SeuilDOrigine, v.Seuils);
            Assert.NotEmpty(v.Unite);
        });
    }

    [Fact]
    public void TableProcessus_VoitCeProcessusSansException()
    {
        var moi = TableProcessus.Lire().Single(p => p.Id == Environment.ProcessId);
        Assert.Equal(System.Diagnostics.Process.GetCurrentProcess().ProcessName, moi.Nom);
        Assert.True(moi.MemoireTravail > 0 && moi.Cpu > TimeSpan.Zero);
    }

    /// <summary>Chaque veilleur passe deux fois sur le vrai Windows, en lecture : aucun ne doit échouer.</summary>
    [Fact]
    public void Catalogue_ToutPasseSurCePc()
    {
        using var superviseur = new Superviseur(CatalogueSupervision.Tous, new JournalSupervision(_dossier));
        superviseur.Appliquer(new Preferences { Veilleurs = { ["usage"] = new(true, false) } });
        superviseur.Passer(DateTime.Now.AddHours(1));
        superviseur.Passer(DateTime.Now.AddHours(2));
        superviseur.Passer(DateTime.Now.AddHours(4));
        var etats = CatalogueSupervision.Tous.Where(v => !v.NecessiteAdmin).Select(v => (v.Id, Etat: superviseur.Etat(v.Id))).ToList();
        foreach (var (id, etat) in etats.OrderByDescending(e => e.Etat?.DureeMs))
            sortie.WriteLine($"{id,-18} {etat?.DureeMs,8:N1} ms  {etat?.Panne}");
        // Une machine sans carte graphique mesurable ou sans Defender n'est pas une erreur du programme.
        Assert.All(etats.Where(e => e.Id is not ("graphique" or "defender")), e => Assert.True(e.Etat is { Panne: null }, $"{e.Id} : {e.Etat?.Panne ?? "jamais passé"}"));
    }
}
