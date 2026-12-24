using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Suggestions;
using Hygie.Coeur.Supervision;
using Hygie.Coeur.Surveillance;

namespace Hygie.Tests;

/// <summary>Historique de la connexion, ce qui a grossi, bilan de la semaine.</summary>
public sealed class BilansTests : IDisposable
{
    private static readonly DateTime Midi = new(2026, 12, 16, 12, 0, 0), Lundi = new(2026, 12, 14);
    private const string Cable = "cable", Wifi = "wifi";
    private const long Go = 1L << 30;
    private readonly string _dossier = Directory.CreateTempSubdirectory("hygie-bilans-").FullName;
    private readonly MesuresCommunes _mesures = new();

    public void Dispose()
    {
        _mesures.Dispose();
        Directory.Delete(_dossier, recursive: true);
    }

    private static PassageReseau Perdu(DateTime quand, bool reliee = true, string carte = Cable) => new(quand, carte, true, false, reliee);
    private static PassageReseau Revenu(DateTime quand, string carte = Cable) => new(quand, carte, false, true, true);

    private static List<CoupurePassee> Reconstituer(params PassageReseau[] passages) => HistoriqueConnexion.Reconstituer(passages, c => c);

    // --- Connexion ---

    /// <summary>Sur le vrai journal, 88 nuits de l'automne 2025 passaient pour des pannes de dix heures.</summary>
    [Fact]
    public void UneNuitEteinteNEstPasUnePanne() =>
        Assert.Empty(Reconstituer(Revenu(Midi), Perdu(Midi.AddHours(11), reliee: false), Revenu(Midi.AddHours(22))));

    [Fact]
    public void UnePanneSEcritAvecSonRelais()
    {
        var c = Assert.Single(Reconstituer(Revenu(Midi), Perdu(Midi.AddMinutes(5)), Revenu(Midi.AddMinutes(6), Wifi), Revenu(Midi.AddMinutes(8))));
        Assert.Equal((Midi.AddMinutes(5), TimeSpan.FromMinutes(3), Cable, Wifi), (c.Debut, c.Duree, c.Nom, c.Relais));
    }

    [Fact]
    public void PcEteintPendantLaPanne_ElleSArreteACeQuiEstSur()
    {
        var c = Assert.Single(Reconstituer(Perdu(Midi), new(Midi.AddMinutes(20), Cable, false, false, false), Revenu(Midi.AddHours(9))));
        Assert.Equal(TimeSpan.FromMinutes(20), c.Duree);
        // Une box qu'on redémarre coupe aussi le câble : là, la panne continue.
        Assert.Equal(TimeSpan.FromMinutes(8), Assert.Single(Reconstituer(Perdu(Midi), new(Midi.AddMinutes(5), Cable, false, false, false), Revenu(Midi.AddMinutes(8)))).Duree);
    }

    [Fact]
    public void ArretBrutal_NiPanneNiRelaisFantome()
    {
        // Le courant coupé en pleine panne : Windows n'a rien noté avant de revenir, le lendemain.
        Assert.Empty(Reconstituer(Perdu(Midi), Revenu(Midi.AddHours(20))));
        // Le Wi-Fi servait avant l'arrêt brutal ; au retour, seul le câble est là. Le Wi-Fi n'a rien relayé.
        var c = Assert.Single(Reconstituer(Revenu(Midi, Wifi), Revenu(Midi.AddMinutes(1)), Revenu(Midi.AddDays(1)), Perdu(Midi.AddDays(1).AddHours(1)), Revenu(Midi.AddDays(1).AddHours(1).AddMinutes(1))));
        Assert.Equal("", c.Relais);
    }

    [Fact]
    public void RelireLeJournalNeDoublePasEtGardeLaCause()
    {
        var vue = new CoupurePassee(Midi, Midi.AddSeconds(40), "STARLINK", "obstacle devant l'antenne", "« Téléphone »");
        var relue = new CoupurePassee(Midi.AddMilliseconds(3), Midi.AddSeconds(40), "Ethernet", Relais: "Wi-Fi");
        var autre = new CoupurePassee(Midi.AddMinutes(3), Midi.AddMinutes(4), "Ethernet");
        var ancienne = new CoupurePassee(Midi.AddYears(-3), Midi.AddYears(-3).AddMinutes(1), "Ethernet");
        Assert.Equal([vue, autre], HistoriqueConnexion.Fusionner([ancienne, vue], [relue, autre], Midi.AddYears(-2)));
        Assert.Equal([vue, autre], HistoriqueConnexion.Fusionner([relue, autre], [vue], Midi.AddYears(-2)));
    }

