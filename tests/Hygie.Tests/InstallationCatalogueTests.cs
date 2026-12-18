using System.Net;
using System.Security.Cryptography;
using Hygie.Coeur.Pilotes;

namespace Hygie.Tests;

/// <summary>Installation d'un pilote du catalogue de Microsoft Update, et matériel en erreur. Matériel fictif seulement.</summary>
public sealed class InstallationCatalogueTests
{
    // --- Lignes du catalogue ---

    private static string Ligne(string id, string version, string date, string produits, string taille = "12.7 MB <span style=\"display:none\">13267500</span>") =>
        $"""<tr id="{id}_R1"><td><input /></td><td><a>Exemple Driver Update ({version})</a></td><td>{produits}</td><td>Drivers (Sound)</td><td>{date}</td><td>{version}</td><td>{taille}</td></tr>""";

    private const string Ancienne = "11111111-1111-1111-1111-111111111111";
    private const string Recente = "22222222-2222-2222-2222-222222222222";
    private const string Future = "33333333-3333-3333-3333-333333333333";

    private static readonly string Page = "<table>"
        + Ligne(Ancienne, "6.0.100.1", "4/26/2026", "Windows 11 Client, version 24H2 and later, Servicing Drivers")
        + Ligne(Recente, "6.0.120.1", "9/21/2026", "Windows 11 Client, version 25H2 and later")
        + Ligne(Future, "6.0.130.1", "11/2/2026", "Windows 11 Client, version 26H1 and later")
        + "</table>";

    [Fact]
    public void Le_catalogue_garde_l_identifiant_de_la_ligne_et_la_taille_en_octets()
    {
        var ligne = PilotesMateriel.Catalogue(Page, windows11: true, build: 26200)!;
        Assert.Equal("6.0.120.1", ligne.Version);
        Assert.Equal(Recente, ligne.Id);
        Assert.Equal(13_267_500, ligne.Taille);
    }

    [Fact]
    public void Un_pilote_reserve_a_un_Windows_plus_recent_est_ecarte()
    {
        Assert.Equal(Ancienne, PilotesMateriel.Catalogue(Page, true, build: 26100)!.Id);
        Assert.Equal(Future, PilotesMateriel.Catalogue(Page, true)!.Id);
        Assert.Null(PilotesMateriel.Catalogue(Page, true, build: 22631));
    }

    [Theory]
    [InlineData("Windows 11 Client, version 24H2 and later, Servicing Drivers", 26100)]
    [InlineData("Windows 11 Client, version 26H1 and later, Windows 11 Client, version 24H2 and later", 26100)]
    [InlineData("Windows 11 Client, version 21H2 and later", 22000)]
    [InlineData("Windows 10, version 1809 and later", 0)]
    [InlineData("Windows 11 Client, version 31H2 and later", 0)]
    public void La_version_minimale_de_Windows_se_lit_dans_les_produits(string produits, int build) =>
        Assert.Equal(build, PilotesMateriel.BuildMinimal(produits));

    [Fact]
    public void Sans_pilote_installe_toute_version_est_plus_recente()
    {
        Assert.True(PilotesMateriel.Comparer("1.0.0.1", "", null, "x", null).PlusRecente);
        Assert.False(PilotesMateriel.Comparer("n/a", "", null, "x", null).PlusRecente);
    }

    [Fact]
    public async Task La_recherche_dit_quelle_ligne_du_catalogue_installer()
    {
        using var reseau = new FauxReseau((_, _) => Reponse(Page));
        using var client = PilotesMateriel.Client(reseau);
        var pilote = new PiloteMateriel(FamillePilote.Son, "Son Exemple", "Exemple", "6.0.90.1", null, null, @"HDAUDIO\FUNC_01&VEN_FFFF&DEV_0002", null);
        var connue = await PilotesMateriel.ChercherAsync(pilote, client, true, build: 26200);
        Assert.True(connue!.PlusRecente);
        Assert.Equal(Recente, connue.IdCatalogue);
        Assert.Equal(13_267_500, connue.Taille);
    }

    // --- Fenêtre de téléchargement ---

    private static readonly byte[] Contenu = "contenu d'exemple, pas un vrai pilote"u8.ToArray();
    private static readonly string Empreinte = Convert.ToBase64String(SHA1.HashData(Contenu));
    private const string Adresse = "https://catalog.s.download.windowsupdate.com/d/msdownload/update/driver/drvs/2026/12/exemple_0123.cab";

