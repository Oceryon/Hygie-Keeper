using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Win32;
using Hygie.Coeur.Entretien;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Securite;
using Hygie.Coeur.Supervision;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

/// <summary>Les défauts lus dans les journaux d'une journée de travail, sur un PC aux composants abîmés.</summary>
public sealed class JournauxDu22DecembreTests : IDisposable
{
    private static readonly DateTime Midi = new(2026, 12, 22, 12, 0, 0);

    private readonly string _bac = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Hygie.Tests", Guid.NewGuid().ToString("N"))).FullName;
    private readonly string _ruche = @"Software\Hygie.Tests\" + Guid.NewGuid().ToString("N");

    public void Dispose()
    {
        Directory.Delete(_bac, recursive: true);
        Registry.CurrentUser.DeleteSubKeyTree(_ruche, throwOnMissingSubKey: false);
    }

    // --- Réparation de Windows ---

    [Theory]
    [InlineData(0, false, "Réparation terminée.")]
    [InlineData(3010, false, "Redémarre le PC pour finir.")]
    [InlineData(0x800F081F, true, "réinstaller Windows sur place")]
    [InlineData(0x800736B3, true, "réinstaller Windows sur place")]
    [InlineData(0x80240034, false, "coupe un VPN")]
    [InlineData(0x80246010, false, "coupe un VPN")]
    public void La_reparation_rend_ses_deux_resultats(uint dism, bool aReinstaller, string attendu)
    {
        var bilan = OutilsWindows.Bilan(unchecked((int)dism), 0, "Aucune violation.");
        Assert.Equal(aReinstaller, bilan.AReinstaller);
        Assert.Contains(attendu, bilan.Texte);
        Assert.Contains("Aucune violation.", bilan.Texte);
    }

    [Theory]
    [InlineData(@"dism.exe /online /cleanup-image /RestoreHealth", true)]
    [InlineData(@"dism.exe /online /cleanup-image /startcomponentcleanup", true)]
    [InlineData(null, true)]
    [InlineData(@"dism.exe /online /cleanup-image /scanhealth", false)]
    public void Un_DISM_qui_travaille_deja_n_en_laisse_pas_lancer_un_second(string? commande, bool travaille) =>
        Assert.Equal(travaille, OutilsWindows.EstUnTravail(commande));

    [Fact]
    public void L_avancement_dit_depuis_combien_de_temps()
    {
        Assert.Equal("Étape 1 : 62 %", OutilsWindows.Etape.Texte("Étape 1", 62.3, TimeSpan.FromSeconds(20)));
        Assert.Equal("Étape 1 : 62 %, depuis 1 h 05", OutilsWindows.Etape.Texte("Étape 1", 62.3, TimeSpan.FromMinutes(65)));
        Assert.Equal("10 %", OutilsWindows.Etape.Texte("", 10, TimeSpan.Zero));
    }

    // --- Windows Update ---

    private static MiseAJourWindows M(string titre, int jours, IssueMiseAJour issue = IssueMiseAJour.Echouee, uint code = 0x800F081F) => new(titre, Midi.AddDays(-jours), issue, unchecked((int)code));

    [Fact]
    public void Les_cumulatives_successives_ne_comptent_que_pour_une()
    {
        var seule = Assert.Single(WindowsUpdate.Echecs(
        [
            // Windows retente l'ancienne en dernier : la plus récente reste celle de la version la plus haute.
            M("2026-11 Mise à jour de sécurité (KB9900001) (26300.10100)", 1),
            M("2026-12 Mise à jour de sécurité (KB9900003) (26300.10251)", 2),
            M("2026-11 Mise à jour en préversion (KB9900002) (26300.10200)", 20),
            M("2026-11 Mise à jour de sécurité (KB9900001) (26300.10100)", 30),
        ], new Version(26300, 10075)));
        Assert.Equal(("KB9900003", 4), (seule.Kb, seule.Echecs));
        Assert.True(seule.ComposantsAbimes);
    }