    [Fact]
    public void LHistoriqueSurvitAuJournalDeWindows()
    {
        var ancien = HistoriqueConnexion.Fichier;
        HistoriqueConnexion.Fichier = Path.Combine(_dossier, "connexion.jsonl");
        try
        {
            var hier = DateTime.Now.AddDays(-1);
            Assert.Single(HistoriqueConnexion.Completer([Perdu(hier), Revenu(hier.AddMinutes(1))]));
            File.AppendAllText(HistoriqueConnexion.Fichier, "{ligne abîmée\n");
            HistoriqueConnexion.Noter(new(hier.AddHours(1), hier.AddHours(1).AddSeconds(9), "STARLINK", "pas de satellite"));
            Assert.Equal(2, HistoriqueConnexion.Completer([]).Count);
            Assert.Equal("pas de satellite", HistoriqueConnexion.Lire()[1].Cause);
        }
        finally { HistoriqueConnexion.Fichier = ancien; }
    }

    [Fact]
    public void ReleveADonnerAuFournisseur()
    {
        CoupurePassee[] coupures = [new(Midi, Midi.AddSeconds(169), "STARLINK", "obstacle"), new(Midi.AddHours(1), Midi.AddHours(1).AddSeconds(12), "STARLINK")];
        var texte = HistoriqueConnexion.Releve(coupures, Midi.AddDays(-6), Midi);
        Assert.Contains("2 coupures, 3 min 01 au total. La plus longue : 2 min 49, le 16/12/2026 à 12:00.", texte);
        Assert.Contains("Causes données par l'antenne : obstacle (1).", texte);
        Assert.Contains("16/12/2026 12:00:00 à 12:02:49, 2 min 49, obstacle", texte);
        // Le nom du réseau peut être celui de quelqu'un : il n'a rien à faire dans un texte qui part ailleurs.
        Assert.DoesNotContain("STARLINK", texte);
        Assert.Contains("Aucune.", HistoriqueConnexion.Releve([], Midi, Midi));
    }

    [Fact]
    public void TranchesVidesComprises()
    {
        var tranches = HistoriqueConnexion.Trancher([new(Midi, Midi.AddMinutes(2), "x"), new(Midi.AddHours(1), Midi.AddHours(1).AddMinutes(1), "x")], [Midi.Date.AddDays(-1), Midi.Date]);
        Assert.Equal([(0, TimeSpan.Zero), (2, TimeSpan.FromMinutes(3))], tranches.Select(t => (t.Nombre, t.Duree)));
    }

    // --- Ce qui a grossi ---

    private static Releve Releve(DateTime quand, bool admin, params (string Dossier, long Taille)[] tailles) => new(quand, tailles.ToDictionary(t => t.Dossier, t => t.Taille), admin);

    [Fact]
    public void Ecarts_DansLesDeuxSens_SansPrendreUnRefusPourUneDisparition()
    {
        var avant = Releve(Midi, false, (@"C:\a", 2 * Go), (@"C:\b", 5 * Go), (@"C:\parti", 3 * Go), (@"C:\refuse", 8 * Go), (@"C:\stable", Go));
        var ecarts = RelevesEspace.Ecarts(avant, new Dictionary<string, long> { [@"C:\A"] = 9 * Go, [@"C:\b"] = Go, [@"C:\refuse"] = -1, [@"C:\stable"] = Go, [@"C:\neuf"] = 2 * Go }, Go);
        Assert.Equal([7 * Go, -4 * Go, -3 * Go, 2 * Go], ecarts.Select(e => e.Gain));
    }

    /// <summary>Relevé du 15/12/2026 pris en administrateur : sans ces droits, WindowsApps semblait avoir disparu le lendemain.</summary>
    [Fact]
    public void UnReleveDAdministrateurSeReconnaitMemeAncien()
    {
        Assert.True(new Releve(Midi, new() { [@"C:\Program Files\WindowsApps"] = Go }).Eleve);
        Assert.False(new Releve(Midi, new() { [@"C:\Users\moi\AppData\Local\Microsoft\WindowsApps"] = Go }).Eleve);
        Assert.False(Releve(Midi, false, (@"C:\Program Files\WindowsApps", -1)).Eleve);
    }