    private static string Dialogue(string url, string empreinte, int n = 0) =>
        $"var downloadInformation = new Array();\ndownloadInformation[0].files[{n}].url = '{url}';\ndownloadInformation[0].files[{n}].digest = '{empreinte}';\n";

    [Fact]
    public void La_fenetre_de_telechargement_donne_le_fichier_et_son_empreinte()
    {
        var fichier = InstallationCatalogue.Lire(Dialogue(Adresse, Empreinte))!;
        Assert.Equal(new Uri(Adresse), fichier.Adresse);
        Assert.Equal("exemple_0123.cab", fichier.Nom);
        Assert.Equal(Empreinte, fichier.Empreinte);
    }

    [Theory]
    [InlineData("http://download.windowsupdate.com/c/exemple.cab")]
    [InlineData("https://download.windowsupdate.com.exemple.net/exemple.cab")]
    [InlineData("https://exemple.net/download.windowsupdate.com/exemple.cab")]
    [InlineData("https://catalog.s.download.windowsupdate.com:8443/exemple.cab")]
    [InlineData("https://catalog.s.download.windowsupdate.com/exemple.exe")]
    [InlineData("file:///C:/Windows/exemple.cab")]
    public void Une_adresse_hors_de_Windows_Update_est_refusee(string url) =>
        Assert.Null(InstallationCatalogue.Lire(Dialogue(url, Empreinte)));

    [Fact]
    public void Une_empreinte_absente_ou_mal_formee_est_refusee()
    {
        Assert.Null(InstallationCatalogue.Lire(Dialogue(Adresse, "")));
        Assert.Null(InstallationCatalogue.Lire(Dialogue(Adresse, "pas-une-empreinte")));
        Assert.Null(InstallationCatalogue.Lire(Dialogue(Adresse, Convert.ToBase64String(SHA256.HashData(Contenu)))));
        Assert.Null(InstallationCatalogue.Lire("<html>Rien</html>"));
    }

    [Fact]
    public void Un_fichier_refuse_laisse_sa_place_au_suivant()
    {
        var page = Dialogue("https://exemple.net/exemple.cab", Empreinte, 0) + Dialogue(Adresse, Empreinte, 1);
        Assert.Equal(new Uri(Adresse), InstallationCatalogue.Lire(page)!.Adresse);
    }

    [Theory]
    [InlineData(0, true, false)]
    [InlineData(3010, true, true)]
    [InlineData(259, false, false)]
    [InlineData(5, false, false)]
    [InlineData(87, false, false)]
    public void Le_code_de_pnputil_dit_ce_qui_s_est_passe(int code, bool reussie, bool redemarrage)
    {
        var bilan = InstallationCatalogue.Bilan(code, "Exemple\r\nDernière ligne");
        Assert.Equal(reussie, bilan.Reussie);
        Assert.Equal(redemarrage, bilan.Redemarrage);
        Assert.NotEmpty(bilan.Message);
    }