    [Theory]
    [InlineData(26300, 10251, 0)]  // installée autrement, hors de l'historique
    [InlineData(26300, 10253, 0)]
    [InlineData(26300, 10250, 1)]
    [InlineData(26200, 10300, 1)]  // la grande mise à jour, elle, manque
    public void Une_cumulative_que_le_PC_contient_deja_n_echoue_plus(int construction, int revision, int nombre) =>
        Assert.Equal(nombre, WindowsUpdate.Echecs([M("2026-12 Mise à jour de sécurité (KB9900003) (26300.10251)", 2)], new Version(construction, revision)).Count);

    [Fact]
    public void Une_mise_a_jour_mensuelle_remplace_la_precedente_sans_couvrir_ses_voisines()
    {
        var echecs = WindowsUpdate.Echecs(
        [
            M("2026-12 Mise à jour .NET 10.0.12 pour x64 (KB9900012)", 1, IssueMiseAJour.Reussie, 0),
            M("2026-11 Mise à jour .NET 10.0.11 pour x64 (KB9900011)", 30),
            M("2026-11 Mise à jour .NET 8.0.31 pour x64 (KB9900008)", 30),
            M("2026-12 Mise à jour de sécurité (KB9900003) (26300.10251)", 1, IssueMiseAJour.Reussie, 0),
        ]);
        Assert.Equal("KB9900008", Assert.Single(echecs).Kb);
    }

    [Theory]
    [InlineData("Mise à jour de la sélection disjointe pour Microsoft Defender Antivirus – 2267602 Ko (version 1.467.87.0) – Canal actuel (large)")]
    [InlineData("Mise à jour pour Microsoft Defender Antivirus plateforme anti-programme malveillant – Ko4052623 (version 4.18.26110.10)")]
    [InlineData("Security Intelligence Update for Microsoft Defender Antivirus - KB2267602 (Version 1.1.1.0)")]
    public void Les_signatures_de_Defender_se_reconnaissent_en_francais(string titre) => Assert.True(WindowsUpdate.EstSignature(titre));

    [Fact]
    public void Des_composants_abimes_menent_a_la_reparation()
    {
        EchecWindowsUpdate E(uint code) => new("Cumulative (KB9900001)", "KB9900001", 3, Midi, unchecked((int)code));
        Assert.Contains("Réparer les fichiers de Windows", VerificationGenerale.MisesAJourWindows([E(0x800736B3)], false).Detail);
        Assert.DoesNotContain("Réparer", VerificationGenerale.MisesAJourWindows([E(0x80070070)], false).Detail);
    }

    // --- Température des disques ---

    private SondeTemperature Sonde(Func<double> degres, int? limite = 75) =>
        new(new Contexte(_bac, "temperature", () => 65, null!, () => []), () => new Dictionary<string, TemperatureDisque> { ["Disque"] = new(degres(), limite) });

    /// <summary>Une mesure toutes les cinq minutes, comme la ronde.</summary>
    private static List<Vu> Mesurer(SondeTemperature sonde, ref DateTime heure, int fois)
    {
        var vus = new List<Vu>();
        for (int i = 0; i < fois; i++, heure = heure.AddMinutes(5))
            vus.AddRange(sonde.Observer(heure));
        return vus;
    }

    [Fact]
    public void Une_alerte_de_temperature_dit_l_habitude_la_limite_et_quoi_faire()
    {
        double degres = 45;
        var heure = Midi.Date;
        var sonde = Sonde(() => degres);
        Assert.Empty(Mesurer(sonde, ref heure, 30));
        degres = 66;
        var vu = Assert.Single(Mesurer(sonde, ref heure, 10));
        Assert.Equal((Gravite.Attention, "Disque : 66 °C"), (vu.Gravite, vu.Titre));
        Assert.StartsWith("45 °C d'habitude, limite annoncée par le disque : 75 °C. ", vu.Detail);

        // Près de la limite : plus grave, et redit sans attendre six heures.
        degres = 72;
        vu = Assert.Single(Mesurer(sonde, ref heure, 3));
        Assert.Equal(Gravite.Alerte, vu.Gravite);
        Assert.StartsWith("Trop chaud depuis 50 min, ", vu.Detail);

        // 64 °C ne suffit pas : à un degré du seuil, il y remonterait aussitôt.
        degres = 64;
        Assert.Empty(Mesurer(sonde, ref heure, 1));
        degres = 50;
        vu = Assert.Single(Mesurer(sonde, ref heure, 2));
        Assert.Equal((Gravite.Information, "Disque est redescendu à 50 °C"), (vu.Gravite, vu.Titre));
        Assert.Contains("72 °C au plus haut", vu.Detail);
    }

