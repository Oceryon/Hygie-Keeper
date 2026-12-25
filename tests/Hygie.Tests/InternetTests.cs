using System.Net;
using Hygie.Coeur.Reseau;
using Hygie.Coeur.Suggestions;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

public sealed class InternetTests : IDisposable
{
    private readonly string _bac = Directory.CreateTempSubdirectory("hygie-internet-").FullName;
    private static readonly DateTime Soir = new(2026, 12, 20, 21, 0, 0);

    public void Dispose() => Directory.Delete(_bac, recursive: true);

    private static ResultatDebit Test(double descente, double latence = 30, double enCharge = 40, string liaison = "câble", double gigue = 5, int jours = 0) =>
        new(Soir.AddDays(-jours), descente, 20, latence, gigue, enCharge, "CDG", liaison, 300_000_000);

    [Fact]
    public void Duree_du_serveur_additionne_toutes_ses_etapes()
    {
        // Relevé le 20/12/2026 : le programme de Cloudflare avait mis 257 ms à démarrer, le réseau 38.
        Assert.Equal(260, TestDebit.DureeServeur("cfSpeedEdge;dur=3, cfSpeedWorker;dur=257,cfL4;desc=\"?proto=TCP&rtt=38056&min_rtt=38003\""));
        Assert.Equal(12.5, TestDebit.DureeServeur("cfRequestDuration;dur=12.5"));
        Assert.Equal(0, TestDebit.DureeServeur("cfL4;desc=\"?proto=TCP\""));
    }

