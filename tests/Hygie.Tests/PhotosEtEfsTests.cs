using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Hygie.Coeur.Espace;
using Hygie.Coeur.Protection;
using Hygie.Coeur.Systeme;
using Windows.Graphics.Imaging;

namespace Hygie.Tests;

public sealed class PhotosProchesTests : IDisposable
{
    private readonly string _bac = Directory.CreateTempSubdirectory("Hygie.Tests.").FullName;

    public void Dispose() => Directory.Delete(_bac, recursive: true);

    /// <summary>Image faite de bosses lumineuses tirées au sort : assez de relief pour ressembler à une photo.</summary>
    private async Task<string> PeindreAsync(string nom, int graine, int largeur, int hauteur, double qualite = 0.9, bool png = false)
    {
        var hasard = new Random(graine);
        var bosses = Enumerable.Range(0, 14).Select(_ => (X: hasard.NextDouble(), Y: hasard.NextDouble(), R: 0.05 + hasard.NextDouble() * 0.2, F: hasard.Next(-120, 121))).ToList();
        var pixels = new byte[largeur * hauteur * 4];
        Parallel.For(0, hauteur, y =>
        {
            for (int x = 0; x < largeur; x++)
            {
                double v = 128;
                foreach (var b in bosses)
                {
                    double dx = (double)x / largeur - b.X, dy = (double)y / hauteur - b.Y;
                    v += b.F * Math.Exp(-(dx * dx + dy * dy) / (2 * b.R * b.R));
                }
                var gris = (byte)Math.Clamp(v, 0, 255);
                int i = (y * largeur + x) * 4;
                pixels[i] = pixels[i + 1] = pixels[i + 2] = gris;
                pixels[i + 3] = 255;
            }
        });
        var chemin = Path.Combine(_bac, nom);
        using var flux = new FileStream(chemin, FileMode.Create, FileAccess.ReadWrite);
        var sortie = flux.AsRandomAccessStream();
        var encodeur = png
            ? await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, sortie)
            : await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, sortie,
                new BitmapPropertySet { { "ImageQuality", new BitmapTypedValue(qualite, Windows.Foundation.PropertyType.Single) } });
        encodeur.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)largeur, (uint)hauteur, 96, 96, pixels);
        await encodeur.FlushAsync();
        return chemin;
    }

    private static async Task<Photo> LireAsync(string chemin) => (await PhotosProches.LireAsync(chemin, new FileInfo(chemin).Length))!;

    [Fact]
    public async Task Reduite_et_recompressee_restent_proches_une_autre_non()
    {
        var originale = await LireAsync(await PeindreAsync("originale.jpg", 1, 1600, 1200));
        var reduite = await LireAsync(await PeindreAsync("reduite.jpg", 1, 800, 600, 0.4));
        var png = await LireAsync(await PeindreAsync("copie.png", 1, 1200, 900, png: true));
        Assert.True(PhotosProches.Proches(originale, reduite), $"écart {originale.Empreinte.Distance(reduite.Empreinte)}");
        Assert.True(PhotosProches.Proches(originale, png), $"écart {originale.Empreinte.Distance(png.Empreinte)}");
        for (int graine = 2; graine < 12; graine++)
        {
            var autre = await LireAsync(await PeindreAsync($"autre{graine}.jpg", graine, 800, 600));
            Assert.False(PhotosProches.Proches(originale, autre), $"écart {originale.Empreinte.Distance(autre.Empreinte)}");
        }
    }

    [Fact]
    public async Task Recherche_garde_la_meilleure_en_tete_et_ignore_le_reste()
    {
        await PeindreAsync("petite.png", 3, 800, 600, png: true);
        await PeindreAsync("grande.jpg", 3, 1600, 1200);
        await PeindreAsync("seule.jpg", 4, 1600, 1200);
        File.WriteAllBytes(Path.Combine(_bac, "abimee.jpg"), RandomNumberGenerator.GetBytes(50_000));
        var groupe = Assert.Single(await PhotosProches.ChercherAsync(_bac, null, default));
        Assert.Equal(["grande.jpg", "petite.png"], groupe.Photos.Select(p => Path.GetFileName(p.Chemin)));
        Assert.Equal(new FileInfo(Path.Combine(_bac, "petite.png")).Length, groupe.Recuperable);
        // Le fichier doit rester libre : il part ensuite à la Corbeille.
        File.Delete(Path.Combine(_bac, "petite.png"));
    }

    [Fact]
    public void Une_rafale_n_est_pas_rapprochee()
    {
        var t = new DateTimeOffset(2026, 8, 1, 12, 0, 0, TimeSpan.Zero);
        var a = new Photo("a", 10, 4000, 3000, new(1, 2, 3, 4), t);
        Assert.False(PhotosProches.Proches(a, a with { Chemin = "b", PriseLe = t.AddSeconds(1) }));
        Assert.True(PhotosProches.Proches(a, a with { Chemin = "b", PriseLe = null }));
        Assert.False(PhotosProches.Proches(a, a with { Chemin = "b", Largeur = 3000, Hauteur = 4000 }));
        var ecartee = new EmpreinteVisuelle(1 ^ 0x1F0, 2, 3, 4);
        Assert.False(PhotosProches.Proches(a, a with { Chemin = "b", PriseLe = null, Empreinte = ecartee }));
        Assert.True(PhotosProches.Proches(a, a with { Chemin = "b", PriseLe = null, Empreinte = ecartee, Largeur = 2000, Hauteur = 1500 }));
    }

    [Fact]
    public void Pas_de_regroupement_de_proche_en_proche()
    {
        Photo P(string nom, int pixels, ulong bits) => new(nom, 100, pixels, pixels, new(bits, 0, 0, 0), null);
        // A-B : 8 bits, B-C : 8 bits, A-C : 16 bits.
        var groupe = Assert.Single(PhotosProches.Regrouper([P("a", 3000, 0), P("b", 2000, 0xFF), P("c", 1000, 0xFFFF)]));
        Assert.Equal(["a", "b"], groupe.Photos.Select(p => p.Chemin));
    }
}

