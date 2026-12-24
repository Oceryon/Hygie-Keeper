using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Hygie.Coeur.Entretien;
using Hygie.Coeur.Pilotes;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Securite;
using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

/// <summary>Ce que le suivi d'un PC d'entreprise a montré, le 24/12/2026.</summary>
public sealed class JournauxDuPcProTests : IDisposable
{
    private readonly string _bac = Directory.CreateTempSubdirectory("hygie-pro-").FullName;

    public void Dispose() => Directory.Delete(_bac, recursive: true);

    [Theory]
    [InlineData("9ABCDEF12345-Exemple.Atelier", "Exemple.Atelier (Microsoft Store)")]
    [InlineData("9XYZ98765432-Exemple.Moteur.Partage.", "Exemple.Moteur.Partage (Microsoft Store)")]
    [InlineData("Windows 11, version 25H2", "Windows 11, version 25H2")]
    [InlineData("2026-12 Mise à jour cumulative (KB5071234) (26200.7462)", "2026-12 Mise à jour cumulative (KB5071234) (26200.7462)")]
    public void Une_application_du_store_perd_son_numero(string brut, string attendu) => Assert.Equal(attendu, WindowsUpdate.Titre(brut));

    /// <summary>winget finit par l'adresse de son journal : c'est elle que la page montrait, et non la raison.</summary>
    [Theory]
    [InlineData("Échec du programme d’installation avec le code de sortie : 1603", "code 1603). Ferme le logiciel")]
    [InlineData("Installer failed with exit code: 1618", "Une autre installation est en cours")]
    [InlineData("Installer failed with exit code: 0x80070005", "code 0x80070005).")]
    public void Un_installateur_en_echec_dit_son_code(string ligne, string attendu)
    {
        var r = ResultatMiseAJour.DeLaSortie(unchecked((int)0x8A150006), $"Démarrage du package\r\n{ligne}\r\nLe journal est à l’adresse suivante : C:\\Temp\\Exemple.Atelier-1.log\r\n");
        Assert.False(r.Reussi);
        Assert.Contains(attendu, r.Message);
        Assert.DoesNotContain(".log", r.Message);
    }

    [Fact]
    public void Un_installateur_muet_garde_la_derniere_ligne_de_winget() =>
        Assert.Equal("Rien de plus", ResultatMiseAJour.DeLaSortie(unchecked((int)0x8A150006), "Démarrage\r\nRien de plus\r\n").Message);

    [Theory]
    [InlineData(1, "Paramètre inconnu", true)]
    [InlineData(0, "Mode d'emploi", true)]
    [InlineData(0, "<?xml?><PnpUtil>", false)]
    [InlineData(5, "Accès refusé", false)]
    public void Un_pnputil_trop_ancien_ne_se_redemande_pas(int code, string sortie, bool attendu) => Assert.Equal(attendu, AnciensPilotes.Refuse(code, sortie));

    // --- Certificats de développement ---

    private static X509Certificate2 Certificat(string nom, bool? autorite, params string[] noms)
    {
        using var cle = RSA.Create(2048);
        var demande = new CertificateRequest($"CN={nom}", cle, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        if (autorite is { } a)
            demande.CertificateExtensions.Add(new X509BasicConstraintsExtension(a, false, 0, true));
        if (noms.Length > 0)
        {
            var autres = new SubjectAlternativeNameBuilder();
            foreach (var n in noms)
                autres.AddDnsName(n);
            demande.CertificateExtensions.Add(autres.Build());
        }
        return demande.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(1));
    }

    /// <summary>Celui de .NET ne vaut que pour ce PC. Un autre au même nom, mais qui peut en signer d'autres, reste dit.</summary>
    [Fact]
    public void Seul_un_certificat_sans_pouvoir_est_tu()
    {
        Assert.True(Vaut("localhost", false, "localhost", "*.dev.localhost", "host.docker.internal"));
        Assert.True(Vaut("localhost", false));
        Assert.False(Vaut("localhost", true, "localhost"));
        Assert.False(Vaut("localhost", null, "localhost"));
        Assert.False(Vaut("localhost", false, "localhost", "banque.example"));
        Assert.False(Vaut("Exemple", false, "localhost"));

        static bool Vaut(string nom, bool? autorite, params string[] noms)
        {
            using var c = Certificat(nom, autorite, noms);
            return ARecognaitre.NeVautQueIci(c);
        }
    }

    // --- Lectures longues ---

    [Fact]
    public async Task Deux_pages_a_la_fois_ne_lisent_qu_une_fois()
    {
        int lectures = 0;
        var suite = new TaskCompletionSource();
        var partage = new LecturePartagee<int>(async () => { var n = Interlocked.Increment(ref lectures); await suite.Task; return n; });
        using var pressee = new CancellationTokenSource();
        Task<int> a = partage.LireAsync(), b = partage.LireAsync(), c = partage.LireAsync(pressee.Token);
        // Celle qui s'en va n'arrête pas la lecture des autres.
        await pressee.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => c);
        suite.SetResult();
        Assert.Equal((1, 1), (await a, await b));
        Assert.Equal(2, await partage.LireAsync());
    }

    [Fact]
    public async Task Une_lecture_en_echec_se_refait()
    {
        int lectures = 0;
        var partage = new LecturePartagee<int>(() => ++lectures == 1 ? throw new IOException("occupé") : Task.FromResult(lectures));
        await Assert.ThrowsAsync<IOException>(() => partage.LireAsync());
        Assert.Equal(2, await partage.LireAsync());
    }

    [Fact]
    public void Les_programmes_gardent_leur_ordre_meme_lus_a_plusieurs()
    {
        var lances = Enumerable.Range(0, 60).Select(i => new LanceSeul($"le service {i}", $@"C:\Exemple\p{i}.exe", "", true));
        var vus = ARecognaitre.Programmes(lances, f => { Thread.Sleep(f.Length % 3); return new(EtatSignature.Absente); }).Select(v => v.Chemin).ToList();
        Assert.Equal(Enumerable.Range(0, 60).Select(i => $@"C:\Exemple\p{i}.exe"), vus);
        Assert.Throws<IOException>(() => ARecognaitre.Programmes(lances, _ => throw new IOException()).ToList());
    }

    /// <summary>Retenue, une signature ne doit pas survivre au fichier qu'elle décrit.</summary>
    [Fact]
    public void Une_signature_retenue_se_relit_si_le_fichier_change()
    {
        var f = Path.Combine(_bac, "programme.exe");
        Assert.Equal(EtatSignature.Inconnue, Signatures.LireRecente(f).Etat);
        File.Copy(Path.Combine(Environment.SystemDirectory, "notepad.exe"), f);
        var avant = Signatures.LireRecente(f);
        Assert.Same(avant, Signatures.LireRecente(f));
        File.AppendAllText(f, "ajout");
        Assert.NotSame(avant, Signatures.LireRecente(f));
        File.Delete(f);
        Assert.Equal(EtatSignature.Inconnue, Signatures.LireRecente(f).Etat);
    }
}
