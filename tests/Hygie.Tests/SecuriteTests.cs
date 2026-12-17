using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Registre;
using Hygie.Coeur.Securite;
using Hygie.Coeur.Supervision;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.Tests;

/// <summary>La page Sécurité : base de failles, rapprochement avec les logiciels, protections, points faibles.</summary>
public sealed class SecuriteTests : IDisposable
{
    private static readonly DateTime Jour = new(2026, 12, 17, 9, 0, 0);

    private readonly string _bac = Directory.CreateTempSubdirectory("hygie-securite-").FullName;
    private readonly string _cheminCle = @"Software\Hygie.Tests\" + Guid.NewGuid().ToString("N");
    private readonly RegistryKey _machine;

    public SecuriteTests() => _machine = Registry.CurrentUser.CreateSubKey(_cheminCle);

    public void Dispose()
    {
        _machine.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_cheminCle, throwOnMissingSubKey: false);
        Directory.Delete(_bac, recursive: true);
    }

    // --- Une base inventée, servie par un faux réseau ---

    private static object Regle(string cpe, string? avant = null, string? jusqua = null, string? des = null, bool vulnerable = true)
    {
        var regle = new Dictionary<string, object> { ["vulnerable"] = vulnerable, ["criteria"] = cpe };
        if (avant is not null) regle["versionEndExcluding"] = avant;
        if (jusqua is not null) regle["versionEndIncluding"] = jusqua;
        if (des is not null) regle["versionStartIncluding"] = des;
        return regle;
    }

    private static object Cve(string id, double? note, params object[] regles) => new
    {
        cve = new
        {
            id, published = "2026-11-02T10:00:00.000", vulnStatus = "Analyzed",
            metrics = note is { } n ? (object)new { cvssMetricV31 = new[] { new { cvssData = new { baseScore = n } } } } : new { },
            configurations = new[] { new { nodes = new[] { new { cpeMatch = regles } } } },
        },
    };

    private static string Cpe(string produit, string version = "*", string systeme = "*") => $"cpe:2.3:a:{produit}:{version}:*:*:*:*:{systeme}:*:*";

    private sealed class Reseau : HttpMessageHandler
    {
        public Dictionary<string, object[]> Parties { get; } = [];
        public List<string> Demandes { get; } = [];
        public string Exploitees { get; set; } = """{"vulnerabilities":[{"cveID":"CVE-2026-1001","knownRansomwareCampaignUse":"Known"},{"cveID":"javascript:x"}]}""";
        public Func<string, HttpResponseMessage?>? Panne { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage demande, CancellationToken jeton)
        {
            var adresse = demande.RequestUri!.AbsoluteUri;
            Demandes.Add(adresse);
            if (Panne?.Invoke(adresse) is { } panne)
                return Task.FromResult(panne);
            if (adresse.Contains("cisa.gov", StringComparison.Ordinal))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Exploitees) });
            var partie = Parties.Keys.FirstOrDefault(p => adresse.Contains($"-{p}.json", StringComparison.Ordinal));
            if (partie is null)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            var flux = new MemoryStream();
            using (var serre = new GZipStream(flux, CompressionLevel.Fastest, leaveOpen: true))
                serre.Write(JsonSerializer.SerializeToUtf8Bytes(new { resultsPerPage = 3, version = "2.0", vulnerabilities = Parties[partie] }));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(flux.ToArray()) });
        }
    }

    private static Reseau ReseauOrdinaire() => new()
    {
        Parties =
        {
            ["modified"] = [],
            ["2024"] = [Cve("CVE-2024-5001", 5.5, Regle(Cpe("exemple:lecteur"), avant: "2.0"))],
            ["2025"] = [Cve("CVE-2025-6001", 7.5, Regle(Cpe("exemple:lecteur"), jusqua: "3.1"))],
            ["2026"] = [Cve("CVE-2026-1001", 9.8, Regle(Cpe("exemple:lecteur"), avant: "3.2", des: "3.0")), Cve("CVE-2026-1002", 8.1, Regle(Cpe("autre:chose"), avant: "9"))],
        },
    };

    private static Cible Lecteur(string version) => new("Lecteur", version, "Exemple SA", []);

    [Fact]
    public async Task La_base_se_prend_puis_se_compare()
    {
        var reseau = ReseauOrdinaire();
        var source = new BaseFailles(_bac, reseau);
        Assert.Null(source.Etat());
        Assert.True(source.ToutReprendre(Jour));

        var etat = await source.MettreAJourAsync(Jour);
        Assert.Equal((4, 1), (etat.Failles, etat.Exploitees));
        Assert.Equal(etat, source.Etat());

        var bilan = ExamenFailles.Examiner(source, [Lecteur("3.1.0"), new("Inconnu", "1.0", "Personne", [])]);
        var touche = Assert.Single(bilan.Touches);
        Assert.Equal(["CVE-2026-1001", "CVE-2025-6001"], touche.Failles.Select(f => f.Id));
        Assert.True(touche.Exploite && touche.Failles[0].Rancon);
        Assert.Equal("3.2", touche.Correction);
        Assert.Equal(["Inconnu"], bilan.Ignores);
        // À jour, il reste reconnu, sans être touché.
        bilan = ExamenFailles.Examiner(source, [Lecteur("3.2")]);
        Assert.Empty(bilan.Touches);
        Assert.Equal(["Lecteur"], bilan.Reconnus);
        // Deux copies installées : celle qui est à jour se dit, pour que l'autre ne passe pas pour la seule.
        Assert.Equal("", touche.AutreCopie);
        Assert.Equal("3.2", Assert.Single(ExamenFailles.Examiner(source, [Lecteur("3.1"), Lecteur("3.2")]).Touches).AutreCopie);
    }

    [Theory]
    [InlineData("9.1", "plus récente que 9.1", true)]
    [InlineData("9.0", "plus récente que 9.1", false)]
    [InlineData("9.1", "9.2", false)]
    [InlineData("9.1", "", false)]
    public void Sans_version_corrigee_Hygie_n_envoie_pas_en_chercher_une(string version, string correction, bool attendu) =>
        Assert.Equal(attendu, new LogicielTouche("Vidéo", version, false, [], correction).SansCorrectif);

    [Fact]
    public async Task Le_lendemain_seuls_les_changements_se_prennent()
    {
        var reseau = ReseauOrdinaire();
        var source = new BaseFailles(_bac, reseau);
        await source.MettreAJourAsync(Jour);
        reseau.Demandes.Clear();
        reseau.Parties["modified"] = [Cve("CVE-2025-6001", 7.5, Regle(Cpe("exemple:lecteur"), avant: "3.0")), Cve("CVE-2026-1003", 6.1, Regle(Cpe("exemple:lecteur"), avant: "3.3"))];

        Assert.False(source.ToutReprendre(Jour.AddDays(1)));
        var etat = await source.MettreAJourAsync(Jour.AddDays(1));

        Assert.Equal(2, reseau.Demandes.Count);
        Assert.Equal((5, Jour, Jour.AddDays(1)), (etat.Failles, etat.Complete, etat.Fraiche));
        Assert.Equal(["CVE-2026-1001", "CVE-2026-1003"], Assert.Single(ExamenFailles.Examiner(source, [Lecteur("3.1")]).Touches).Failles.Select(f => f.Id));
        // Huit jours sans elle, une horloge qui recule, une nouvelle année : tout est à reprendre.
        Assert.True(source.ToutReprendre(Jour.AddDays(9)));
        Assert.True(source.ToutReprendre(Jour.AddDays(-1)));
        Assert.True(source.ToutReprendre(new DateTime(2027, 1, 1)));
    }

    [Fact]
    public async Task Une_panne_laisse_l_ancienne_base()
    {
        var reseau = ReseauOrdinaire();
        var source = new BaseFailles(_bac, reseau);
        var avant = await source.MettreAJourAsync(Jour);

        foreach (var panne in new Func<string, HttpResponseMessage?>[]
        {
            _ => new(HttpStatusCode.ServiceUnavailable),
            _ => new(HttpStatusCode.OK) { Content = new StringContent("<html>Portail de l'hôtel</html>") },
            a => a.Contains("cisa.gov", StringComparison.Ordinal) ? new(HttpStatusCode.OK) { Content = new StringContent("""{"vulnerabilities":[]}""") } : null,
            a => a.Contains("cisa.gov", StringComparison.Ordinal) ? new(HttpStatusCode.OK) { Content = new StringContent("{}") } : null,
        })
        {
            reseau.Panne = panne;
            await Assert.ThrowsAsync<ErreurBase>(() => source.MettreAJourAsync(Jour.AddDays(1)));
            Assert.Equal(avant, source.Etat());
            Assert.Single(ExamenFailles.Examiner(source, [Lecteur("3.1")]).Touches);
        }
    }

    [Fact]
    public async Task En_janvier_l_annee_sans_fichier_ne_bloque_pas()
    {
        var reseau = ReseauOrdinaire();
        var source = new BaseFailles(_bac, reseau);
        Assert.Equal(3, (await source.MettreAJourAsync(new DateTime(2027, 1, 1, 8, 0, 0))).Failles);
        Assert.Contains(reseau.Demandes, d => d.Contains("2027", StringComparison.Ordinal));
        // Une année passée sans fichier, elle, n'est pas normale.
        reseau.Parties.Remove("2025");
        await Assert.ThrowsAsync<ErreurBase>(() => new BaseFailles(Path.Combine(_bac, "neuve"), reseau).MettreAJourAsync(Jour));
    }

    /// <summary>Chaque lecture s'arrête au hasard dans le texte : les morceaux doivent se recoller.</summary>
    [Fact]
    public async Task Le_tableau_se_lit_morceau_par_morceau()
    {
        var gros = new string('é', 700_000);
        var json = JsonSerializer.Serialize(new { avant = new { vulnerabilities = new[] { 1, 2 } }, vulnerabilities = Enumerable.Range(0, 5).Select(i => new { i, texte = i == 2 ? gros + gros : gros }), apres = "x" });
        var vus = new List<int>();
        await foreach (var d in BaseFailles.ElementsAsync(new MemoryStream(Encoding.UTF8.GetBytes(json)), "vulnerabilities"))
            using (d)
                vus.Add(d.RootElement.GetProperty("i").GetInt32());
        Assert.Equal([0, 1, 2, 3, 4], vus);

        await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            await foreach (var d in BaseFailles.ElementsAsync(new MemoryStream(Encoding.UTF8.GetBytes(json[..^30])), "absent"))
                d.Dispose();
        });
    }

    private static FaillePubliee? Interpreter(object cve) => BaseFailles.Interpreter(JsonSerializer.SerializeToElement(cve).GetProperty("cve")).Faille;

    [Fact]
    public void Une_faille_etrangere_a_Windows_est_laissee()
    {
        Assert.NotNull(Interpreter(Cve("CVE-2026-2001", 5, Regle(Cpe("google:chrome"), avant: "140"))));
        Assert.Null(Interpreter(Cve("CVE-2026-2001", 5, Regle(Cpe("google:chrome", systeme: "android"), avant: "140"))));
        Assert.Null(Interpreter(Cve("CVE-2026-2001", 5, Regle(Cpe("google:chrome"), avant: "140"), Regle("cpe:2.3:o:apple:macos:-:*:*:*:*:*:*:*", vulnerable: false))));
        Assert.NotNull(Interpreter(Cve("CVE-2026-2001", 5, Regle(Cpe("google:chrome"), avant: "140"), Regle("cpe:2.3:o:microsoft:windows:-:*:*:*:*:*:*:*", vulnerable: false))));
        // Sans borne haute, la fiche ne dit rien d'utile ; et un faux numéro n'ira jamais dans une adresse.
        Assert.Null(Interpreter(Cve("CVE-2026-2001", 5, Regle(Cpe("google:chrome")))));
        Assert.Null(Interpreter(Cve("CVE-2026-2001/../x", 5, Regle(Cpe("google:chrome"), avant: "140"))));
    }

    [Fact]
    public void Un_nom_de_la_base_garde_ses_deux_points_proteges() =>
        Assert.Equal(["cpe", "2.3", "a", "notepad-plus-plus", "notepad++", "8:1"], BaseFailles.Champs(@"cpe:2.3:a:notepad-plus-plus:notepad\+\+:8\:1"));

    [Theory]
    [InlineData("Lecteur 3.1 (x64)", "Exemple SA", "exemple:lecteur", true)]
    [InlineData("Lecteur", "Autre Éditeur", "exemple:lecteur", false)]
    [InlineData("Lecteur Photo", "Exemple SA", "exemple:lecteur", false)]
    [InlineData("7-Zip 26.06 (x64)", "Igor Pavlov", "7-zip:7-zip", true)]
    [InlineData("Microsoft Edge", "Microsoft Corporation", "microsoft:edge_chromium", true)]
    [InlineData("Microsoft Edge", "Microsoft Corporation", "microsoft:edge", false)]
    public void Un_programme_n_est_rapproche_que_s_il_est_le_bon(string nom, string editeur, string produit, bool attendu)
    {
        var programme = new ProgrammeInstalle(nom, editeur, "3.1", null, 0, null, "", PorteeInstallation.Machine, nom);
        Assert.Equal(attendu, Cibles.Correspond(Assert.Single(Cibles.Installes([programme])), produit));
    }

    [Theory]
    [InlineData("3.1", "", "3.2", true)]
    [InlineData("3.2", "", "3.2", false)]
    [InlineData("3.10", "", "3.9", false)]
    [InlineData("2.9", "3.0", "3.2", false)]
    [InlineData("2025-01-13", "", "9.1", false)]
    [InlineData("3.1-beta", "", "3.2", false)]
    [InlineData("3.1", "n'importe quoi", "3.2", false)]
    public void Une_version_se_compare_nombre_par_nombre(string version, string des, string avant, bool attendu) =>
        Assert.Equal(attendu, ExamenFailles.Touche(Lecteur(version), new("exemple:lecteur", false, "", des, "", "", avant)));

    [Fact]
    public void Firefox_ESR_a_ses_propres_numeros()
    {
        var plage = new Plage("mozilla:firefox", false, "", "", "", "", "146.0");
        Cible Firefox(bool esr) => new("Mozilla Firefox", "140.6", "Mozilla", ["mozilla:firefox"], esr);
        Assert.True(ExamenFailles.Touche(Firefox(false), plage));
        Assert.False(ExamenFailles.Touche(Firefox(true), plage));
        Assert.True(ExamenFailles.Touche(Firefox(true), plage with { Esr = true }));
    }

    [Fact]
    public void Les_logiciels_abandonnes_ne_se_disent_qu_apres_leur_fin()
    {
        string[] noms = ["Microsoft Office Professionnel\u00a0Plus 2016 - fr-fr", "Python 3.10.4 (64-bit)", "Python 3.14.1", "Windows 11 25H2", "Skyline 2016"];
        Assert.Equal(["Microsoft Office Professionnel Plus 2016 - fr-fr", "Python 3.10.4 (64-bit)"], FinsDeSuivi.Chercher(noms, Jour).Select(a => a.Nom));
        Assert.Empty(FinsDeSuivi.Chercher(noms, new DateTime(2025, 1, 1)));
    }

    // --- Protections ---

    [Fact]
    public void Un_autre_antivirus_met_Defender_en_retrait_sans_alerte()
    {
        Antivirus defender = new("Windows Defender", 0x061100), eteint = new("Windows Defender", 0x060100), autre = new("Antivirus Exemple", 0x041000), vieux = new("Antivirus Exemple", 0x041010);
        Assert.Equal(Niveau.Bon, ProtectionsWindows.Juger([defender]).Niveau);
        var point = ProtectionsWindows.Juger([eteint, autre]);
        Assert.Equal(Niveau.Bon, point.Niveau);
        Assert.StartsWith("Antivirus Exemple veille", point.Detail, StringComparison.Ordinal);
        Assert.Equal(Niveau.Alerte, ProtectionsWindows.Juger([vieux]).Niveau);
        Assert.Equal(Niveau.Alerte, ProtectionsWindows.Juger([eteint]).Niveau);
        Assert.Equal(Niveau.Alerte, ProtectionsWindows.Juger([]).Niveau);
        Assert.Contains("se gênent", ProtectionsWindows.Juger([autre, autre with { Nom = "Second" }]).Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Un_mois_de_correctifs_manque_se_voit()
    {
        Assert.Equal(Niveau.Bon, ProtectionsWindows.Correctifs(Jour.AddDays(-9), null, Jour).Niveau);
        Assert.Equal(Niveau.Alerte, ProtectionsWindows.Correctifs(Jour.AddDays(-50), null, Jour).Niveau);
        Assert.Equal(Niveau.Alerte, ProtectionsWindows.Correctifs(Jour.AddDays(-9), Jour.AddDays(20), Jour).Niveau);
        Assert.Equal(Niveau.Information, ProtectionsWindows.Correctifs(null, null, Jour).Niveau);
    }

    private void Poser(string cle, string nom, object valeur)
    {
        using var k = _machine.CreateSubKey(cle);
        k.SetValue(nom, valeur);
    }

    [Fact]
    public void Le_registre_dit_ce_qui_a_ete_affaibli()
    {
        Poser(@"SOFTWARE\Policies\Microsoft\Windows\System", "EnableSmartScreen", 0);
        Poser(@"SYSTEM\CurrentControlSet\Control\SecurityProviders\WDigest", "UseLogonCredential", 1);
        Poser(@"SYSTEM\CurrentControlSet\Control\Terminal Server", "fDenyTSConnections", 0);
        Poser(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon", "AutoAdminLogon", "1");
        Poser(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon", "DefaultPassword", "secret-essai");
        var points = ProtectionsWindows.DuRegistre(new SourcesRegistre(_machine, _machine)).ToDictionary(p => p.Nom);
        Assert.Equal(Niveau.Alerte, points["SmartScreen"].Niveau);
        Assert.Equal("sec-wdigest", points["Mots de passe en clair"].Reglage);
        Assert.NotEqual(Niveau.Bon, points["Bureau à distance"].Niveau);
        Assert.Equal(Niveau.Alerte, points["Ouverture de session automatique"].Niveau);
        // Le mot de passe trouvé ne se montre jamais.
        Assert.DoesNotContain(points.Values, p => p.Detail.Contains("secret-essai", StringComparison.Ordinal));
    }

    [Fact]
    public void Chaque_reglage_de_securite_se_pose_et_se_defait()
    {
        var sources = new SourcesRegistre(_machine, _machine);
        var gestion = new GestionnaireReglages(sources, Path.Combine(_bac, "reglages.json"));
        var reglages = CatalogueReglages.Tous.Where(r => r.Groupe == CatalogueReglages.Securite).ToList();
        Assert.NotEmpty(reglages);
        foreach (var r in reglages)
        {
            bool avant = gestion.EstApplique(r);
            gestion.Appliquer(r);
            Assert.True(gestion.EstApplique(r), r.Id);
            gestion.Annuler(r);
            Assert.True(avant == gestion.EstApplique(r), r.Id);
        }
        Assert.All(ProtectionsWindows.DuRegistre(sources).Where(p => p.Reglage.Length > 0), p => Assert.Contains(reglages, r => r.Id == p.Reglage));
    }

    [Fact]
    public void Une_regle_de_Defender_en_simple_journal_ne_protege_pas()
    {
        var toutes = ReglagesDefender.Regles.Select(r => r.ToUpperInvariant()).ToArray();
        var etat = ReglagesDefender.Interpreter(2, 1, toutes, [1, 1, 1, 1]);
        Assert.Equal((false, true, true), (etat["pua"], etat["reseau"], etat["regles"]));
        Assert.False(ReglagesDefender.Interpreter(1, 0, toutes, [1, 2, 1, 1])["regles"]);
        Assert.False(ReglagesDefender.Interpreter(1, 0, null, null)["regles"]);
        Assert.Equal(ReglagesDefender.Tous.Select(r => r.Id).Order(), etat.Keys.Order());
    }

    // --- Points faibles ---

    [Fact]
    public void Un_service_que_tout_le_monde_remplace_est_trouve()
    {
        var programme = Path.Combine(_bac, "service.exe");
        File.WriteAllText(programme, "");
        void Service(string nom, string image, int debut = 2, string compte = "LocalSystem")
        {
            using var k = _machine.CreateSubKey(@"SYSTEM\CurrentControlSet\Services\" + nom);
            k.SetValue("ImagePath", image);
            k.SetValue("Type", 0x10, RegistryValueKind.DWord);
            k.SetValue("Start", debut, RegistryValueKind.DWord);
            k.SetValue("ObjectName", compte);
        }
        Service("ouvert", $"\"{programme}\" -auto");
        Service("desactive", $"\"{programme}\"", debut: 4);
        Service("ordinaire", $"\"{programme}\"", compte: @".\quelqu-un");
        Service("sain", Path.Combine(Environment.SystemDirectory, "svchost.exe") + " -k netsvcs");

        var trouve = Assert.Single(PointsFaibles.Services(_machine));
        Assert.Equal("Service remplaçable : ouvert", trouve.Titre);
        // Le dossier lui-même est ouvert : refermer les fichiers n'y changerait rien, et Hygie le refuse.
        Assert.False(trouve.Reparable);
        Assert.Throws<InvalidOperationException>(() => Emplacement.Reprendre(programme));
    }

    [Fact]
    public void Un_chemin_sans_guillemets_est_decoupe_comme_Windows_le_fait()
    {
        Assert.Equal([@"C:\Mes.exe", @"C:\Mes outils\un.exe"], PointsFaibles.SansGuillemets(@"C:\Mes outils\un programme.exe -x y"));
        Assert.Empty(PointsFaibles.SansGuillemets(@"""C:\Mes outils\a.exe"" -x"));
        Assert.Empty(PointsFaibles.SansGuillemets(@"C:\outils\a.exe -x y"));
    }

    [Fact]
    public void Un_dossier_ouvert_dans_le_PATH_se_voit()
    {
        var trouve = Assert.Single(PointsFaibles.DuPath($@"{Environment.SystemDirectory};{_bac};{_bac};C:\n-existe-pas-{Guid.NewGuid():N}\bin"), p => p.Chemin == _bac);
        Assert.Contains("PATH", trouve.Titre, StringComparison.Ordinal);
        Assert.DoesNotContain(PointsFaibles.DuPath(Environment.SystemDirectory), _ => true);
    }

    [Fact]
    public void Seules_les_variables_qui_chargent_un_fichier_alertent()
    {
        Poser("Environment", "DOTNET_STARTUP_HOOKS", @"C:\x.dll");
        Poser("Environment", "DOTNET_CLI_TELEMETRY_OPTOUT", "1");
        Poser("Environment", "JETON_PRIVE", "ne-pas-montrer");
        Assert.Equal("Variable à risque : DOTNET_STARTUP_HOOKS", Assert.Single(PointsFaibles.Variables(_machine)).Titre);
    }

    // --- Veilleurs ---

    [Fact]
    public void Le_veilleur_ne_parle_que_de_ce_qui_empire()
    {
        static string Valeur(string exploitees, string gravite) => $"{exploitees}{Releves.Separateur}{gravite}";
        Assert.Equal(Gravite.Attention, CatalogueSupervision.Faille(new(NatureChangement.Apparu, "Lecteur", "", Valeur("", "grave")))!.Gravite);
        Assert.Equal(Gravite.Information, CatalogueSupervision.Faille(new(NatureChangement.Apparu, "Lecteur", "", Valeur("", "")))!.Gravite);
        Assert.Equal(Gravite.Alerte, CatalogueSupervision.Faille(new(NatureChangement.Apparu, "Lecteur", "", Valeur("CVE-2026-1", "grave")))!.Gravite);
        Assert.Equal(Gravite.Alerte, CatalogueSupervision.Faille(new(NatureChangement.Modifie, "Lecteur", Valeur("", "grave"), Valeur("CVE-2026-1", "grave")))!.Gravite);
        // Une de moins, ou seulement plus grave sur le papier : rien d'urgent à dire.
        Assert.Null(CatalogueSupervision.Faille(new(NatureChangement.Modifie, "Lecteur", Valeur("CVE-2026-1 CVE-2026-2", "grave"), Valeur("CVE-2026-2", "grave"))));
        Assert.Null(CatalogueSupervision.Faille(new(NatureChangement.Modifie, "Lecteur", Valeur("", ""), Valeur("", "grave"))));
        Assert.Null(CatalogueSupervision.Faille(new(NatureChangement.Apparu, Releves.BasePresente, "", "prise")));
    }

    [Fact]
    public void Une_attaque_bloquee_se_raconte()
    {
        var champs = new Dictionary<string, string> { ["ID"] = "{" + ReglagesDefender.Regles[1].ToUpperInvariant() + "}", ["Process Name"] = @"C:\x\voleur.exe", ["Path"] = @"C:\Windows\System32\lsass.exe", ["ProcessPath"] = @"C:\jeu\jeu.exe", ["Destination"] = "piege.exemple" };
        string Donnee(string nom) => champs.GetValueOrDefault(nom, "");
        Assert.Equal("Technique d'attaque bloquée : lecture des mots de passe en mémoire", AttaquesBloquees.Decrire(1121, Donnee, "").Titre);
        Assert.Equal("Adresse dangereuse bloquée : piege.exemple", AttaquesBloquees.Decrire(1126, Donnee, "").Titre);
        Assert.Equal("Tentative d'exploitation bloquée dans jeu.exe", AttaquesBloquees.Decrire(18, Donnee, "").Titre);
        Assert.Equal(Gravite.Alerte, AttaquesBloquees.Decrire(18, Donnee, "").Gravite);
        Assert.Contains("un programme", AttaquesBloquees.Decrire(22, _ => "", "").Titre, StringComparison.Ordinal);
    }

    [Fact]
    public void Un_logiciel_ecarte_revient_avec_une_nouvelle_faille()
    {
        Faille Une(string id, DateTime date) => new(id, 8, date, false, false, "");
        LogicielTouche touche = new("Lecteur", "3.1", false, [Une("CVE-2026-1", Jour.AddDays(-30)), Une("CVE-2026-2", Jour.AddDays(2))], "");
        var p = new Preferences { SecuriteEcartee = { ["logiciel : Lecteur"] = Jour } };
        Assert.Equal(["CVE-2026-2"], Assert.Single(EcartsSecurite.Filtrer([touche], p)).Failles.Select(f => f.Id));
        p.SecuriteEcartee["logiciel : Lecteur"] = Jour.AddDays(3);
        Assert.Empty(EcartsSecurite.Filtrer([touche], p));
        Assert.Equal(2, Assert.Single(EcartsSecurite.Filtrer([touche], new Preferences())).Failles.Count);
    }

    [Fact]
    public void Sans_antenne_personne_n_en_parle()
    {
        var antenne = CatalogueSupervision.Tous.Single(v => v.Id == "antenne");
        Assert.NotNull(antenne.Utile);
        Assert.False((antenne with { Utile = () => false }).EstMontre(new Preferences()));
        Assert.True((antenne with { Utile = () => true }).EstMontre(new Preferences()));
        // Réglé à la main, il reste accessible.
        Assert.True((antenne with { Utile = () => false }).EstMontre(new Preferences { Veilleurs = { ["antenne"] = antenne.DOrigine } }));
        Assert.All(CatalogueSupervision.Tous.Where(v => v.Id != "antenne"), v => Assert.DoesNotContain("Starlink", v.Nom + v.Description, StringComparison.OrdinalIgnoreCase));
    }
}