    [Fact]
    public async Task L_adresse_se_demande_au_catalogue_avec_l_identifiant_de_la_ligne()
    {
        string? corps = null;
        using var reseau = new FauxReseau((demande, texte) =>
        {
            corps = texte;
            return demande.Method == HttpMethod.Post && demande.RequestUri!.AbsoluteUri == "https://www.catalog.update.microsoft.com/DownloadDialog.aspx"
                ? Reponse(Dialogue(Adresse, Empreinte)) : new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var client = PilotesMateriel.Client(reseau);
        Assert.NotNull(await InstallationCatalogue.AdresseAsync(Recente, client));
        Assert.Contains(Recente, Uri.UnescapeDataString(corps!));
        Assert.Null(await InstallationCatalogue.AdresseAsync("pas un identifiant", client));
        Assert.Single(reseau.Demandes);
    }

    // --- Installation, sans jamais aller jusqu'à Windows ---

    private static (FauxReseau Reseau, string Dossier) Installation(byte[] fichier, string empreinte)
    {
        var reseau = new FauxReseau((demande, _) => demande.Method == HttpMethod.Post ? Reponse(Dialogue(Adresse, empreinte))
            : demande.RequestUri!.AbsoluteUri == Adresse ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(fichier) }
            : new HttpResponseMessage(HttpStatusCode.NotFound));
        return (reseau, Path.Combine(Path.GetTempPath(), "hygie-essai-pilote-" + Guid.NewGuid().ToString("N")));
    }

    [Fact]
    public async Task Un_fichier_qui_n_est_pas_celui_annonce_n_est_pas_installe()
    {
        var (reseau, dossier) = Installation([.. Contenu, 0x2A], Empreinte);
        using (reseau)
        using (var client = PilotesMateriel.Client(reseau))
        {
            var resultat = await InstallationCatalogue.InstallerAsync(Recente, Contenu.Length, client, dossier: dossier);
            Assert.False(resultat.Reussie);
            Assert.Contains("n'est pas celui", resultat.Message);
        }
        Assert.False(Directory.Exists(dossier));
    }

    [Fact]
    public async Task Un_fichier_plus_gros_qu_annonce_est_coupe_et_refuse()
    {
        var gros = new byte[3 * 1024 * 1024];
        var (reseau, dossier) = Installation(gros, Convert.ToBase64String(SHA1.HashData(gros)));
        using (reseau)
        using (var client = PilotesMateriel.Client(reseau))
        {
            var resultat = await InstallationCatalogue.InstallerAsync(Recente, 1024, client, dossier: dossier);
            Assert.False(resultat.Reussie);
        }
        Assert.False(Directory.Exists(dossier));
    }

    [Fact]
    public async Task Un_fichier_conforme_mais_sans_pilote_s_arrete_avant_Windows()
    {
        var (reseau, dossier) = Installation(Contenu, Empreinte);
        using (reseau)
        using (var client = PilotesMateriel.Client(reseau))
        {
            var resultat = await InstallationCatalogue.InstallerAsync(Recente, Contenu.Length, client, dossier: dossier);
            Assert.False(resultat.Reussie);
            Assert.Contains("pilote lisible", resultat.Message);
        }
        Assert.False(Directory.Exists(dossier));
    }

    [Fact]
    public async Task Un_catalogue_muet_n_installe_rien()
    {
        using var reseau = new FauxReseau((_, _) => Reponse("<html>Rien</html>"));
        using var client = PilotesMateriel.Client(reseau);
        var dossier = Path.Combine(Path.GetTempPath(), "hygie-essai-pilote-" + Guid.NewGuid().ToString("N"));
        var resultat = await InstallationCatalogue.InstallerAsync(Recente, null, client, dossier: dossier);
        Assert.False(resultat.Reussie);
        Assert.Single(reseau.Demandes);
    }

    // --- Matériel en erreur ---

    [Fact]
    public void Le_materiel_debranche_ou_sans_nom_est_ecarte()
    {
        var sansPilote = new PeripheriqueEnPanne("Lecteur Exemple", "Unknown", 28, @"USB\VID_FFFF&PID_0004");
        var liste = PilotesMateriel.Filtrer(
        [
            (sansPilote, true),
            (sansPilote, true),
            (new("Clé Exemple", "USB", 45, null), true),
            (new("Manette Exemple", "HIDClass", 43, null), false),
            (new("", "Unknown", 28, null), true),
            (new("Carte Exemple", "Net", 10, @"PCI\VEN_FFFF&DEV_0005"), true),
        ]);
        Assert.Equal(["Carte Exemple", "Lecteur Exemple"], liste.Select(p => p.Nom));
        Assert.True(liste[1].SansPilote);
        Assert.NotNull(liste[1].Catalogue);
    }

    [Fact]
    public void Un_materiel_sans_pilote_rejoint_la_liste_sans_version()
    {
        var ligne = PilotesMateriel.SansPilote(new("Wi-Fi Exemple", "Net", 28, @"PCI\VEN_FFFF&DEV_0006"));
        Assert.Equal(FamillePilote.WiFi, ligne.Famille);
        Assert.Equal("", ligne.Version);
        Assert.NotNull(ligne.Catalogue);
    }

    [Fact]
    public void Chaque_code_d_erreur_se_dit_en_mots()
    {
        Assert.Equal("Aucun pilote installé.", PilotesMateriel.Probleme(28));
        Assert.All(new[] { 1, 10, 22, 31, 43, 52 }, code => Assert.DoesNotContain("Erreur", PilotesMateriel.Probleme(code)));
        Assert.Contains("999", PilotesMateriel.Probleme(999));
    }

    // --- Outils ---

    private static HttpResponseMessage Reponse(string texte) => new(HttpStatusCode.OK) { Content = new StringContent(texte) };

    private sealed class FauxReseau(Func<HttpRequestMessage, string?, HttpResponseMessage> repondre) : HttpMessageHandler
    {
        public List<Uri> Demandes { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage demande, CancellationToken jeton)
        {
            Demandes.Add(demande.RequestUri!);
            Assert.Equal("Hygie", demande.Headers.UserAgent.ToString());
            var corps = demande.Content is null ? null : await demande.Content.ReadAsStringAsync(jeton);
            return repondre(demande, corps);
        }
    }
}