[Collection("Sauvegardes")]
public sealed class ChiffrementEfsTests : IDisposable
{
    private readonly string _bac = Directory.CreateTempSubdirectory("Hygie.Tests.").FullName;
    private readonly string _ancien = Preferences.Fichier;
    private readonly HashSet<string> _chiffres = new(StringComparer.OrdinalIgnoreCase);

    public ChiffrementEfsTests() => Preferences.Fichier = Path.Combine(_bac, "preferences.json");

    public void Dispose()
    {
        Preferences.Fichier = _ancien;
        Directory.Delete(_bac, recursive: true);
    }

    private ChiffrementEfs Factice(bool cleSauvegardee = true, string? refuse = null) => new(
        c =>
        {
            if (Path.GetFileName(c) == refuse)
                throw new IOException("ouvert");
            _chiffres.Add(c);
        },
        c => _chiffres.Remove(c), f => _chiffres.Contains(f.FullName), () => cleSauvegardee);

    private string Dossier()
    {
        var d = Path.Combine(_bac, "secret");
        Directory.CreateDirectory(Path.Combine(d, "sous"));
        File.WriteAllText(Path.Combine(d, "a.txt"), "a");
        File.WriteAllText(Path.Combine(d, "sous", "b.txt"), "b");
        return d;
    }

    private static X509Certificate2 Certificat()
    {
        using var cle = RSA.Create(2048);
        using var brut = new CertificateRequest("CN=Essai Hygie", cle, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(1));
        return X509CertificateLoader.LoadPkcs12(brut.Export(X509ContentType.Pfx, "x"), "x", X509KeyStorageFlags.Exportable | X509KeyStorageFlags.EphemeralKeySet);
    }

    [Fact]
    public void Rien_n_est_chiffre_sans_sauvegarde_de_la_cle()
    {
        var d = Dossier();
        Assert.Throws<InvalidOperationException>(() => Factice(cleSauvegardee: false).Chiffrer(d));
        Assert.Empty(_chiffres);
    }

    [Fact]
    public void Tout_l_arbre_est_chiffre_puis_dechiffre()
    {
        var d = Dossier();
        Assert.Equal(2, Factice().Chiffrer(d).Traites);
        Assert.Equal(4, _chiffres.Count);
        Assert.Equal(0, Factice().Chiffrer(d).Traites);
        Assert.Equal(2, Factice().Dechiffrer(d).Traites);
        Assert.Empty(_chiffres);
    }

