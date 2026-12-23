using Hygie.Coeur.Entretien;
using Hygie.Coeur.Reseau;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Securite;
using Microsoft.Win32;

namespace Hygie.Tests;

/// <summary>Les volets de la 1.29 : Windows Update, plantages, ce que le PC ouvre au réseau, Wi-Fi, imprimantes, batterie.</summary>
public sealed class FileDImpressionTests : IDisposable
{
    private readonly string _bac = Directory.CreateTempSubdirectory("Hygie.Tests.").FullName;

    public void Dispose() => Directory.Delete(_bac, recursive: true);

    [Fact]
    public void Un_document_compte_une_fois_et_un_fichier_tenu_n_arrete_pas_les_autres()
    {
        foreach (var nom in new[] { "00002.SPL", "00002.SHD", "00003.SPL", "00003.SHD", "00004.SPL" })
            File.WriteAllText(Path.Combine(_bac, nom), "x");
        using (File.Open(Path.Combine(_bac, "00003.SPL"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Equal(2, Imprimantes.Vider(_bac));
        Assert.Equal("00003.SPL", Path.GetFileName(Assert.Single(Directory.GetFiles(_bac))));
        Assert.Equal(0, Imprimantes.Vider(Path.Combine(_bac, "absent")));
    }
}

public sealed class EntretienTests : IDisposable
{
    private readonly string _chemin = $@"Software\Hygie.Tests\Entretien-{Guid.NewGuid():N}";
    private readonly RegistryKey _cle;

    public EntretienTests() => _cle = Registry.CurrentUser.CreateSubKey(_chemin);

    public void Dispose()
    {
        _cle.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_chemin, false);
    }

    private static readonly DateTime Jour = new(2026, 12, 18, 12, 0, 0);

    private static MiseAJourWindows M(string titre, int jours, IssueMiseAJour issue, uint code = 0) => new(titre, Jour.AddDays(-jours), issue, unchecked((int)code));

    // --- Windows Update ---

    [Fact]
    public void Une_mise_a_jour_reussie_apres_ses_echecs_ne_compte_plus()
    {
        var echecs = WindowsUpdate.Echecs(
        [
            M("Cumulative (KB9900001)", 5, IssueMiseAJour.Echouee, 0x800F0922),
            M("Cumulative (KB9900001)", 4, IssueMiseAJour.Echouee, 0x800F0922),
            M("Cumulative (KB9900001)", 2, IssueMiseAJour.Reussie),
            M("Récupération (KB9900002)", 6, IssueMiseAJour.Echouee, 0x80070643),
            M("Récupération (KB9900002)", 1, IssueMiseAJour.Echouee, 0x80070643),
        ]);
        var seul = Assert.Single(echecs);
        Assert.Equal("KB9900002", seul.Kb);
        Assert.Equal(2, seul.Echecs);
        Assert.Equal(Jour.AddDays(-1), seul.Dernier);
    }

    [Fact]
    public void Seuls_les_echecs_posterieurs_a_la_derniere_reussite_sont_comptes()
    {
        var seul = Assert.Single(WindowsUpdate.Echecs(
        [
            M("Pilote (KB9900003)", 9, IssueMiseAJour.Echouee, 0x80070002),
            M("Pilote (KB9900003)", 8, IssueMiseAJour.Reussie),
            M("Pilote (KB9900003)", 3, IssueMiseAJour.Echouee, 0x80070005),
        ]));
        Assert.Equal(1, seul.Echecs);
        Assert.Equal(unchecked((int)0x80070005), seul.Code);
    }

    [Fact]
    public void Sans_numero_KB_les_echecs_se_regroupent_par_titre()
    {
        var seul = Assert.Single(WindowsUpdate.Echecs(
        [
            M("Pilote Exemple - Display - 1.2.3", 3, IssueMiseAJour.Echouee, 0x80070643),
            M("pilote exemple - display - 1.2.3", 2, IssueMiseAJour.Echouee, 0x80070643),
        ]));
        Assert.Null(seul.Kb);
        Assert.Equal(2, seul.Echecs);
    }

    [Theory]
    [InlineData(2, IssueMiseAJour.Reussie)]
    [InlineData(3, IssueMiseAJour.ReussieAvecErreurs)]
    [InlineData(4, IssueMiseAJour.Echouee)]
    [InlineData(5, IssueMiseAJour.Annulee)]
    [InlineData(1, IssueMiseAJour.Autre)]
    public void Le_code_de_resultat_donne_l_issue(int code, IssueMiseAJour attendue) => Assert.Equal(attendue, WindowsUpdate.Issue(code));

    [Theory]
    [InlineData("Mise à jour cumulative (KB5048685)", "KB5048685")]
    [InlineData("correctif kb123456 pour x64", "KB123456")]
    [InlineData("Pilote Exemple 1.2", null)]
    [InlineData("KB12 trop court", null)]
    public void Le_numero_KB_se_lit_dans_le_titre(string titre, string? attendu) => Assert.Equal(attendu, WindowsUpdate.Kb(titre));

    [Theory]
    [InlineData("Security Intelligence Update for Microsoft Defender Antivirus - KB2267602 (Version 1.421.1)", true)]
    [InlineData("Mise à jour de la veille de sécurité pour Microsoft Defender", true)]
    [InlineData("Mise à jour de la plateforme anticourrier (KB4052623)", true)]
    [InlineData("Mise à jour cumulative pour Windows 11 (KB9900001)", false)]
    public void Les_signatures_de_l_antivirus_sont_reconnues(string titre, bool attendu) => Assert.Equal(attendu, WindowsUpdate.EstSignature(titre));

    [Theory]
    [InlineData(0x800F0922u, "partition")]
    [InlineData(0x80070643u, "récupération")]
    [InlineData(0x80073712u, "Réparer les fichiers de Windows")]
    [InlineData(0x80070070u, "place")]
    [InlineData(0x80072F8Fu, "heure")]
    [InlineData(0x80070422u, "désactivé")]
    public void Les_erreurs_courantes_sont_expliquees(uint code, string extrait) =>
        Assert.Contains(extrait, WindowsUpdate.Explication(unchecked((int)code)), StringComparison.OrdinalIgnoreCase);

    [Fact]
    public void Une_erreur_inconnue_garde_son_code_lisible()
    {
        var texte = WindowsUpdate.Explication(unchecked((int)0x8BADF00Du));
        Assert.Contains("0x8BADF00D", texte, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("", WindowsUpdate.Explication(0));
    }

    [Fact]
    public void Un_redemarrage_attendu_se_lit_dans_l_une_ou_l_autre_cle()
    {
        Assert.False(WindowsUpdate.RedemarrageAttendu(_cle));
        _cle.CreateSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending").Dispose();
        Assert.True(WindowsUpdate.RedemarrageAttendu(_cle));
    }

    // --- Plantages ---

    private static IReadOnlyList<string> P(params string[] p) => p;

    [Fact]
    public void Un_plantage_de_programme_garde_son_module_et_son_chemin()
    {
        var p = Plantages.Decrire(1000, Jour, P("JeuExemple.exe", "1.0", "0", "amdxx64.dll", "1.0", "0", "c0000005", "0", "0", "0", @"C:\Jeux\JeuExemple.exe"));
        Assert.NotNull(p);
        Assert.Equal(NaturePlantage.Plantage, p.Nature);
        Assert.Equal("amdxx64.dll", p.Module);
        Assert.Equal(@"C:\Jeux\JeuExemple.exe", p.Chemin);
    }

    [Fact]
    public void Kernel_Power_ne_compte_que_les_coupures_sans_ecran_bleu()
    {
        Assert.Equal(NaturePlantage.CoupureBrutale, Plantages.Decrire(41, Jour, P("0", "0"))?.Nature);
        Assert.Null(Plantages.Decrire(41, Jour, P("159", "0")));
    }

    [Fact]
    public void Le_code_d_un_ecran_bleu_se_lit_en_hexadecimal_court()
    {
        var p = Plantages.Decrire(1001, Jour, P("0x0000009f (0x0000000000000003, 0xffff9c0b, 0x0, 0x0)", "", ""));
        Assert.Equal(NaturePlantage.EcranBleu, p?.Nature);
        Assert.Equal("0x9F", p?.Module);
        Assert.Contains("veille", Plantages.Arret(p?.Module), StringComparison.Ordinal);
    }

    [Fact]
    public void Un_evenement_sans_nom_de_programme_est_ignore()
    {
        Assert.Null(Plantages.Decrire(1000, Jour, P("")));
        Assert.Null(Plantages.Decrire(1002, Jour, P()));
        Assert.Null(Plantages.Decrire(7, Jour, P("x")));
    }

    [Fact]
    public void Les_plantages_se_regroupent_par_programme_le_plus_frequent_d_abord()
    {
        var groupes = Plantages.Regrouper(
        [
            new(Jour.AddDays(-1), NaturePlantage.Plantage, "Editeur.exe", "KERNELBASE.dll"),
            new(Jour.AddDays(-3), NaturePlantage.Plantage, "JeuExemple.exe", "amdxx64.dll"),
            new(Jour.AddDays(-2), NaturePlantage.Plantage, "jeuexemple.exe", "amdxx64.dll"),
            new(Jour.AddDays(-5), NaturePlantage.Plantage, "JeuExemple.exe", "ntdll.dll"),
            new(Jour.AddDays(-4), NaturePlantage.CoupureBrutale, "Windows"),
            new(Jour.AddDays(-6), NaturePlantage.EcranBleu, "Windows", "0x124"),
        ]);
        Assert.Equal(4, groupes.Count);
        var jeu = groupes[0];
        Assert.Equal(3, jeu.Nombre);
        Assert.Equal("amdxx64.dll", jeu.Module);
        Assert.Contains("AMD", jeu.Conseil, StringComparison.Ordinal);
        Assert.Equal(2, groupes.Count(g => g.EstWindows));
    }

    [Fact]
    public void Le_conseil_suit_le_nombre_de_plantages()
    {
        Assert.Contains("isolé", Plantages.Conseil(NaturePlantage.Plantage, "a.exe", "ntdll.dll", 1), StringComparison.Ordinal);
        Assert.Contains("surveiller", Plantages.Conseil(NaturePlantage.Plantage, "a.exe", "ntdll.dll", 2), StringComparison.Ordinal);
        Assert.Contains("Mets a.exe à jour", Plantages.Conseil(NaturePlantage.Plantage, "a.exe", "ntdll.dll", 3), StringComparison.Ordinal);
        Assert.Contains("alimentation", Plantages.Conseil(NaturePlantage.CoupureBrutale, "Windows", null, 4), StringComparison.Ordinal);
        Assert.DoesNotContain("alimentation", Plantages.Conseil(NaturePlantage.CoupureBrutale, "Windows", null, 1), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("amdxx64.dll", "AMD")]
    [InlineData("AtiGktxx.dll", "AMD")]
    [InlineData("nvwgf2umx.dll", "NVIDIA")]
    [InlineData("igd10iumd64.dll", "Intel")]
    [InlineData("coreclr.dll", ".NET")]
    [InlineData("exemple.sys", "pilote")]
    public void Le_module_en_cause_designe_le_coupable(string module, string extrait) =>
        Assert.Contains(extrait, Plantages.ModuleEnCause(module), StringComparison.Ordinal);

    [Theory]
    [InlineData("ntdll.dll")]
    [InlineData("KERNELBASE.dll")]
    [InlineData(null)]
    public void Un_module_banal_ne_donne_pas_de_conseil_particulier(string? module) => Assert.Null(Plantages.ModuleEnCause(module));

    [Fact]
    public void L_erreur_dotnet_se_rattache_au_plantage_du_meme_programme_a_quelques_secondes()
    {
        const string texte = "Application: Editeur.exe\nCoreCLR Version: 10.0\nDescription: The process was terminated due to an unhandled exception.\nException Info: System.IO.IOException: disque plein\n   at Editeur.Main()";
        var erreur = Plantages.ErreurDotNet(texte);
        Assert.Equal(("Editeur.exe", "System.IO.IOException"), erreur);
        var rapproches = Plantages.Rapprocher(
            [new(Jour, NaturePlantage.Plantage, "editeur.exe", "KERNELBASE.dll"), new(Jour.AddMinutes(5), NaturePlantage.Plantage, "Editeur.exe", "KERNELBASE.dll")],
            [(Jour.AddSeconds(-2), "Editeur.exe", "System.IO.IOException")]);
        Assert.Equal("System.IO.IOException", rapproches[0].Erreur);
        Assert.Null(rapproches[1].Erreur);
        Assert.Equal("System.IO.IOException", Plantages.Regrouper(rapproches)[0].Ou);
        Assert.Null(Plantages.ErreurDotNet("Application: X.exe\nsans exception"));
    }

    // --- Ce que le PC ouvre au réseau ---

    [Fact]
    public void Les_partages_administratifs_sont_comptes_a_part()
    {
        var (partages, administratifs) = Partages.Trier(
        [
            ("C$", @"C:\", "Partage par défaut", 0x80000000),
            ("ADMIN$", @"C:\Windows", "Administration à distance", 0x80000000),
            ("IPC$", "", "IPC distant", 0x80000003),
            ("Photos", @"D:\Photos", "", 0),
            ("Imprimante", "", "", 1),
            ("Cache$", @"D:\Cache", "", 0),
            ("Appareil", "", "", 2),
        ]);
        Assert.Equal(["Imprimante", "Photos"], partages.Select(p => p.Nom));
        Assert.True(partages[0].Imprimante);
        Assert.Equal(4, administratifs);
    }

    [Theory]
    [InlineData("Photos", true)]
    [InlineData("C$", false)]
    [InlineData("", false)]
    [InlineData(@"a\b", false)]
    public void Un_nom_de_partage_suspect_est_refuse(string nom, bool attendu) => Assert.Equal(attendu, Partages.NomValide(nom));

    [Fact]
    public void L_assistance_a_distance_se_lit_et_se_ferme()
    {
        Assert.False(Partages.AssistanceActive(_cle));
        using (var cle = _cle.CreateSubKey(@"SYSTEM\CurrentControlSet\Control\Remote Assistance"))
            cle.SetValue("fAllowToGetHelp", 1, RegistryValueKind.DWord);
        Assert.True(Partages.AssistanceActive(_cle));
        Partages.FermerAssistance(_cle);
        Assert.False(Partages.AssistanceActive(_cle));
    }

    // --- Wi-Fi ---

    private static WiFiEnregistre W(string auth, string chiffrement, bool auto = true, DateTime? dernier = null, bool? prive = null) =>
        new("Reseau-Exemple", auth, chiffrement, auto, dernier, prive, Guid.Empty);

    [Fact]
    public void Un_reseau_ouvert_rejoint_tout_seul_est_une_alerte()
    {
        Assert.Equal(NiveauWiFi.Alerte, WiFi.Juger(W("open", "none"), Jour).Niveau);
        Assert.Equal(NiveauWiFi.Attention, WiFi.Juger(W("open", "none", auto: false), Jour).Niveau);
        Assert.Equal(NiveauWiFi.Alerte, WiFi.Juger(W("open", "none", auto: false, prive: true), Jour).Niveau);
    }

    [Fact]
    public void Les_vieux_chiffrements_sont_signales()
    {
        Assert.Equal(NiveauWiFi.Alerte, WiFi.Juger(W("open", "WEP"), Jour).Niveau);
        Assert.Equal(NiveauWiFi.Attention, WiFi.Juger(W("WPA2PSK", "TKIP"), Jour).Niveau);
        Assert.Equal(NiveauWiFi.Attention, WiFi.Juger(W("WPAPSK", "AES"), Jour).Niveau);
        Assert.Equal(NiveauWiFi.Rien, WiFi.Juger(W("WPA2PSK", "AES", dernier: Jour.AddDays(-3)), Jour).Niveau);
        Assert.Equal(NiveauWiFi.Rien, WiFi.Juger(W("WPA3SAE", "AES"), Jour).Niveau);
    }

    [Fact]
    public void Un_reseau_inutilise_depuis_plus_d_un_an_peut_etre_oublie()
    {
        Assert.Equal(NiveauWiFi.Information, WiFi.Juger(W("WPA2PSK", "AES", dernier: Jour.AddDays(-400)), Jour).Niveau);
        Assert.Equal(NiveauWiFi.Rien, WiFi.Juger(W("WPA2PSK", "AES", dernier: Jour.AddDays(-300)), Jour).Niveau);
    }

    [Theory]
    [InlineData("WPA3SAE", "AES", "WPA3")]
    [InlineData("WPA2PSK", "AES", "WPA2")]
    [InlineData("WPA2PSK", "TKIP", "WPA2 (TKIP)")]
    [InlineData("OWE", "AES", "Ouvert chiffré (OWE)")]
    [InlineData("open", "none", "Ouvert, sans chiffrement")]
    [InlineData("open", "WEP", "WEP")]
    public void La_securite_se_dit_simplement(string auth, string chiffrement, string attendu) => Assert.Equal(attendu, W(auth, chiffrement).Securite);

    [Fact]
    public void Un_profil_se_lit_sans_jamais_sa_cle()
    {
        const string xml = """
            <?xml version="1.0"?>
            <WLANProfile xmlns="http://www.microsoft.com/networking/WLAN/profile/v1">
              <name>Reseau-Exemple</name>
              <connectionMode>manual</connectionMode>
              <MSM><security>
                <authEncryption><authentication>WPA2PSK</authentication><encryption>AES</encryption><useOneX>false</useOneX></authEncryption>
                <sharedKey><keyType>passPhrase</keyType><protected>true</protected><keyMaterial>01000000D08C9DDF</keyMaterial></sharedKey>
              </security></MSM>
            </WLANProfile>
            """;
        Assert.Equal(("WPA2PSK", "AES", false), WiFi.LireProfil(xml));
        Assert.Null(WiFi.LireProfil("<pas du xml"));
        Assert.Null(WiFi.LireProfil("<WLANProfile />"));
    }

    [Fact]
    public void La_date_systeme_de_windows_se_decode()
    {
        var brut = new byte[16];
        ushort[] champs = [2026, 12, 5, 18, 21, 30, 15, 0];
        for (int i = 0; i < 8; i++)
            BitConverter.GetBytes(champs[i]).CopyTo(brut, i * 2);
        Assert.Equal(new DateTime(2026, 12, 18, 21, 30, 15), WiFi.DateSysteme(brut));
        Assert.Null(WiFi.DateSysteme(new byte[4]));
        Assert.Null(WiFi.DateSysteme(new byte[16]));
        Assert.Null(WiFi.DateSysteme(null));
    }

    [Fact]
    public void L_historique_garde_la_connexion_la_plus_recente_par_nom()
    {
        static byte[] Date(int annee, int mois)
        {
            var brut = new byte[16];
            ushort[] champs = [(ushort)annee, (ushort)mois, 0, 1, 0, 0, 0, 0];
            for (int i = 0; i < 8; i++)
                BitConverter.GetBytes(champs[i]).CopyTo(brut, i * 2);
            return brut;
        }
        const string racine = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\NetworkList\Profiles";
        foreach (var (id, nom, date, categorie) in new[] { ("{1}", "Reseau-Exemple", Date(2025, 3), 0), ("{2}", "Reseau-Exemple", Date(2026, 11), 1), ("{3}", "Autre", Date(2024, 1), 0) })
            using (var cle = _cle.CreateSubKey($@"{racine}\{id}"))
            {
                cle.SetValue("ProfileName", nom);
                cle.SetValue("DateLastConnected", date, RegistryValueKind.Binary);
                cle.SetValue("Category", categorie, RegistryValueKind.DWord);
            }
        var historique = WiFi.Historique(_cle);
        Assert.Equal(2, historique.Count);
        Assert.Equal((new DateTime(2026, 11, 1), true), historique["Reseau-Exemple"]);
        Assert.Equal(false, historique["Autre"].Prive);
    }

    // --- Imprimantes ---

    [Theory]
    [InlineData("Imprimante Exemple, 12", "Imprimante Exemple")]
    [InlineData("Bureau, étage 2, 7", "Bureau, étage 2")]
    [InlineData("Seule", "Seule")]
    public void Le_nom_de_l_imprimante_se_lit_dans_celui_du_travail(string travail, string attendu) => Assert.Equal(attendu, Imprimantes.NomDeLImprimante(travail));

    [Theory]
    [InlineData("Error", null, true)]
    [InlineData("OK", "Error | Printing", true)]
    [InlineData("OK", "Blocked_DevQ", true)]
    [InlineData("OK", "Spooling", false)]
    [InlineData(null, null, false)]
    public void Un_document_en_erreur_est_reconnu(string? statut, string? etat, bool attendu) => Assert.Equal(attendu, Imprimantes.EnErreur(statut, etat));

    [Theory]
    [InlineData("Microsoft Print to PDF", "PORTPROMPT:", true)]
    [InlineData("OneNote (Desktop)", "nul:", true)]
    [InlineData("Fax", "SHRFAX:", true)]
    [InlineData("Imprimante Exemple 2000", "USB001", false)]
    [InlineData("Imprimante Exemple", "WSD-0001", false)]
    public void Les_imprimantes_virtuelles_sont_reconnues(string nom, string port, bool attendu) => Assert.Equal(attendu, Imprimantes.EstVirtuelle(nom, port));

    [Fact]
    public void Une_file_est_bloquee_par_une_erreur_ou_un_document_qui_attend_depuis_une_heure()
    {
        Imprimante I(int erreurs, DateTime? ancien) => new("Exemple", "", "USB001", false, false, false, false, 1, erreurs, ancien);
        Assert.True(I(1, Jour).Bloquee(Jour));
        Assert.True(I(0, Jour.AddHours(-2)).Bloquee(Jour));
        Assert.False(I(0, Jour.AddMinutes(-10)).Bloquee(Jour));
        Assert.False(I(0, null).Bloquee(Jour));
    }

    // --- Batterie ---

    [Fact]
    public void Le_rapport_de_batterie_donne_l_usure_et_les_cycles()
    {
        const string xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <BatteryReport xmlns="http://schemas.microsoft.com/battery/2012">
              <Batteries>
                <Battery>
                  <Id>Exemple 01</Id><Manufacturer>Fabricant</Manufacturer>
                  <DesignCapacity>54000</DesignCapacity><FullChargeCapacity>41500</FullChargeCapacity><CycleCount>412</CycleCount>
                </Battery>
                <Battery><Id>Vide</Id><DesignCapacity>0</DesignCapacity><FullChargeCapacity>0</FullChargeCapacity></Battery>
              </Batteries>
            </BatteryReport>
            """;
        var b = Assert.Single(Batterie.Lire(xml));
        Assert.Equal("Fabricant Exemple 01", b.Nom);
        Assert.Equal(77, b.Sante);
        Assert.Equal(412, b.Cycles);
        Assert.Contains("Usée", b.Avis, StringComparison.Ordinal);
        Assert.Empty(Batterie.Lire("<pas du xml"));
    }

    [Fact]
    public void La_sante_d_une_batterie_reste_entre_0_et_100()
    {
        Assert.Equal(100, new EtatBatterie("b", 50_000, 52_000, null).Sante);
        Assert.Equal(0, new EtatBatterie("b", 0, 10, null).Sante);
        Assert.Contains("bonne forme", new EtatBatterie("b", 50_000, 45_000, 0).Avis, StringComparison.Ordinal);
        Assert.Contains("Très usée", new EtatBatterie("b", 50_000, 20_000, 900).Avis, StringComparison.Ordinal);
        Assert.DoesNotContain("cycles", new EtatBatterie("b", 50_000, 45_000, null).Detail, StringComparison.Ordinal);
    }

    // --- 1.30 ---

    [Theory]
    [InlineData(NaturePlantage.EcranBleu, "0x50", null, PistePlantage.Memoire)]
    [InlineData(NaturePlantage.EcranBleu, "0x9F", null, PistePlantage.Pilotes)]
    [InlineData(NaturePlantage.EcranBleu, "0xEF", null, PistePlantage.WindowsUpdate)]
    [InlineData(NaturePlantage.EcranBleu, "0x154", null, PistePlantage.Disques)]
    [InlineData(NaturePlantage.EcranBleu, "0x124", null, PistePlantage.Aucune)]
    [InlineData(NaturePlantage.CoupureBrutale, null, null, PistePlantage.Aucune)]
    [InlineData(NaturePlantage.Plantage, "amdxx64.dll", @"C:\Jeux\JeuExemple.exe", PistePlantage.Pilotes)]
    [InlineData(NaturePlantage.Plantage, "ntdll.dll", @"C:\Jeux\JeuExemple.exe", PistePlantage.Dossier)]
    [InlineData(NaturePlantage.Plantage, "coreclr.dll", @"C:\Programmes\Editeur.exe", PistePlantage.Dossier)]
    [InlineData(NaturePlantage.NeRepondPlus, null, null, PistePlantage.Aucune)]
    [InlineData(NaturePlantage.Plantage, "ntdll.dll", "Editeur.exe", PistePlantage.Aucune)]
    public void Chaque_plantage_mene_au_bon_geste(NaturePlantage nature, string? module, string? chemin, PistePlantage attendue) =>
        Assert.Equal(attendue, Plantages.Piste(nature, module, chemin));

    [Theory]
    [InlineData("Box-Exemple", true)]
    [InlineData("Café de la gare", true)]
    [InlineData("a\"b", false)]
    [InlineData("fin\\", false)]
    [InlineData("ligne\nsuite", false)]
    [InlineData("", false)]
    [InlineData("éééééééééééééééééé", false)]
    public void Seul_un_nom_de_reseau_sur_passe_a_netsh(string nom, bool attendu) => Assert.Equal(attendu, WiFi.NomSur(nom));

    [Fact]
    public void La_connexion_a_la_demande_ne_touche_qu_au_mode_de_connexion() =>
        Assert.Equal("wlan set profileparameter name=\"Box Exemple\" connectionmode=manual", WiFi.Arguments("Box Exemple"));

    [Fact]
    public void Un_reseau_ouvert_passe_a_la_demande_n_est_plus_une_alerte()
    {
        var ouvert = W("open", "none");
        Assert.Equal(NiveauWiFi.Alerte, WiFi.Juger(ouvert, Jour).Niveau);
        Assert.Equal(NiveauWiFi.Attention, WiFi.Juger(ouvert with { Automatique = false }, Jour).Niveau);
    }

    [Fact]
    public void Des_points_de_restauration_coupes_sont_une_alerte()
    {
        Assert.Equal(Niveau.Bon, ProtectionsWindows.PointsDeRestauration(1, null, null)?.Niveau);
        var coupes = ProtectionsWindows.PointsDeRestauration(0, null, null);
        Assert.Equal(Niveau.Alerte, coupes?.Niveau);
        Assert.EndsWith("SystemPropertiesProtection.exe", coupes?.Lien, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(Niveau.Alerte, ProtectionsWindows.PointsDeRestauration(1, 1, null)?.Niveau);
        Assert.Equal(Niveau.Alerte, ProtectionsWindows.PointsDeRestauration(1, null, 1)?.Niveau);
        Assert.Null(ProtectionsWindows.PointsDeRestauration(null, null, null));
    }
}