    [Fact]
    public void UnReleveParJour_PuisUnParSemaine()
    {
        IReadOnlyList<Releve> releves = [];
        for (int jour = 0; jour < 90; jour++)
            for (int fois = 0; fois < 3; fois++)
                releves = RelevesEspace.Ajouter(releves, new(Midi.AddDays(jour).AddHours(fois), []));
        var fin = releves[^1].Date;
        Assert.InRange(releves.Count(r => fin - r.Date <= RelevesEspace.EnDetail), 13, 15);
        Assert.InRange(releves.Count(r => fin - r.Date > RelevesEspace.EnDetail), 6, 8);
        // Celui d'il y a une heure suffit ; celui d'hier, ou pris avec d'autres droits, non.
        Assert.True(RelevesEspace.DejaPris([new(fin.AddHours(-1), [], true)], fin, true));
        Assert.False(RelevesEspace.DejaPris([new(fin.AddHours(-21), [], true), new(fin.AddHours(-1), [], false)], fin, true));
        Assert.True(fin - releves[0].Date <= RelevesEspace.Conservation && fin - releves[0].Date > TimeSpan.FromDays(50));
    }

    [Fact]
    public void Gonflement_PeseACoteEtNeSeRepetePas()
    {
        long taille = 25 * Go;
        int pesees = 0;
        IReadOnlyList<Releve> avant = [Releve(Midi.AddDays(-20), false, (@"C:\Cache", 0)), Releve(Midi.AddDays(-7), false, (@"C:\Cache", 10 * Go))];
        using var sonde = new SondeGonflement(new Contexte(_dossier, "gonflement", () => 10, _mesures, () => []), _ =>
        {
            pesees++;
            return (avant, new Dictionary<string, long> { [@"C:\Cache"] = taille });
        });
        List<Vu> Attendre(DateTime quand)
        {
            Assert.Empty(sonde.Observer(quand));
            for (int i = 0; i < 1000; i++, Thread.Sleep(20))
                if (sonde.Observer(quand.AddMinutes(1)).ToList() is { Count: > 0 } vus)
                    return vus;
                else if (!sonde.ARelire)
                    return [];
            throw new TimeoutException();
        }

        // Le démarrage du PC d'abord.
        Assert.Empty(sonde.Observer(Midi));
        Assert.Equal(0, pesees);
        var vu = Assert.Single(Attendre(Midi.AddMinutes(11)));
        Assert.Equal("Cache a pris 15 Go depuis le 09/12", vu.Titre);
        Assert.Equal(@"C:\Cache", vu.Chemin);
        Assert.Empty(sonde.Observer(Midi.AddHours(5)));
        Assert.Equal(1, pesees);
        Assert.Empty(Attendre(Midi.AddHours(21)));
        taille = 40 * Go;
        Assert.Single(Attendre(Midi.AddHours(43)));
    }

    // --- Bilan de la semaine ---

    private static Evenement E(string veilleur, Gravite gravite, string titre, double heures = 30) => new(Lundi.AddHours(heures), veilleur, gravite, titre);

    private static IReadOnlyList<PartieBilan> Etablir(params Evenement[] evenements) => BilanSemaine.Etablir(Lundi, evenements, [], [], []);

    [Fact]
    public void Bilan_LeLundiCommenceLaSemaine()
    {
        Assert.Equal(Lundi, BilanSemaine.Lundi(Midi));
        Assert.Equal(Lundi, BilanSemaine.Lundi(Lundi.AddDays(6).AddHours(23)));
        Assert.Empty(Etablir(E("marche", Gravite.Information, "PC allumé", -1), E("marche", Gravite.Information, "PC allumé", 24 * 7)));
    }

    [Fact]
    public void Bilan_LesAlertesDAbordEtLesRepetitionsReunies()
    {
        var lignes = Etablir(
            E("taches", Gravite.Attention, "Nouvelle tâche planifiée : A un"), E("taches", Gravite.Attention, "Nouvelle tâche planifiée : B"), E("taches", Gravite.Attention, "Nouvelle tâche planifiée : C"),
            E("taches", Gravite.Attention, "Nouvelle tâche planifiée : A deux"), E("temperature", Gravite.Attention, "Disque : 67 °C"), E("temperature", Gravite.Attention, "Disque : 67 °C", 40),
            E("accroches", Gravite.Alerte, "Winlogon : modifié", 50), E("marche", Gravite.Information, "PC allumé"))[0].Lignes;
        Assert.Equal("Winlogon : modifié", lignes[0].Titre);
        Assert.Contains(lignes, l => l.Titre == "Tâches planifiées : 4 signalements" && l.Detail == "Nouvelle tâche planifiée : A un, B, C, A deux.");
        Assert.Contains(lignes, l => l.Titre == "Disque : 67 °C" && l.Detail.StartsWith("2 fois, la dernière mardi 15 à 16:00", StringComparison.Ordinal));
    }

