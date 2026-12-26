using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

public sealed class MiseAJourHygieTests : IDisposable
{
    private const string Base = "https://github.com/Oceryon/Hygie-Keeper/releases/download/v9/";

    private readonly string _bac = Directory.CreateTempSubdirectory("hygie-maj-").FullName;
    private readonly ECDsa _cle = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly byte[] _installateur = [.. Enumerable.Range(0, 200_000).Select(i => (byte)i)];
    private readonly FauxReseau _reseau = new();

    private MiseAJourHygie Service => new(_reseau, Convert.ToBase64String(_cle.ExportSubjectPublicKeyInfo()));

    public void Dispose()
    {
        _cle.Dispose();
        Directory.Delete(_bac, recursive: true);
    }

    /// <summary>Publie une version sur le faux GitHub, comme le ferait outils/publier.ps1.</summary>
    private void Publier(string version, ECDsa? cle = null, string fichier = "Hygie.exe", string? adresse = null)
    {
        var annonce = JsonSerializer.SerializeToUtf8Bytes(new
        {
            version, date = "16/12/2026", notes = "- Du neuf", fichier, taille = _installateur.Length, sha256 = Convert.ToHexString(SHA256.HashData(_installateur)),
        });
        _reseau.Reponses[Base + "hygie.json"] = annonce;
        _reseau.Reponses[Base + "hygie.json.sig"] = (cle ?? _cle).SignData(annonce, HashAlgorithmName.SHA256);
        _reseau.Reponses[Base + fichier] = _installateur;
        _reseau.Reponses[MiseAJourHygie.Publications] = JsonSerializer.SerializeToUtf8Bytes(new
        {
            assets = new[] { "hygie.json", "hygie.json.sig", fichier }.Select(n => new { name = n, browser_download_url = n == fichier && adresse is not null ? adresse : Base + n }),
        });
    }

    [Fact]
    public async Task Trouve_telecharge_et_verifie_une_version_plus_recente()
    {
        Publier("1.23.0");

        var version = await Service.ChercherAsync("1.22.0");
        await using var fichier = await Service.TelechargerAsync(version!, Path.Combine(_bac, "depot"));

        Assert.Equal(("1.23.0", "- Du neuf"), (version!.Version, version.Notes));
        Assert.Equal(_installateur.Length, fichier.Length);
        // Vérifié, il ne se remplace plus.
        Assert.Throws<IOException>(() => File.WriteAllText(fichier.Name, "autre chose"));
    }

    [Theory]
    [InlineData("1.22.0")]
    [InlineData("1.9.0")]
    public async Task Ne_propose_ni_la_meme_version_ni_une_ancienne(string publiee)
    {
        Publier(publiee);

        Assert.Null(await Service.ChercherAsync("1.22.0"));
    }

    [Theory]
    [InlineData(true, true, true, null, true)]
    [InlineData(true, true, true, "1.44.0", true)]
    // Un échec ne se retente pas seul ; sans droits, Windows poserait une question.
    [InlineData(true, true, true, "1.45.0", false)]
    [InlineData(true, true, false, null, false)]
    [InlineData(true, false, true, null, false)]
    [InlineData(false, true, true, null, false)]
    public void Ne_s_installe_seule_que_si_c_est_voulu_et_sans_question(bool chercher, bool installer, bool administrateur, string? tentee, bool attendu) =>
        Assert.Equal(attendu, MiseAJourHygie.PeutSInstallerSeule("1.45.0", new Preferences { ChercherVersions = chercher, InstallerVersions = installer, VersionTentee = tentee }, administrateur));

    [Fact]
    public async Task Rien_de_publie_n_est_pas_une_erreur() => Assert.Null(await Service.ChercherAsync("1.22.0"));

    [Fact]
    public async Task Refuse_une_annonce_signee_par_une_autre_cle()
    {
        using var intrus = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Publier("2.0.0", intrus);

        Assert.Contains("pas signée", (await Assert.ThrowsAsync<ErreurMiseAJour>(() => Service.ChercherAsync("1.22.0"))).Message);
    }

    [Fact]
    public void La_cle_livree_se_lit_et_refuse_une_signature_quelconque() =>
        Assert.Throws<ErreurMiseAJour>(() => new MiseAJourHygie(_reseau).Lire([1, 2, 3], new byte[64]));

    [Fact]
    public async Task Refuse_une_annonce_retouchee_apres_signature()
    {
        Publier("1.22.0");
        _reseau.Reponses[Base + "hygie.json"] = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(_reseau.Reponses[Base + "hygie.json"]).Replace("1.22.0", "1.99.0"));

        await Assert.ThrowsAsync<ErreurMiseAJour>(() => Service.ChercherAsync("1.22.0"));
    }

    [Fact]
    public async Task Refuse_et_supprime_un_installateur_remplace()
    {
        Publier("1.23.0");
        var version = await Service.ChercherAsync("1.22.0");
        _reseau.Reponses[Base + "Hygie.exe"] = [.. _installateur.Select(o => (byte)(o ^ 1))];
        var depot = Path.Combine(_bac, "depot");

        Assert.Contains("pas celui", (await Assert.ThrowsAsync<ErreurMiseAJour>(() => Service.TelechargerAsync(version!, depot))).Message);
        Assert.False(Directory.Exists(depot));
    }

    [Theory]
    [InlineData(@"..\Hygie.exe")]
    [InlineData("Hygie.cmd")]
    [InlineData("Hygie.exe:flux.exe")]
    public async Task Refuse_un_nom_de_fichier_douteux(string fichier)
    {
        Publier("1.23.0", fichier: fichier);

        await Assert.ThrowsAsync<ErreurMiseAJour>(() => Service.ChercherAsync("1.22.0"));
    }

    [Fact]
    public async Task Refuse_de_telecharger_sans_chiffrement()
    {
        Publier("1.23.0", adresse: "http://github.com/Hygie.exe");
        var version = await Service.ChercherAsync("1.22.0");

        await Assert.ThrowsAsync<ErreurMiseAJour>(() => Service.TelechargerAsync(version!, Path.Combine(_bac, "depot")));
    }

    [Fact]
    public async Task Une_panne_de_reseau_se_dit_en_clair()
    {
        _reseau.EnPanne = true;

        Assert.Contains("connexion", (await Assert.ThrowsAsync<ErreurMiseAJour>(() => Service.ChercherAsync("1.22.0"))).Message);
    }

    private sealed class FauxReseau : HttpMessageHandler
    {
        public Dictionary<string, byte[]> Reponses { get; } = [];
        public bool EnPanne { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage demande, CancellationToken jeton) =>
            EnPanne ? throw new HttpRequestException("hôte introuvable")
            : Task.FromResult(Reponses.TryGetValue(demande.RequestUri!.OriginalString, out var octets)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(octets) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}