    [Fact]
    public void Mediane_et_gigue()
    {
        Assert.Equal(30, TestDebit.Mediane([50, 10, 30]));
        Assert.Equal(25, TestDebit.Mediane([10, 20, 30, 40]));
        Assert.Equal(10, TestDebit.Gigue([30, 40, 30, 40]));
        Assert.Equal(0, TestDebit.Gigue([30]));
        Assert.Equal(80, TestDebit.Mbps(10_000_000, TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void Historique_relit_ce_qu_il_ecrit_et_ignore_les_lignes_abimees()
    {
        HistoriqueDebit.Fichier = Path.Combine(_bac, "debits.tsv");
        HistoriqueDebit.Ajouter(Test(254.3));
        File.AppendAllText(HistoriqueDebit.Fichier, "ligne\tabîmée\n");
        HistoriqueDebit.Ajouter(Test(120, jours: -1));

        var lus = HistoriqueDebit.Lire();

        Assert.Equal([254.3, 120], lus.Select(r => r.Descente));
        Assert.Equal("CDG", lus[0].Serveur);
        Assert.Equal("câble", lus[0].Liaison);
    }

    [Fact]
    public void Avis_ne_dit_que_ce_qui_s_explique()
    {
        var habitude = new[] { Test(250, jours: 3), Test(260, jours: 2), Test(240, jours: 1) };

        Assert.Empty(HistoriqueDebit.Avis(Test(245), habitude, 1_000_000_000));
        Assert.Contains(HistoriqueDebit.Avis(Test(90), habitude, 1_000_000_000), a => a.StartsWith("Plus lent que d'habitude"));
        Assert.Contains(HistoriqueDebit.Avis(Test(245, latence: 30, enCharge: 180), habitude, null), a => a.Contains("ligne est pleine"));
        Assert.Contains(HistoriqueDebit.Avis(Test(94), [], 100_000_000), a => a.Contains("100 Mbit/s"));
        Assert.Contains(HistoriqueDebit.Avis(Test(94, liaison: "Wi-Fi"), [], null), a => a.Contains("Wi-Fi"));
        Assert.Contains(HistoriqueDebit.Avis(Test(245, gigue: 45), [], null), a => a.Contains("varie beaucoup"));
    }

    [Fact]
    public async Task Test_complet_sur_un_faux_serveur()
    {
        var faux = new FauxCloudflare();
        // Quatre secondes par sens : à moins d'une, une machine chargée n'a parfois rien reçu après la chauffe (vu chez GitHub le 24/12/2026).
        var r = await TestDebit.MesurerAsync(faux, new DureesDebit(3, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(4), TimeSpan.FromMilliseconds(200)), null, CancellationToken.None);

        Assert.True(r.Descente > 0);
        Assert.True(r.Montee > 0);
        Assert.Equal("MXP", r.Serveur);
        Assert.True(r.Octets > 0);
        Assert.All(faux.Agents, a => Assert.Equal("Hygie", a));
        Assert.All(faux.Adresses, a => Assert.StartsWith(TestDebit.Hote, a));
    }

    [Fact]
    public async Task Test_arrete_rend_la_main()
    {
        using var arret = new CancellationTokenSource();
        arret.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => TestDebit.MesurerAsync(new FauxCloudflare(), DureesDebit.Normales, null, arret.Token));
    }

    [Fact]
    public void Programmes_nommes_et_regroupes()
    {
        var volumes = new Dictionary<string, string> { [@"\Device\HarddiskVolume3"] = "C:" };

        Assert.Equal(@"C:\program files\x\x.exe", CheminDuNoyau.Traduire(@"\device\harddiskvolume3\program files\x\x.exe", volumes));
        Assert.Equal(ConsommationReseau.NomWindows, ConsommationReseau.Nommer("", volumes).Nom);
        Assert.Equal("Desktop App Installer", ConsommationReseau.Nommer("Microsoft.DesktopAppInstaller_8wekyb3d8bbwe", volumes).Nom);
        Assert.Equal("Inconnu", ConsommationReseau.Nommer(@"\device\harddiskvolume9\jeux\inconnu.exe", volumes).Nom);

        var lignes = ConsommationReseau.Regrouper([(("Steam", "a"), 100, 1), (("steam", "b"), 50, 1), (("Edge", "c"), 70, 0), (("Rien", "d"), 0, 0)]);
        Assert.Equal(["Steam", "Edge"], lignes.Select(l => l.Nom));
        Assert.Equal(150, lignes[0].Recus);
    }

    [Fact]
    public void Conseils_seulement_pour_les_gros_consommateurs_connus()
    {
        const long Go = 1L << 30;
        Assert.Contains(ConsommationReseau.Conseils([new("Steam", "", 40 * Go, 0)]), c => c.StartsWith("Steam"));
        Assert.Empty(ConsommationReseau.Conseils([new("Steam", "", 200L << 20, 0)]));
        Assert.Empty(ConsommationReseau.Conseils([new("Microsoft Edge", "", 40 * Go, 0)]));
    }

    [Fact]
    public void Partage_des_mises_a_jour_avec_internet_est_signale_au_dela_d_un_gigaoctet()
    {
        const long Go = 1L << 30;
        Assert.Single(Examen.PartageMisesAJour(new(3, false, 2 * Go, 0, 0)));
        Assert.Empty(Examen.PartageMisesAJour(new(3, false, Go / 2, 0, 0)));
        Assert.Empty(Examen.PartageMisesAJour(new(3, true, 2 * Go, 0, 0)));
        Assert.Empty(Examen.PartageMisesAJour(new(1, false, 2 * Go, 0, 0)));
        Assert.Empty(Examen.PartageMisesAJour(null));
    }

    [Fact]
    public void Obstruction_signalee_au_dela_de_cinq_pour_cent()
    {
        var antenne = new EtatAntenne(new(0, 70), null, true, false, []);
        Assert.Empty(Examen.Obstruction(antenne));
        Assert.Empty(Examen.Obstruction(antenne with { Masque = 0.02 }));
        Assert.Contains("15", Examen.Obstruction(antenne with { Masque = 0.15 }).Single().Titre);
    }

    [Fact]
    public void Lieu_du_serveur()
    {
        Assert.Equal("Milan", HistoriqueDebit.Lieu("MXP"));
        Assert.Equal("XYZ", HistoriqueDebit.Lieu("XYZ"));
    }

    /// <summary>Répond comme speed.cloudflare.com, sans rien envoyer sur le réseau.</summary>
    private sealed class FauxCloudflare : HttpMessageHandler
    {
        public List<string> Agents { get; } = [];
        public List<string> Adresses { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage question, CancellationToken jeton)
        {
            jeton.ThrowIfCancellationRequested();
            lock (Agents)
            {
                Agents.Add(question.Headers.UserAgent.ToString());
                Adresses.Add(question.RequestUri!.ToString());
            }
            if (question.Content is { } envoi)
                await envoi.CopyToAsync(Stream.Null, jeton);
            await Task.Delay(5, jeton);
            var taille = question.RequestUri!.Query.Contains("bytes=") ? int.Parse(question.RequestUri.Query.Split('=')[1]) : 0;
            var r = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[Math.Min(taille, 2_000_000)]) };
            r.Headers.Add("colo", "MXP");
            r.Headers.Add("Server-Timing", "cfSpeedEdge;dur=1");
            return r;
        }
    }
}