    [Fact]
    public void Bilan_RetireEtReposeEstUneMiseAJour()
    {
        var partie = Etablir(E("programmes", Gravite.Information, "Désinstallé : Audacity 3.7.4"), E("programmes", Gravite.Attention, "Installé : Audacity 3.7.5"), E("programmes", Gravite.Information, "Mis à jour : Git"),
            E("programmes", Gravite.Attention, "Installé : Neuf"), E("programmes", Gravite.Information, "Désinstallé : Vieux"));
        Assert.DoesNotContain(partie, p => p.Titre == "À regarder");
        var lignes = partie.Single(p => p.Titre == "Ce qui a changé").Lignes;
        Assert.Equal([("1 programme installé", "Neuf."), ("1 programme désinstallé", "Vieux."), ("2 programmes mis à jour", "Audacity, Git.")], lignes.Select(l => (l.Titre, l.Detail)));
    }

    [Fact]
    public void Bilan_ConnexionDisqueEtNettoyages()
    {
        var parties = BilanSemaine.Etablir(Lundi, [], [new(Lundi.AddDays(1), "Nettoyage", 2 * Go, 10), new(Lundi.AddDays(6), "Nettoyage planifié", Go, 10), new(Lundi.AddDays(8), "Nettoyage", Go, 1)],
            [new(Midi, Midi.AddMinutes(14), "x", "obstacle"), new(Midi.AddHours(1), Midi.AddHours(1).AddSeconds(5), "x")],
            [Releve(Lundi, true, (@"C:\Jeux", 0)), Releve(Lundi.AddDays(1), false, (@"C:\Jeux", 4 * Go)), Releve(Lundi.AddDays(6), false, (@"C:\Jeux", 9 * Go))]);
        Assert.Equal(["Connexion", "Disque système", "Ce qu'Hygie a fait"], parties.Select(p => p.Titre));
        Assert.Equal("2 coupures d'Internet, 14 min au total", parties[0].Lignes[0].Titre);
        Assert.Equal("La plus longue : 14 min, mercredi 16 à 12:00. Causes données par l'antenne : obstacle (1).", parties[0].Lignes[0].Detail);
        Assert.Equal("Jeux : + 5,0 Go", parties[1].Lignes[0].Titre);
        Assert.Equal("2 nettoyages, 3,0 Go libérés", parties[2].Lignes[0].Titre);
    }

    [Fact]
    public void Bilan_CeQueTousRepetentNeSeLitQuUneFois()
    {
        Assert.Equal("Premier lancement de a, b.", BilanSemaine.Citer(["Premier lancement de a", "Premier lancement de b"]));
        Assert.Equal("Seul ici.", BilanSemaine.Citer(["Seul ici"]));
        Assert.Equal("a, b, c, d, e, f et 2 autres.", BilanSemaine.Citer(["a", "b", "c", "d", "e", "f", "g", "h"]));
        // Deux titres dont l'un commence l'autre.
        Assert.Equal("Outil A, A bis.", BilanSemaine.Citer(["Outil A", "Outil A bis"]));
    }

    [Fact]
    public void TachesDesConseilsDeWindows_SansAlerte()
    {
        var conseil = CatalogueSupervision.Tache(new(NatureChangement.Apparu, @"SoftLanding\\ActionCenterDeferralTask", "", ""));
        Assert.Equal((Gravite.Information, @"Nouvelle tâche planifiée : SoftLanding\ActionCenterDeferralTask"), (conseil.Gravite, conseil.Titre));
        // Le nom ne suffit pas : une tâche qui lance un programme reste à regarder.
        Assert.Equal(Gravite.Attention, CatalogueSupervision.Tache(new(NatureChangement.Apparu, @"SoftLanding\x", "", @"C:\Temp\x.exe")).Gravite);
    }
}