    [Fact]
    public void Le_maximum_du_jour_se_dit_le_lendemain_meme_apres_une_fermeture()
    {
        var heure = Midi;
        Assert.Single(Mesurer(Sonde(() => 81, null), ref heure, 2));
        heure = Midi.AddDays(1);
        var demain = Sonde(() => 40);
        Assert.Equal("Disque : 81 °C au plus haut le 22/12", Assert.Single(Mesurer(demain, ref heure, 3)).Titre);
    }

    [Fact]
    public void Un_jour_sans_exces_ne_se_raconte_pas_et_une_veille_ne_compte_pas()
    {
        double degres = 60;
        var heure = Midi;
        var sonde = Sonde(() => degres);
        Assert.Empty(Mesurer(sonde, ref heure, 2));
        heure = Midi.AddDays(1);
        Assert.Empty(Mesurer(sonde, ref heure, 2));
        degres = 66;
        Assert.DoesNotContain("depuis", Assert.Single(Mesurer(sonde, ref heure, 1)).Detail);
        // Sept heures de veille : le disque n'a pas chauffé sept heures.
        heure = heure.AddHours(7);
        Assert.DoesNotContain("depuis", Assert.Single(Mesurer(sonde, ref heure, 1)).Detail);
    }

    [Fact]
    public void Un_disque_donne_sa_temperature_et_sa_limite()
    {
        byte[] reponse = [0x28, 0, 0, 0, 0x58, 0, 0, 0, 0x50, 0, 0x4B, 0, 4, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x36, 0, 0x4B, 0, 0, 0x80];
        Assert.Equal((54, 75), SanteDisques.Interpreter(reponse));
        (reponse[10], reponse[11], reponse[12]) = (0xFF, 0x7F, 0);
        Assert.Equal((null, null), SanteDisques.Interpreter(reponse));
        Assert.Equal((null, null), SanteDisques.Interpreter([1, 2, 3]));
    }

    // --- Autorité de confiance ---

    [Fact]
    public void L_autorite_ajoutee_dit_quel_programme_l_a_posee()
    {
        using var cle = RSA.Create(2048);
        using var certificat = new CertificateRequest("CN=127.0.0.1", cle, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1).CreateSelfSigned(Midi, Midi.AddYears(1));
        string Dossier(string nom, DateTime cree)
        {
            var d = Directory.CreateDirectory(Path.Combine(_bac, nom)).FullName;
            Directory.SetCreationTime(d, cree);
            return d;
        }
        var programmes = new List<(string, string)> { ("Tableur", Dossier("tableur", Midi.AddDays(-40))), ("Numériseur", Dossier("numeriseur", Midi.AddMinutes(-3))) };
        Assert.Equal("Sans doute posée par Numériseur, installé dans la même heure, le 22/12/2026. ", ARecognaitre.PoseePar(programmes, certificat.Thumbprint, Midi, ARecognaitre.Copies(programmes)));
        Assert.Equal("", ARecognaitre.PoseePar(programmes, certificat.Thumbprint, Midi.AddDays(-10), ARecognaitre.Copies(programmes)));

        // Une copie du certificat vaut mieux qu'une date.
        var serveur = Directory.CreateDirectory(Path.Combine(_bac, "tableur", "serveur")).FullName;
        File.WriteAllBytes(Path.Combine(serveur, "racine.cer"), certificat.Export(X509ContentType.Cert));
        File.WriteAllText(Path.Combine(serveur, "faux.crt"), "rien");
        Assert.Equal("Posée par Tableur, qui en garde une copie dans son dossier. ", ARecognaitre.PoseePar(programmes, certificat.Thumbprint, Midi, ARecognaitre.Copies(programmes)));

        var vu = Assert.Single(ARecognaitre.Racines(new Dictionary<string, string> { [certificat.Thumbprint] = "127.0.0.1" }, _ => false, _ => "Posée par Tableur. "));
        Assert.Contains("Posée par Tableur. Empreinte", vu.Detail);
    }

