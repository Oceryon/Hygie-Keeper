using System.Diagnostics;
using System.IO.Compression;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Pilotes;
using Hygie.Coeur.Protection;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Securite;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;
using Hygie.Installateur;

namespace Hygie.Tests;

/// <summary>La suite d'<see cref="AttaquesTests"/> : tâches planifiées, installateur, dossiers échangés, fichiers trafiqués.</summary>
[Collection("Sauvegardes")]
public sealed partial class EscaladeTests : IDisposable
{
    private readonly string _bac = Directory.CreateTempSubdirectory("hygie-escalade-").FullName;
    private readonly bool _exigeAvant = CheminReel.Exige;
    private readonly string _victime;

    public EscaladeTests()
    {
        CheminReel.Exige = true;
        _victime = Path.Combine(_bac, "systeme");
        Directory.CreateDirectory(_victime);
        File.WriteAllText(Path.Combine(_victime, "important.dll"), "intact");
    }

    public void Dispose()
    {
        CheminReel.Exige = _exigeAvant;
        // Les jonctions d'abord : .NET les retirerait aussi sans les suivre, mais un essai raté ne doit rien vider.
        foreach (var lien in Directory.EnumerateDirectories(_bac, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 })
            .Where(d => File.GetAttributes(d).HasFlag(FileAttributes.ReparsePoint)).ToList())
            Directory.Delete(lien);
        Directory.Delete(_bac, recursive: true);
    }

    private string Lien(string nom)
    {
        var lien = Path.Combine(_bac, nom);
        using var p = Process.Start(new ProcessStartInfo(OutilsWindows.Chemin("cmd.exe"), $"/d /c mklink /J \"{lien}\" \"{_victime}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!;
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
        return lien;
    }

    private string Ecrit(string nom, string contenu)
    {
        var fichier = Path.Combine(_bac, nom);
        File.WriteAllText(fichier, contenu);
        return fichier;
    }

    private static string Depot()
    {
        var dossier = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dossier, "Hygie.slnx")))
            dossier = Path.GetDirectoryName(dossier)!;
        return dossier;
    }

    // --- Tâches planifiées ---

    /// <summary>Les définitions restent en mémoire : rien n'est inscrit dans le Planificateur.</summary>
    [Fact]
    public void Une_tache_trafiquee_ne_garde_que_son_horaire_en_passant_en_administrateur()
    {
        dynamic service = ComposantsWindows.Planificateur();
        var hygie = Path.Combine(_bac, "Hygie.exe");
        dynamic piegee = service.NewTask(0);
        dynamic horaire = piegee.Triggers.Create(3);
        horaire.DaysOfWeek = 1 << (int)DayOfWeek.Tuesday;
        horaire.StartBoundary = "2026-12-01T21:00:00";
        dynamic action = piegee.Actions.Create(0);
        action.Path = hygie;
        action.Arguments = "--desinstaller --silencieux";
        action.WorkingDirectory = _bac;
        piegee.Settings.Enabled = false;

        dynamic refaite = NettoyagePlanifie.ARefaire(service, piegee, hygie, NettoyagePlanifie.NomMisesAJour, true)!;

        Assert.Equal(NettoyagePlanifie.ArgumentMisesAJour, (string)refaite.Actions.Item(1).Arguments);
        Assert.Equal(1, (int)refaite.Actions.Count);
        Assert.True(string.IsNullOrEmpty((string?)refaite.Actions.Item(1).WorkingDirectory));
        Assert.Equal(1 << (int)DayOfWeek.Tuesday, (int)refaite.Triggers.Item(1).DaysOfWeek);
        Assert.Contains("T21:00:00", (string)refaite.Triggers.Item(1).StartBoundary);
        Assert.Equal(1, (int)refaite.Principal.RunLevel);
        Assert.False((bool)refaite.Settings.Enabled);

        piegee.Triggers.Create(9);  // à l'ouverture de session
        Assert.Null(NettoyagePlanifie.ARefaire(service, piegee, hygie, NettoyagePlanifie.NomMisesAJour, true));
    }

    /// <summary>Un nom comme « WScript.Shell » se cherche d'abord dans le registre de l'utilisateur, où tout programme peut le détourner.</summary>
    [Fact]
    public void Aucun_composant_de_Windows_ne_se_demande_par_son_nom()
    {
        var fautes = Directory.EnumerateFiles(Path.Combine(Depot(), "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(@"\obj\") && !f.Contains(@"\bin\") && File.ReadAllText(f).Contains("GetTypeFromProgID", StringComparison.Ordinal));
        Assert.Empty(fautes.Select(Path.GetFileName));
    }

    [Fact]
    public void Les_composants_de_Windows_repondent_a_leur_identifiant()
    {
        Assert.NotNull((object)ComposantsWindows.Planificateur().GetFolder(@"\"));
        Assert.NotNull((object)ComposantsWindows.Raccourcis().SpecialFolders);
        Assert.NotNull((object)ComposantsWindows.Explorateur().NameSpace(0));
        Assert.True((int)ComposantsWindows.PareFeu().CurrentProfileTypes > 0);
        Assert.NotNull((object)ComposantsWindows.SessionWindowsUpdate().CreateUpdateSearcher());
        Assert.Equal(0, (int)ComposantsWindows.LotWindowsUpdate().Count);
    }

    // --- Installateur ---

    private static MemoryStream Archive(string nom, string contenu)
    {
        var flux = new MemoryStream();
        using (var zip = new ZipArchive(flux, ZipArchiveMode.Create, leaveOpen: true))
        using (var e = new StreamWriter(zip.CreateEntry(nom).Open()))
            e.Write(contenu);
        flux.Position = 0;
        return flux;
    }

    [Fact]
    public void Le_lanceur_que_Windows_va_ouvrir_ne_se_remplace_pas_pendant_la_question()
    {
        var installateur = Encoding.UTF8.GetBytes("installateur");
        var relais = Relais.Preparer(Archive("Hygie.Lanceur.exe", "lanceur"), installateur, _bac)!;
        Assert.Equal("lanceur", File.ReadAllText(relais.Lanceur));
        Assert.ThrowsAny<IOException>(() => File.WriteAllText(relais.Lanceur, "piège"));
        Assert.ThrowsAny<IOException>(() => File.Delete(relais.Lanceur));
        Assert.ThrowsAny<IOException>(() => Directory.Move(Path.GetDirectoryName(relais.Lanceur)!, Path.Combine(_bac, "ailleurs")));

        Assert.StartsWith("--installer \"", relais.Arguments);
        Assert.EndsWith(" " + Convert.ToHexString(SHA256.HashData(installateur)), relais.Arguments);
        Assert.Equal(installateur, File.ReadAllBytes(relais.Arguments.Split('"')[1]));

        relais.Dispose();
        Assert.False(Directory.Exists(Path.GetDirectoryName(relais.Lanceur)));
    }

    [Fact]
    public void Sans_lanceur_dans_l_archive_l_installateur_se_debrouille_seul() => Assert.Null(Relais.Preparer(Archive("Hygie.exe", ""), [], _bac));

    // --- Variables d'environnement ---

    [Theory]
    [InlineData("APPDOMAIN_MANAGER_ASM")]
    [InlineData("JAVA_TOOL_OPTIONS")]
    [InlineData("NODE_OPTIONS")]
    [InlineData("PYTHONPATH")]
    [InlineData("QT_PLUGIN_PATH")]
    [InlineData("see_mask_nozonechecks")]
    public void Les_moteurs_des_installateurs_perdent_aussi_leurs_variables(string nom) => Assert.True(VariablesPiegees.EstPiegeuse(nom));

    [Fact]
    public void Les_dossiers_de_Windows_ne_se_lisent_pas_dans_les_variables()
    {
        var avant = Environment.GetEnvironmentVariable("ProgramFiles");
        var programmes = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        try
        {
            Environment.SetEnvironmentVariable("ProgramFiles", _bac);
            var corrections = VariablesPiegees.Corriger([]).ToDictionary(c => c.Nom, c => c.Valeur);
            Assert.Equal(programmes, corrections["ProgramFiles"]);
            Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), corrections["ProgramData"]);
            Assert.Contains(".EXE", corrections["PATHEXT"]);
            Assert.Contains(@"\WindowsPowerShell\v1.0\Modules", corrections["PSModulePath"]);
            Assert.DoesNotContain(_bac, corrections["PSModulePath"]);
            Assert.DoesNotContain("%ProgramFiles%", corrections["PSModulePath"], StringComparison.OrdinalIgnoreCase);
        }
        finally { Environment.SetEnvironmentVariable("ProgramFiles", avant); }
    }

    // --- Dossiers échangés ---

    [Fact]
    public void Un_dossier_de_travail_s_efface_sans_suivre_ce_qu_on_y_a_glisse()
    {
        var travail = Directory.CreateDirectory(Path.Combine(_bac, "travail", "sous")).Parent!.FullName;
        var fige = Path.Combine(travail, "sous", "fige.txt");
        File.WriteAllText(fige, "");
        File.SetAttributes(fige, FileAttributes.ReadOnly | FileAttributes.Hidden);
        Assert.True(ExplorateurFichiers.SupprimerDossier(travail));
        Assert.False(Directory.Exists(travail));

        Directory.CreateDirectory(travail);
        Lien(@"travail\lien");
        Assert.False(ExplorateurFichiers.SupprimerDossier(travail));
        Assert.False(ExplorateurFichiers.SupprimerDossier(Lien("echange")));
        // Atteint à travers le lien, un vrai sous-dossier reste lui aussi.
        Directory.CreateDirectory(Path.Combine(_victime, "sous"));
        Assert.False(ExplorateurFichiers.SupprimerDossier(Path.Combine(_bac, "echange", "sous")));
        Assert.True(Directory.Exists(Path.Combine(_victime, "sous")));
        Assert.Equal("intact", File.ReadAllText(Path.Combine(_victime, "important.dll")));
    }

    [Fact]
    public void Verrouiller_un_dossier_echange_ne_verrouille_pas_celui_ou_il_mene()
    {
        var gestionnaire = new GestionnaireProtection(Path.Combine(_bac, "etat", "protection.json"));
        gestionnaire.DefinirMotDePasse("cheval-batterie");
        var secret = Directory.CreateDirectory(Path.Combine(_bac, "secret")).FullName;
        try
        {
            gestionnaire.Proteger(secret, masquer: false, verrouiller: true);
            var dossier = Assert.Single(gestionnaire.Dossiers);
            gestionnaire.Ouvrir(dossier);
            Directory.Delete(secret);
            Lien("secret");

            Assert.Throws<InvalidOperationException>(() => gestionnaire.Refermer(dossier));
            Assert.Throws<InvalidOperationException>(() => gestionnaire.Proteger(Lien("autre"), masquer: true, verrouiller: true));
            Assert.False(GestionnaireProtection.EstVerrouille(_victime));
            Assert.False(File.GetAttributes(_victime).HasFlag(FileAttributes.Hidden));
        }
        finally
        {
            foreach (var d in new[] { _victime, secret }.Where(d => Directory.Exists(d) && GestionnaireProtection.EstVerrouille(d)))
                GestionnaireProtection.Verrouiller(d, false);
        }
    }

    [Fact]
    public void Les_outils_de_Windows_ecrivent_dans_un_dossier_que_seul_un_administrateur_change()
    {
        const int EcrireOuRetirer = 0x2 | 0x4 | 0x40 | 0x10000 | 0x40000 | 0x80000;
        Assert.True(Emplacement.DroitsSurs(DossierReserve.Droits(), EcrireOuRetirer));
        // Le navigateur, lui, doit pouvoir y lire le rapport de la batterie.
        Assert.Contains(DossierReserve.Droits().GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier)).Cast<FileSystemAccessRule>(),
            r => r.IdentityReference.Value == "S-1-5-32-545" && r.FileSystemRights.HasFlag(FileSystemRights.Read));

        var dossier = DossierReserve.Creer("hygie-essai-");
        try { Assert.Equal(!Privileges.EstAdministrateur(), Emplacement.AccueilleDesFichiers(dossier)); }
        finally { Directory.Delete(dossier); }
    }

    // --- Fichiers trafiqués ---

    /// <summary>Windows prend un retour chariot seul pour une fin de ligne : la clé qui le suit serait écrite sans avoir été montrée.</summary>
    [Fact]
    public void Une_cle_cachee_dans_une_sauvegarde_se_voit()
    {
        const string Debut = "Windows Registry Editor Version 5.00\r\n\r\n[HKEY_CURRENT_USER\\Software\\X]\r\n\"a\"=\"b\"";
        const string Cachee = "[HKEY_LOCAL_MACHINE\\Software\\Y]";
        var retour = Restauration.Lire(Ecrit("retour.reg", Debut + "\r" + Cachee + "\r"))!;
        Assert.True(retour.NecessiteAdmin);
        Assert.Contains(retour.Detail, c => c.Contains(@"Software\Y", StringComparison.Ordinal));

        var nul = Restauration.Lire(Ecrit("nul.reg", Debut + "\r\n\0" + Cachee + "\r\n"))!;
        Assert.True(nul.NecessiteAdmin);

        // « FF FE 00 00 » : .NET y lirait de l'UTF-32, Windows de l'UTF-16.
        var fichier = Path.Combine(_bac, "codage.reg");
        File.WriteAllBytes(fichier, [0xFF, 0xFE, 0, 0, .. Encoding.Unicode.GetBytes("\r\n" + Debut + "\r\n" + Cachee + "\r\n")]);
        Assert.True(Restauration.Lire(fichier)!.NecessiteAdmin);

        Assert.False(Restauration.Lire(Ecrit("saine.reg", Debut + "\r\n"))!.NecessiteAdmin);
    }

    [Theory]
    [InlineData("""{"Sel":"pas du base64 !","Empreinte":"AAAA","Iterations":600000,"Dossiers":[]}""")]
    [InlineData("""{"Sel":"AAAAAAAAAAAAAAAAAAAAAA==","Empreinte":"AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=","Iterations":0,"Dossiers":[]}""")]
    [InlineData("""{"Sel":"AAAAAAAAAAAAAAAAAAAAAA==","Empreinte":"AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=","Iterations":2147483647,"Dossiers":[]}""")]
    [InlineData("""{"Sel":"AAAAAAAAAAAAAAAAAAAAAA==","Empreinte":"AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=","Iterations":600000,"Dossiers":[null]}""")]
    public void Un_fichier_de_protection_trafique_est_dit_abime(string json)
    {
        var gestionnaire = new GestionnaireProtection(Ecrit("protection.json", json));
        Assert.False(gestionnaire.EstConfigure);
        Assert.NotNull(gestionnaire.Avarie);
    }

    [Fact]
    public void Un_carnet_ou_des_reglages_troues_se_lisent_quand_meme()
    {
        var carnet = CarnetPc.Lire(Ecrit("carnet.json", """{"Machine":"PC","Logiciels":[null,{"Nom":"7-Zip"},{"Id":"x"}],"Reglages":[null,"a"],"Dossiers":[null,{"Nom":"Images"}],"Exclusions":[null]}"""))!;
        Assert.Equal(new LogicielCarnet("7-Zip", "", "", ""), Assert.Single(carnet.Logiciels));
        Assert.False(carnet.Logiciels[0].VientSeul);
        Assert.Equal(["a"], carnet.Reglages);
        Assert.Empty(carnet.Dossiers);
        Assert.Empty(carnet.Exclusions);

        var avant = Preferences.Fichier;
        try
        {
            Preferences.Fichier = Ecrit("preferences.json", """{"PaquetsPlanifies":null,"CasesNettoyage":null,"DossiersSurveilles":[null,"C:\\x"],"Sauvegarde":{"Dossiers":null,"Volume":null}}""");
            var lues = Preferences.Lire();
            Assert.Empty(lues.PaquetsPlanifies);
            Assert.Empty(lues.CasesNettoyage);
            Assert.Equal([@"C:\x"], lues.DossiersSurveilles);
            Assert.Empty(lues.Sauvegarde!.Dossiers);
            Assert.Equal("", lues.Sauvegarde.Volume);
        }
        finally { Preferences.Fichier = avant; }
    }

    // --- Réseau ---

    /// <summary>Un début de réponse, puis la même lettre pour toujours.</summary>
    private sealed class SansFin(string debut) : MemoryStream(Encoding.UTF8.GetBytes(debut))
    {
        public long Servis { get; private set; }

        public override ValueTask<int> ReadAsync(Memory<byte> tampon, CancellationToken jeton = default)
        {
            int lus = Read(tampon.Span);
            if (lus == 0)
            {
                Assert.True(Servis < 1L << 30, "Rien n'arrête la lecture.");
                tampon.Span.Fill((byte)'a');
                lus = tampon.Length;
            }
            Servis += lus;
            return ValueTask.FromResult(lus);
        }
    }

    [Fact]
    public async Task Une_faille_sans_fin_ne_remplit_pas_la_memoire()
    {
        var source = new SansFin("""{"vulnerabilities":[{"texte":" """);
        await Assert.ThrowsAsync<InvalidDataException>(async () =>
        {
            await foreach (var d in BaseFailles.ElementsAsync(source, "vulnerabilities"))
                d.Dispose();
        });
        Assert.True(source.Servis <= BaseFailles.ElementMax + (1 << 20));
    }

    [Theory]
    [InlineData("www.nvidia.com", true)]
    [InlineData("nvidia.com", true)]
    [InlineData("pas-nvidia.com", false)]
    [InlineData("nvidia.com.exemple", false)]
    public void Une_page_de_pilote_ne_vient_que_de_son_fabricant(string hote, bool gardee)
    {
        var page = PilotesMateriel.ReponseNvidia("""{"IDS":[{"downloadInfo":{"Version":"1.0","DetailsURL":"https://HOTE/x"}}]}""".Replace("HOTE", hote))!.Value.Page;
        Assert.Equal(gardee, page is not null);
    }

    // --- Chaîne de fabrication ---

    /// <summary>Une étiquette comme « v7 » se déplace : qui prend le compte de l'action choisit ce que nos flux exécutent.</summary>
    [Fact]
    public void Les_actions_de_GitHub_sont_figees_par_leur_empreinte()
    {
        var usages = Directory.EnumerateFiles(Path.Combine(Depot(), ".github", "workflows"), "*.yml").SelectMany(File.ReadLines).Where(l => l.Contains("uses:", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(usages);
        Assert.All(usages, l => Assert.Matches(Figee(), l));
    }

    [GeneratedRegex(@"uses: [\w./-]+@[0-9a-f]{40} # v\d")]
    private static partial Regex Figee();
}