    [Fact]
    public void Un_fichier_ouvert_est_signale_puis_repris_a_la_fermeture()
    {
        var d = Dossier();
        var etat = Path.Combine(_bac, "protection.json");
        var g = new GestionnaireProtection(etat, Factice(refuse: "b.txt"));
        g.DefinirMotDePasse("motdepasse");
        g.Proteger(d, masquer: false, verrouiller: false, chiffrer: true);
        Assert.EndsWith("b.txt", Assert.Single(g.Laisses));

        g = new GestionnaireProtection(etat, Factice());
        Assert.True(g.Ouvrir("motdepasse"));
        var dossier = Assert.Single(g.Dossiers);
        Assert.True(dossier.Chiffre);
        g.Refermer(dossier);
        Assert.Empty(g.Laisses);
        Assert.Contains(Path.Combine(d, "sous", "b.txt"), _chiffres);
        g.Retirer(dossier);
        Assert.Empty(_chiffres);
        Assert.Empty(g.Dossiers);
    }

    [Fact]
    public void Une_protection_d_avant_le_chiffrement_se_lit_encore()
    {
        var d = System.Text.Json.JsonSerializer.Deserialize<DossierProtege>("""{"Chemin":"C:\\x","Masque":true,"Verrouille":true}""")!;
        Assert.False(d.Chiffre);
    }

    [Fact]
    public void La_sauvegarde_de_la_cle_se_relit_avec_son_mot_de_passe()
    {
        using var certificat = Certificat();
        var fichier = Path.Combine(_bac, "cle.pfx");
        Assert.False(ChiffrementEfs.EstExporte(certificat));
        Assert.Throws<ArgumentException>(() => ChiffrementEfs.Exporter(certificat, fichier, "court"));
        ChiffrementEfs.Exporter(certificat, fichier, "motdepasse");
        Assert.True(ChiffrementEfs.EstExporte(certificat));
        Assert.ThrowsAny<CryptographicException>(() => X509CertificateLoader.LoadPkcs12FromFile(fichier, "autre"));
    }

    /// <summary>Une copie de la clé rangée dans le dossier qu'elle ouvre ne servirait à rien.</summary>
    [Fact]
    public void La_copie_de_la_cle_ne_va_pas_dans_le_dossier_a_chiffrer()
    {
        using var certificat = Certificat();
        var d = Dossier();
        var dedans = Path.Combine(d, "sous", "cle.pfx");
        Assert.Throws<InvalidOperationException>(() => ChiffrementEfs.Exporter(certificat, dedans, "motdepasse", d));
        Assert.False(File.Exists(dedans));
        Assert.False(ChiffrementEfs.EstExporte(certificat));
        ChiffrementEfs.Exporter(certificat, Path.Combine(_bac, "cle.pfx"), "motdepasse", d);
        Assert.True(ChiffrementEfs.EstExporte(certificat));
    }

    [Fact]
    public void Une_copie_de_cle_deja_dans_le_dossier_reste_lisible()
    {
        var d = Dossier();
        var copie = Path.Combine(d, ChiffrementEfs.PrefixeCle + "PC.pfx");
        File.WriteAllText(copie, "clé");
        Factice().Chiffrer(d);
        Assert.DoesNotContain(copie, _chiffres);
        Assert.Contains(Path.Combine(d, "a.txt"), _chiffres);
    }

    [Fact]
    public void Le_volume_du_systeme_gere_le_chiffrement() => Assert.True(ChiffrementEfs.Disponible(_bac));

    /// <summary>Crée un certificat EFS dans le profil s'il n'y en a pas : jamais lancé sans l'avoir demandé.</summary>
    [EssaiReel("HYGIE_ESSAI_EFS")]
    public void Chiffrement_reel_aller_et_retour()
    {
        using var certificat = ChiffrementEfs.CertificatEnService();
        ChiffrementEfs.Exporter(certificat, Path.Combine(_bac, "cle.pfx"), "motdepasse");
        var d = Dossier();
        var efs = new ChiffrementEfs();
        Assert.Empty(efs.Chiffrer(d).Laisses);
        Assert.True(File.GetAttributes(Path.Combine(d, "sous", "b.txt")).HasFlag(FileAttributes.Encrypted));
        Assert.Equal("b", File.ReadAllText(Path.Combine(d, "sous", "b.txt")));
        Assert.Empty(efs.Dechiffrer(d).Laisses);
        Assert.False(File.GetAttributes(Path.Combine(d, "sous", "b.txt")).HasFlag(FileAttributes.Encrypted));
    }
}