    // --- Antivirus ---

    [Theory]
    [InlineData(0x61100, null, true, true)]          // Defender seul
    [InlineData(0x61100, 0x40000, false, false)]     // l'autre s'allume, Defender se retire déjà
    [InlineData(0x61100, 0x40000, true, true)]       // l'autre est désinstallé, son inscription est restée
    [InlineData(0x61100, 0x41000, true, false)]
    [InlineData(0x60100, null, true, false)]
    public void Defender_ne_repond_que_s_il_protege(int defender, int? autre, bool actif, bool attendu)
    {
        var tous = new List<Antivirus> { new("Microsoft Defender Antivirus", defender) };
        if (autre is { } etat)
            tous.Add(new("Autre antivirus", etat));
        Assert.Equal(attendu, ProtectionsWindows.DefenderVeille(tous, () => actif));
    }

    // --- Applications web ---

    [Fact]
    public void Une_application_web_au_profil_efface_n_est_plus_qu_une_entree_a_retirer()
    {
        using var utilisateur = Registry.CurrentUser.CreateSubKey(_ruche + @"\utilisateur");
        using var machine = Registry.CurrentUser.CreateSubKey(_ruche + @"\machine");
        var navigateur = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "notepad.exe");
        void Inscrire(string id, string profil)
        {
            using var cle = utilisateur.CreateSubKey($@"{InventaireProgrammes.Desinstallation}\{id}");
            cle.SetValue("DisplayName", "Appli web");
            cle.SetValue("Publisher", "Microsoft Corporation");
            cle.SetValue("UninstallString", $"\"{navigateur}\" {profil} --uninstall-app-id={id}");
        }
        var inventaire = new InventaireProgrammes(new SourcesProgrammes(utilisateur, machine));
        Inscrire("aaa", $"--user-data-dir=\"{Path.Combine(_bac, "profil efface")}\"");
        var morte = Assert.Single(inventaire.Lister());
        Assert.True(morte.ProfilDisparu);
        Assert.False(morte.DesinstallateurPresent);

        // Le dossier d'un vrai programme de même nom n'est jamais proposé.
        Directory.CreateDirectory(Path.Combine(_bac, "bases", "Appli web"));
        var reste = Assert.Single(new RechercheRestes(inventaire, [Path.Combine(_bac, "bases")]).Chercher(morte));
        Assert.Equal((TypeReste.CleRegistre, morte.CleRegistre), (reste.Type, reste.SousCle));

        // Celle d'un vrai profil passe devant, et garde son désinstallateur.
        Inscrire("bbb", "--profile-directory=\"Profile 1\"");
        Assert.True(Assert.Single(inventaire.Lister()).DesinstallateurPresent);
        Assert.Equal(2, inventaire.ListerTout().Count);
    }

    [Theory]
    [InlineData("\"C:\\Edge\\msedge.exe\" \"--user-data-dir={0}\" --x", "a b", false)]
    [InlineData("\"C:\\Edge\\msedge.exe\" --user-data-dir=\"{0}\" --x", "a b", false)]
    [InlineData("\"C:\\Edge\\msedge.exe\" --user-data-dir={0} --x", "ab", false)]
    [InlineData("\"C:\\Edge\\msedge.exe\" \"--user-data-dir={0} parti\" --x", "a b", true)]
    [InlineData("\"C:\\Edge\\msedge.exe\" --profile-directory=\"Profile 1\"", "a b", false)]
    public void Le_profil_se_lit_avec_ou_sans_guillemets(string commande, string dossier, bool disparu)
    {
        var profil = Directory.CreateDirectory(Path.Combine(_bac, dossier)).FullName;
        Assert.Equal(disparu, new ProgrammeInstalle("Appli", null, null, null, null, null, string.Format(commande, profil), PorteeInstallation.Utilisateur, "x").ProfilDisparu);
    }
}
