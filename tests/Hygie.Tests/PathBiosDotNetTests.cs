using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Registre;
using Hygie.Coeur.Securite;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.Tests;

/// <summary>Version 1.26 : les dossiers disparus du PATH, l'âge du BIOS, et qui se sert d'un moteur .NET abandonné.</summary>
[Collection("Sauvegardes")]
public sealed class PathBiosDotNetTests : IDisposable
{
    private static readonly DateTime Maintenant = new(2026, 12, 18);
    private readonly string _cheminCle = @"Software\Hygie.Tests\" + Guid.NewGuid().ToString("N");
    private readonly string _bac = Path.Combine(Path.GetTempPath(), "Hygie.Tests", Guid.NewGuid().ToString("N"));
    private readonly string _ancienDossier = Sauvegardes.Dossier;
    private readonly RegistryKey _utilisateur;

    public PathBiosDotNetTests()
    {
        Directory.CreateDirectory(_bac);
        Sauvegardes.Dossier = Path.Combine(_bac, "sauvegardes");
        _utilisateur = Registry.CurrentUser.CreateSubKey(_cheminCle);
    }

    public void Dispose()
    {
        Sauvegardes.Dossier = _ancienDossier;
        _utilisateur.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_cheminCle, throwOnMissingSubKey: false);
        Directory.Delete(_bac, recursive: true);
    }

    // --- Dossiers disparus du PATH ---

    private void EcrirePath(string path, RegistryValueKind genre = RegistryValueKind.ExpandString)
    {
        using var k = _utilisateur.CreateSubKey("Environment");
        k.SetValue("Path", path, genre);
    }

    private string LirePath()
    {
        using var k = _utilisateur.OpenSubKey("Environment")!;
        return (string)k.GetValue("Path", null, RegistryValueOptions.DoNotExpandEnvironmentNames)!;
    }

    [Fact]
    public void Seul_le_dossier_disparu_quitte_le_PATH()
    {
        var present = Directory.CreateDirectory(Path.Combine(_bac, "outil-2.0")).FullName;
        var parti = Path.Combine(_bac, "outil-1.0");
        var outils = Path.Combine(_bac, ".dotnet", "tools");
        EcrirePath($"{present};{parti}\\;%HYGIE_INCONNUE%\\bin;{outils};;{parti}");

        var trouvees = NettoyageRegistre.DossiersDisparus(_utilisateur).ToList();
        var entree = Assert.Single(trouvees);
        Assert.Equal((NettoyageRegistre.DossiersDuPath, parti), (entree.Famille, entree.Cible));
        Assert.EndsWith($@"Environment → Path : {parti}\", entree.Emplacement, StringComparison.Ordinal);

        var bilan = NettoyageRegistre.Retirer(trouvees);
        Assert.Equal((1, 0), (bilan.Retirees, bilan.Laissees));
        // Les variables restent écrites telles quelles, le dossier pas encore créé de .NET aussi, et le genre ne change pas.
        Assert.Equal($"{present};%HYGIE_INCONNUE%\\bin;{outils};", LirePath());
        using (var k = _utilisateur.OpenSubKey("Environment")!)
            Assert.Equal(RegistryValueKind.ExpandString, k.GetValueKind("Path"));
        // La sauvegarde garde le PATH d'avant, une seule fois.
        var sauvegarde = File.ReadAllText(Assert.Single(bilan.Sauvegardes));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(sauvegarde, "\"Path\"=", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
    }

    [Fact]
    public void Un_PATH_en_texte_simple_le_reste()
    {
        EcrirePath(Path.Combine(_bac, "parti"), RegistryValueKind.String);
        NettoyageRegistre.Retirer(NettoyageRegistre.DossiersDisparus(_utilisateur).ToList());
        using var k = _utilisateur.OpenSubKey("Environment")!;
        Assert.Equal(RegistryValueKind.String, k.GetValueKind("Path"));
        Assert.Equal("", LirePath());
    }

    [Fact]
    public void Un_lecteur_absent_ou_le_dossier_de_Windows_ne_sont_jamais_disparus()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        EcrirePath($@"{windows}\Hygie-n-existe-pas;\\serveur\partage\bin;Q:\outils;relatif\bin");
        Assert.Empty(NettoyageRegistre.DossiersDisparus(_utilisateur));
    }

    [Fact]
    public void Sans_PATH_rien_a_retirer() => Assert.Empty(NettoyageRegistre.DossiersDisparus(_utilisateur));

    [Theory]
    [InlineData(@"C:\a;C:\b\;C:\c", @"C:\b", @"C:\a;C:\c")]
    [InlineData(@"C:\a; C:\B ;C:\c", @"c:\b\", @"C:\a;C:\c")]
    [InlineData(@"%USERPROFILE%\x;;C:\y", @"%USERPROFILE%\x", @";C:\y")]
    public void Un_morceau_part_sans_toucher_aux_autres(string liste, string morceau, string attendu) =>
        Assert.Equal(attendu, NettoyageRegistre.SansMorceau(liste, morceau));

    [Fact]
    public void La_famille_du_PATH_se_montre_dans_la_page() => Assert.Contains(NettoyageRegistre.DossiersDuPath, NettoyageRegistre.Familles);

    // --- BIOS ---

    private static CarteMere Gigabyte(DateTime? date) => new("Gigabyte Technology Co., Ltd.", "Z790 EXEMPLE PRO", "Gigabyte Technology Co., Ltd.", "Z790 EXEMPLE PRO", "F12", date);

    [Fact]
    public void Un_vieux_BIOS_dit_ou_chercher_le_suivant()
    {
        var point = Bios.Juger(Gigabyte(new(2024, 4, 5)), Maintenant)!;
        Assert.Equal(Niveau.Information, point.Niveau);
        Assert.StartsWith("Version F12, du 5 avril 2024.", point.Detail, StringComparison.Ordinal);
        Assert.Contains("regarde si Gigabyte en propose un plus récent pour Z790 EXEMPLE PRO.", point.Detail, StringComparison.Ordinal);
        Assert.Equal(("https://www.gigabyte.com/Support", "Site de Gigabyte"), (point.Lien, point.Libelle));
        // Rien du PC ne part sur Internet : le lien ne porte pas le modèle.
        Assert.DoesNotContain("Z790", point.Lien, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Un_BIOS_recent_va_bien() => Assert.Equal(Niveau.Bon, Bios.Juger(Gigabyte(new(2026, 6, 1)), Maintenant)!.Niveau);

    [Fact]
    public void Un_PC_de_marque_se_cherche_sous_son_nom()
    {
        var point = Bios.Juger(new("Dell Inc.", "Latitude 5420", "Dell Inc.", "0K0XN3", "1.30.0", new(2023, 5, 2)), Maintenant)!;
        Assert.Contains("Dell en propose un plus récent pour Latitude 5420.", point.Detail, StringComparison.Ordinal);
        Assert.Equal("https://www.dell.com/support/home", point.Lien);
        var hp = Bios.Juger(new("HP", "HP Pavilion Laptop 15", "HP", "8603", "F.20", new(2022, 1, 1)), Maintenant)!;
        Assert.Equal("Site de HP", hp.Libelle);
    }

    [Fact]
    public void Une_carte_inconnue_garde_son_nom_sans_lien()
    {
        var point = Bios.Juger(new("To Be Filled By O.E.M.", "To Be Filled By O.E.M.", "Contoso", "CX-1", "1.0", new(2020, 1, 1)), Maintenant)!;
        Assert.Contains("regarde si Contoso en propose un plus récent pour CX-1.", point.Detail, StringComparison.Ordinal);
        Assert.Equal(("", ""), (point.Lien, point.Libelle));
    }

    [Fact]
    public void Une_machine_virtuelle_ou_un_BIOS_sans_date_ne_disent_rien()
    {
        Assert.Null(Bios.Juger(new("Microsoft Corporation", "Virtual Machine", "Microsoft Corporation", "Virtual Machine", "Hyper-V UEFI", new(2020, 1, 1)), Maintenant));
        Assert.Null(Bios.Juger(new("innotek GmbH", "VirtualBox", "Oracle Corporation", "VirtualBox", "VirtualBox", new(2006, 12, 1)), Maintenant));
        Assert.Null(Bios.Juger(Gigabyte(null), Maintenant));
        Assert.Null(Bios.Juger(null, Maintenant));
    }

    [Fact]
    public void Ce_PC_donne_la_date_de_son_BIOS()
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        Assert.NotNull(Bios.Lire(machine)?.Date);
    }

    // --- Moteurs .NET ---

    [Theory]
    [InlineData("""{"runtimeOptions":{"tfm":"net8.0","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}""", "net8")]
    [InlineData("""{"runtimeOptions":{"frameworks":[{"name":"Microsoft.NETCore.App","version":"8.0.0"},{"name":"Microsoft.AspNetCore.App","version":"8.0.0"}]}}""", "net8 asp8")]
    [InlineData("""{"runtimeOptions":{"framework":{"name":"Microsoft.WindowsDesktop.App","version":"6.0.0"}}}""", "net6")]
    [InlineData("""{"runtimeOptions":{"includedFrameworks":[{"name":"Microsoft.NETCore.App","version":"8.0.3"}]}}""", "")]
    [InlineData("""{"runtimeOptions":{"rollForward":"LatestMajor","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}""", "")]
    [InlineData("""{"runtimeOptions":{"rollForward":"Minor","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}""", "net8")]
    [InlineData("{ // commentaire\n \"runtimeOptions\": { \"framework\": { \"name\": \"Microsoft.NETCore.App\", \"version\": \"7.0.0\" }, }, }", "net7")]
    [InlineData("""{"runtimeOptions":{"framework":{"name":"Microsoft.NETCore.App","version":"2.1.0"}}}""", "")]
    [InlineData("pas du json", "")]
    [InlineData("[]", "")]
    public void Un_programme_dit_de_quel_moteur_il_a_besoin(string json, string attendu) =>
        Assert.Equal(attendu, string.Join(' ', UsagesDotNet.Demandes(json).Select(m => $"{(m.AspNet ? "asp" : "net")}{m.Majeur}")));

    private void Programme(string relatif, string framework)
    {
        var chemin = Path.Combine(_bac, "racine", relatif);
        Directory.CreateDirectory(Path.GetDirectoryName(chemin)!);
        File.WriteAllText(chemin, "{\"runtimeOptions\":{" + framework + "}}");
    }

    [Fact]
    public void Les_programmes_se_rangent_par_moteur()
    {
        Programme(@"Outil\bin\outil.runtimeconfig.json", """ "framework":{"name":"Microsoft.WindowsDesktop.App","version":"8.0.0"} """);
        Programme(@"Web\web.runtimeconfig.json", """ "frameworks":[{"name":"Microsoft.NETCore.App","version":"8.0.0"},{"name":"Microsoft.AspNetCore.App","version":"8.0.0"}] """);
        Programme(@"Web\aide.runtimeconfig.json", """ "framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"} """);
        Programme(@"Autonome\a.runtimeconfig.json", """ "includedFrameworks":[{"name":"Microsoft.NETCore.App","version":"8.0.0"}] """);
        Programme(@"dotnet\sdk\8.0.100\dotnet.runtimeconfig.json", """ "framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"} """);
        Programme(@"Profond\1\2\3\4\5\6\p.runtimeconfig.json", """ "framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"} """);

        var usages = UsagesDotNet.Lire([Path.Combine(_bac, "racine"), Path.Combine(_bac, "absente")]);
        Assert.Equal(["Outil", "Web"], usages[new(false, 8)]);
        Assert.Equal(["Web"], usages[new(true, 8)]);
        Assert.Equal(2, usages.Count);
    }

    [Theory]
    [InlineData(".NET 8.0.22", false, 8)]
    [InlineData("ASP.NET Core 9.0.11", true, 9)]
    [InlineData(".NET Core 3.1.32", false, 3)]
    public void Une_ligne_des_fins_de_suivi_designe_un_moteur(string nom, bool asp, int majeur) => Assert.Equal(new MoteurDotNet(asp, majeur), UsagesDotNet.Designe(nom));

    [Fact]
    public void Un_autre_logiciel_ne_designe_aucun_moteur() => Assert.Null(UsagesDotNet.Designe("Python 3.9.13 (64-bit)"));

    [Fact]
    public void Un_moteur_abandonne_dit_qui_s_en_sert()
    {
        var fin = new DateTime(2026, 11, 10);
        LogicielAbandonne[] abandonnes = [new(".NET 8.0.22", fin, "?"), new("ASP.NET Core 8.0.22", fin, "?"), new("Python 3.9.13", fin, "Garde")];
        var usages = new Dictionary<MoteurDotNet, IReadOnlyList<string>> { [new(false, 8)] = ["Outil"], [new(true, 8)] = ["Web"], [new(false, 9)] = ["Neuf"] };

        var precis = FinsDeSuivi.Preciser(abandonnes, usages);
        Assert.StartsWith("Demandée par Outil et Web. Mets-les à jour", precis[0].Conseil, StringComparison.Ordinal);
        Assert.StartsWith("Demandée par Web. Mets-le à jour", precis[1].Conseil, StringComparison.Ordinal);
        Assert.Equal("Garde", precis[2].Conseil);
        Assert.StartsWith("Aucun programme rangé dans Program Files", FinsDeSuivi.Preciser(abandonnes, new Dictionary<MoteurDotNet, IReadOnlyList<string>>())[0].Conseil, StringComparison.Ordinal);
    }

    [Fact]
    public void Une_longue_liste_de_programmes_se_resume() =>
        Assert.StartsWith("Demandée par A, B, C et 3 autres.", UsagesDotNet.Conseil(["A", "B", "C", "D", "E", "F"]), StringComparison.Ordinal);

    [Fact]
    public void Office_abandonne_propose_aussi_des_suites_gratuites() =>
        Assert.Contains("ONLYOFFICE", Assert.Single(FinsDeSuivi.Chercher(["Microsoft Office Professionnel Plus 2016"], Maintenant)).Conseil, StringComparison.Ordinal);
}
