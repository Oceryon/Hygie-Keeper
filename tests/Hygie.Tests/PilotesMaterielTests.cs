using System.Net;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Pilotes;
using Hygie.Coeur.Securite;
using Microsoft.Win32;

namespace Hygie.Tests;

/// <summary>Version 1.27 : les pilotes du matériel et leur dernière version, les anciennes versions du magasin, la veille prolongée.</summary>
public sealed class PilotesMaterielTests
{
    private static readonly ContextePilotes SansCarte = new(null, null, null, true);

    private static PeripheriquePilote Peripherique(string nom, string classe, string fournisseur, string identifiant, string version = "1.0.0.0", string? materiel = null) =>
        new(nom, classe, fournisseur, version, new DateTime(2026, 3, 1), identifiant, materiel ?? identifiant);

    // --- Liste du matériel ---

    [Fact]
    public void Garde_le_materiel_branche_dont_le_pilote_ne_vient_pas_de_Windows()
    {
        var liste = PilotesMateriel.Regrouper(
        [
            Peripherique("Son Realtek", "MEDIA", "Realtek Semiconductor Corp.", @"HDAUDIO\FUNC_01&VEN_10EC&DEV_0256"),
            Peripherique("Souris", "HIDClass", "Microsoft", @"USB\VID_045E&PID_0001"),
            Peripherique("Écran", "MONITOR", "Exemple", @"DISPLAY\EXM0001"),
            Peripherique("Manette virtuelle", "HIDClass", "Exemple", @"SWD\EXEMPLE\1"),
            Peripherique("Composant", "SoftwareComponent", "Exemple", @"ROOT\EXEMPLE\0000"),
        ], SansCarte);
        Assert.Equal("Son Realtek", Assert.Single(liste).Materiel);
    }

    [Fact]
    public void Range_la_sortie_son_et_le_controleur_d_une_carte_graphique_avec_elle()
    {
        var liste = PilotesMateriel.Regrouper(
        [
            Peripherique("AMD Radeon RX 6600", "DISPLAY", "Advanced Micro Devices, Inc.", @"PCI\VEN_1002&DEV_73FF&SUBSYS_0001", "32.0.21000.1"),
            Peripherique("AMD High Definition Audio Device", "MEDIA", "Advanced Micro Devices", @"HDAUDIO\FUNC_01&VEN_1002&DEV_AA01"),
            Peripherique("High Definition Audio Bus", "System", "AMD", @"PCI\VEN_1002&DEV_AB28"),
            Peripherique("NVIDIA High Definition Audio", "MEDIA", "NVIDIA Corporation", @"HDAUDIO\FUNC_01&VEN_10DE&DEV_0001"),
        ], SansCarte with { RadeonSoftware = "25.6.1" });
        var carte = Assert.Single(liste);
        Assert.Equal(FamillePilote.Graphique, carte.Famille);
        Assert.Equal("AMD Software 25.6.1", carte.VersionCommerciale);
        Assert.EndsWith("radeon-rx-6000-series/amd-radeon-rx-6600.html", carte.Page!.Adresse);
    }

    [Fact]
    public void Reunit_le_chipset_en_une_ligne_avec_la_version_du_programme_d_AMD()
    {
        var carte = new CarteMere("Micro-Star International Co., Ltd.", "MS-7E26", "Micro-Star International Co., Ltd.", "B650 EXEMPLE (MS-7E26)", "1.A0", new DateTime(2026, 1, 1));
        var liste = PilotesMateriel.Regrouper(
        [
            Peripherique("AMD GPIO Controller", "System", "Advanced Micro Devices, Inc", @"ACPI\AMDI0030\0", "2.2.0.130"),
            Peripherique("AMD SMBUS", "System", "Advanced Micro Devices, Inc", @"PCI\VEN_1022&DEV_790B", "5.12.0.44"),
            Peripherique("AMD PSP 11.0 Device", "SecurityDevices", "Advanced Micro Devices Inc.", @"PCI\VEN_1022&DEV_1649", "5.40.0.0"),
        ], new(carte, null, "7.01.08.129", true));
        var chipset = Assert.Single(liste);
        Assert.Equal("Chipset AMD B650", chipset.Materiel);
        Assert.Equal("7.01.08.129", chipset.Version);
        Assert.Equal("AMD Chipset Software", chipset.VersionCommerciale);
        Assert.Null(chipset.Catalogue);
        Assert.EndsWith("/chipsets/am5/b650.html", chipset.Page!.Adresse);
    }

    [Fact]
    public void Sans_le_programme_d_AMD_le_chipset_compte_ses_pilotes()
    {
        var liste = PilotesMateriel.Regrouper(
        [
            Peripherique("AMD GPIO Controller", "System", "Advanced Micro Devices, Inc", @"ACPI\AMDI0030\0", "2.2.0.130"),
            Peripherique("AMD SMBUS", "System", "Advanced Micro Devices, Inc", @"PCI\VEN_1022&DEV_790B", "5.12.0.44"),
            Peripherique("Intel Serial IO", "System", "Intel Corporation", @"PCI\VEN_8086&DEV_A0E8", "30.100.0.1"),
        ], SansCarte);
        Assert.Equal(["Chipset AMD", "Chipset Intel"], liste.Select(l => l.Materiel));
        Assert.Equal("2 pilotes", liste[0].Version);
        Assert.Contains("19347", liste[1].Page!.Adresse);
    }

    [Theory]
    [InlineData("Intel(R) Wi-Fi 6 AX201 160MHz", "NET", FamillePilote.WiFi)]
    [InlineData("Killer(R) Wireless-AC 1550", "NET", FamillePilote.WiFi)]
    [InlineData("Realtek PCIe 2.5GbE Family Controller", "NET", FamillePilote.Reseau)]
    [InlineData("Intel(R) Wireless Bluetooth(R)", "Bluetooth", FamillePilote.Bluetooth)]
    [InlineData("Contrôleur RAID", "SCSIAdapter", FamillePilote.Stockage)]
    [InlineData("Lecteur de cartes", "USB", FamillePilote.Autre)]
    public void Range_chaque_materiel_dans_sa_famille(string nom, string classe, FamillePilote attendue) =>
        Assert.Equal(attendue, PilotesMateriel.Famille(Peripherique(nom, classe, "Exemple", @"PCI\VEN_FFFF")));

    [Theory]
    [InlineData("Intel(R) Wi-Fi 6 AX201 160MHz", "NET", "Intel Corporation", @"PCI\VEN_8086&DEV_06F0", "19351")]
    [InlineData("Killer(R) Wi-Fi 6E AX1675x", "NET", "Rivet Networks", @"PCI\VEN_8086&DEV_51F1", "19351")]
    [InlineData("Intel(R) Wireless Bluetooth(R)", "Bluetooth", "Intel Corporation", @"USB\VID_8087&PID_0026", "18649")]
    [InlineData("Intel(R) Ethernet Controller I226-V", "NET", "Intel", @"PCI\VEN_8086&DEV_125C", "15084")]
    [InlineData("Realtek PCIe 2.5GbE Family Controller", "NET", "Realtek", @"PCI\VEN_10EC&DEV_8125", "cate_id=584")]
    [InlineData("Intel(R) Iris(R) Xe Graphics", "DISPLAY", "Intel Corporation", @"PCI\VEN_8086&DEV_9A49", "785597")]
    [InlineData("NVIDIA GeForce RTX 4060", "DISPLAY", "NVIDIA", @"PCI\VEN_10DE&DEV_2882", "nvidia.com")]
    public void Donne_la_page_exacte_du_fabricant(string nom, string classe, string fournisseur, string id, string attendu)
    {
        var p = Peripherique(nom, classe, fournisseur, id);
        Assert.Contains(attendu, PilotesMateriel.Page(PilotesMateriel.Famille(p), p, SansCarte)!.Adresse);
    }

    [Fact]
    public void Le_son_soude_a_la_carte_se_cherche_chez_son_fabricant()
    {
        var p = Peripherique("Realtek High Definition Audio", "MEDIA", "Realtek Semiconductor Corp.", @"HDAUDIO\FUNC_01&VEN_10EC&DEV_0256");
        var carte = new CarteMere("ASUS", "System Product Name", "ASUSTeK COMPUTER INC.", "EXEMPLE X570-F", "2803", new DateTime(2025, 1, 1));
        var page = PilotesMateriel.Page(FamillePilote.Son, p, SansCarte with { Carte = carte })!;
        Assert.Equal("Site de Asus", page.Nom);
        Assert.Null(PilotesMateriel.Page(FamillePilote.Son, p, SansCarte));
    }

    [Fact]
    public void Un_PC_de_marque_se_cherche_sous_le_nom_du_PC()
    {
        Assert.Equal("Dell", Bios.Assistance(new("Dell Inc.", "Latitude Exemple", "Dell Inc.", "0ABCDE", "1.2.0", null))?.Nom);
        Assert.Equal("Gigabyte", Bios.Assistance(new("Gigabyte Technology Co., Ltd.", "To be filled by O.E.M.", "Gigabyte Technology Co., Ltd.", "Z790 EXEMPLE", "F1", null))?.Nom);
        Assert.Null(Bios.Assistance(new("Inconnu", "Boîte", "Inconnu", "Carte", "1", null)));
        Assert.Null(Bios.Assistance(null));
    }

    [Theory]
    [InlineData("AMD Radeon RX 7900 XTX", "radeon-rx-7000-series/amd-radeon-rx-7900-xtx.html")]
    [InlineData("AMD Radeon RX 9070 XT", "radeon-rx-9000-series/amd-radeon-rx-9070-xt.html")]
    [InlineData("AMD Radeon RX 6750 GRE", "radeon-rx-6000-series/amd-radeon-rx-6750-gre.html")]
    [InlineData("AMD Radeon RX 5500", "radeon-rx-5000-series/amd-radeon-rx-5500.html")]
    public void Construit_la_page_d_une_Radeon(string nom, string fin) => Assert.EndsWith(fin, PilotesMateriel.PageRadeon(nom));

    [Theory]
    [InlineData("AMD Radeon(TM) Graphics")]
    [InlineData("AMD Radeon RX 580")]
    [InlineData("AMD Radeon RX 7600M XT")]
    public void Pas_de_page_devinee_pour_un_autre_nom(string nom) => Assert.Null(PilotesMateriel.PageRadeon(nom));

    [Theory]
    [InlineData("X570 EXEMPLE", "am4/x570")]
    [InlineData("ROG STRIX X870E-E EXEMPLE", "am5/x870e")]
    [InlineData("A520M EXEMPLE", null)]
    [InlineData("Z790 EXEMPLE", null)]
    public void Trouve_le_chipset_AMD_dans_le_nom_de_la_carte(string modele, string? attendu)
    {
        var puce = PilotesMateriel.PuceAmd(new("", "", "", modele, "", null));
        var page = PilotesMateriel.PageChipsetAmd(puce);
        if (attendu is null)
            Assert.Null(page);
        else
            Assert.Contains(attendu, page);
    }

    [Theory]
    [InlineData("32.0.15.9147", "591.47")]
    [InlineData("31.0.15.5222", "552.22")]
    [InlineData("32.0.15.6094", "560.94")]
    [InlineData("32.0.101.9261", null)]
    [InlineData("10.18", null)]
    public void Traduit_la_version_d_un_pilote_NVIDIA(string windows, string? nvidia) => Assert.Equal(nvidia, PilotesMateriel.VersionNvidia(windows));

    [Fact]
    public void Raccourcit_l_identifiant_pour_le_catalogue()
    {
        Assert.Equal([@"PCI\VEN_8086&DEV_06F0&SUBSYS_00748086&REV_30", @"PCI\VEN_8086&DEV_06F0&SUBSYS_00748086", @"PCI\VEN_8086&DEV_06F0"],
            PilotesMateriel.Raccourcis(@"PCI\VEN_8086&DEV_06F0&SUBSYS_00748086&REV_30"));
        Assert.Equal([@"USB\VID_8087&PID_0026"], PilotesMateriel.Raccourcis(@"USB\VID_8087&PID_0026"));
    }

    // --- Catalogue de Microsoft et NVIDIA ---

    private static string LigneCatalogue(string version, string date, string produits) =>
        $"""<tr id="{Guid.NewGuid()}_R1"><td><input /></td><td><a>Exemple Driver Update ({version})</a></td><td>{produits}</td><td>Drivers (Networking)</td><td>{date}</td><td>{version}</td><td>23 MB</td></tr>""";

    private static readonly string Catalogue = "<table>"
        + LigneCatalogue("24.40.0.4", "4/12/2026", "Windows 11 Client, version 24H2 and later, Servicing Drivers")
        + LigneCatalogue("24.9.0.1", "1/5/2026", "Windows 11 Client, version 22H2 and later")
        + LigneCatalogue("24.90.0.1", "12/1/2026", "Windows 10, version 1809 and later, Servicing Drivers")
        + LigneCatalogue("n/a", "1/1/2025", "Windows 11 Client")
        + "</table>";

    [Fact]
    public void Lit_la_plus_recente_version_du_catalogue_pour_ce_Windows()
    {
        var onze = PilotesMateriel.Catalogue(Catalogue, windows11: true)!;
        Assert.Equal(("24.40.0.4", new DateTime(2026, 4, 12)), (onze.Version, onze.Date));
        Assert.Equal("24.90.0.1", PilotesMateriel.Catalogue(Catalogue, windows11: false)!.Version);
        Assert.Null(PilotesMateriel.Catalogue("<html>Aucun résultat</html>", true));
    }

    [Fact]
    public void Compare_les_versions_nombre_par_nombre()
    {
        Assert.True(PilotesMateriel.Comparer("24.40.0.4", "24.9.0.1", null, "x", null).PlusRecente);
        Assert.False(PilotesMateriel.Comparer("24.40.0.4", "24.40.0.4", null, "x", null).PlusRecente);
        Assert.False(PilotesMateriel.Comparer("10.74.1128.2024", "1168.28.1224.2025", null, "x", null).PlusRecente);
        Assert.False(PilotesMateriel.Comparer("n/a", "1.0", null, "x", null).PlusRecente);
    }

    private const string SeriesNvidia = """
        <?xml version="1.0" encoding="UTF-8"?><LookupValueSearch><LookupValues>
        <LookupValue><Name>GeForce RTX 40 Series (Notebooks)</Name><Value>129</Value></LookupValue>
        <LookupValue><Name>GeForce RTX 50 Series</Name><Value>131</Value></LookupValue>
        <LookupValue><Name>GeForce RTX 40 Series</Name><Value>127</Value></LookupValue>
        <LookupValue><Name>NVIDIA RTX Series</Name><Value>120</Value></LookupValue>
        </LookupValues></LookupValueSearch>
        """;

    private const string ProduitsNvidia = """
        <?xml version="1.0" encoding="UTF-8"?><LookupValueSearch><LookupValues>
        <LookupValue ParentID="127"><Name>NVIDIA GeForce RTX 4070</Name><Value>1007</Value></LookupValue>
        <LookupValue ParentID="127"><Name>NVIDIA GeForce RTX 4060</Name><Value>1015</Value></LookupValue>
        </LookupValues></LookupValueSearch>
        """;

    private const string ReponseNvidia = """
        {"Success":"1","IDS":[{"downloadInfo":{"Version":"621.47","ReleaseDateTime":"Tue Dec 01, 2026","DetailsURL":"https://www.nvidia.com/en-us/drivers/details/288950/"}}]}
        """;

    [Fact]
    public void Cherche_d_abord_la_serie_de_la_carte()
    {
        var series = PilotesMateriel.ListeNvidia(SeriesNvidia);
        Assert.Equal(127, PilotesMateriel.SeriesProbables(series, "NVIDIA GeForce RTX 4060").First().Id);
        Assert.Equal([129], PilotesMateriel.SeriesProbables(series, "NVIDIA GeForce RTX 4060 Laptop GPU").Select(s => s.Id));
        Assert.DoesNotContain(PilotesMateriel.SeriesProbables(series, "NVIDIA GeForce RTX 4060"), s => s.Id == 120);
    }

    [Fact]
    public void Lit_la_reponse_de_NVIDIA()
    {
        var reponse = PilotesMateriel.ReponseNvidia(ReponseNvidia)!.Value;
        Assert.Equal("621.47", reponse.Version);
        Assert.Equal(new DateTime(2026, 12, 1), reponse.Date);
        Assert.Equal("https://www.nvidia.com/en-us/drivers/details/288950/", reponse.Page);
        Assert.Null(PilotesMateriel.ReponseNvidia("""{"Success":"0","IDS":[]}"""));
        Assert.Null(PilotesMateriel.ReponseNvidia("""{"IDS":[{"downloadInfo":{"Version":"1.0","DetailsURL":"https://piege.exemple/"}}]}""")!.Value.Page);
    }

    private sealed class FauxReseau(Func<Uri, string?> repondre) : HttpMessageHandler
    {
        public List<Uri> Demandes { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage demande, CancellationToken jeton)
        {
            Demandes.Add(demande.RequestUri!);
            Assert.Equal("Hygie", demande.Headers.UserAgent.ToString());
            return Task.FromResult(repondre(demande.RequestUri!) is { } texte
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(texte) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private static PiloteMateriel Pilote(FamillePilote famille, string nom, string fournisseur, string version, string? id) =>
        new(famille, nom, fournisseur, version, null, null, id, null);

    [Fact]
    public async Task Le_catalogue_se_cherche_avec_un_identifiant_de_plus_en_plus_court()
    {
        using var reseau = new FauxReseau(u => Uri.UnescapeDataString(u.Query).EndsWith("DEV_06F0&SUBSYS_00748086") ? Catalogue : "<html></html>");
        using var client = PilotesMateriel.Client(reseau);
        var connue = await PilotesMateriel.ChercherAsync(Pilote(FamillePilote.WiFi, "Wi-Fi", "Intel", "24.9.0.1", @"PCI\VEN_8086&DEV_06F0&SUBSYS_00748086&REV_30"), client, windows11: true);
        Assert.Equal("24.40.0.4", connue!.Version);
        Assert.True(connue.PlusRecente);
        Assert.Equal("Catalogue Microsoft Update", connue.Source);
        Assert.Equal(2, reseau.Demandes.Count);
        Assert.All(reseau.Demandes, u => Assert.Equal("www.catalog.update.microsoft.com", u.Host));
    }

    [Fact]
    public async Task Une_carte_NVIDIA_se_demande_a_NVIDIA()
    {
        using var reseau = new FauxReseau(u => u.Query.Contains("TypeID=2") ? SeriesNvidia
            : u.Query.Contains("TypeID=3&ParentID=127") ? ProduitsNvidia
            : u.Query.Contains("TypeID=3") ? "<LookupValueSearch />"
            : u.Query.Contains("psid=127&pfid=1015&osID=135") ? ReponseNvidia
            : null);
        using var client = PilotesMateriel.Client(reseau);
        var carte = new PiloteMateriel(FamillePilote.Graphique, "NVIDIA GeForce RTX 4060", "NVIDIA", "32.0.15.9147", "GeForce 591.47", null, @"PCI\VEN_10DE&DEV_2882", null);
        var connue = await PilotesMateriel.ChercherAsync(carte, client, windows11: true);
        Assert.Equal("621.47", connue!.Version);
        Assert.True(connue.PlusRecente);
        Assert.Equal("NVIDIA", connue.Source);
        Assert.DoesNotContain(reseau.Demandes, u => u.Host.Contains("catalog"));
    }

    [Fact]
    public async Task Une_source_muette_ne_fait_pas_d_erreur()
    {
        using var reseau = new FauxReseau(_ => null);
        using var client = PilotesMateriel.Client(reseau);
        Assert.Null(await PilotesMateriel.ChercherAsync(Pilote(FamillePilote.Son, "Son", "Realtek", "6.0.1.1", @"HDAUDIO\FUNC_01&VEN_10EC&DEV_0256"), client, true));
        Assert.Null(await PilotesMateriel.ChercherAsync(Pilote(FamillePilote.Chipset, "Chipset AMD", "AMD", "1.0", null), client, true));
    }

    // --- Anciennes versions du magasin ---

    private const string Magasin = """
        Utilitaire Plug-and-Play Microsoft
        <?xml version="1.0" encoding="utf-8"?>
        <PnpUtil Version="10.0.26100" Command="/enum-drivers /format xml">
            <Driver DriverName="oem37.inf"><OriginalName>exemplegfx.inf</OriginalName><ProviderName>Exemple, Inc.</ProviderName><ClassName>SoftwareComponent</ClassName><DriverVersion>08/17/2026 32.0.31041.1004</DriverVersion></Driver>
            <Driver DriverName="oem62.inf"><OriginalName>exemplegfx.inf</OriginalName><ProviderName>Exemple, Inc.</ProviderName><ClassName>SoftwareComponent</ClassName><DriverVersion>12/13/2026 32.0.32031.5009</DriverVersion></Driver>
            <Driver DriverName="oem46.inf"><OriginalName>exemplegfx.inf</OriginalName><ProviderName>Exemple, Inc.</ProviderName><ClassName>SoftwareComponent</ClassName><DriverVersion>11/18/2026 32.0.32029.2010</DriverVersion></Driver>
            <Driver DriverName="oem6.inf"><OriginalName>disque.inf</OriginalName><ProviderName>Exemple</ProviderName><ClassName>SCSIAdapter</ClassName><DriverVersion>10/11/2026 10.0.22030.1</DriverVersion></Driver>
            <Driver DriverName="oem8.inf"><OriginalName>disque.inf</OriginalName><ProviderName>Exemple</ProviderName><ClassName>SCSIAdapter</ClassName><DriverVersion>11/13/2026 10.0.22030.1</DriverVersion></Driver>
            <Driver DriverName="oem20.inf"><OriginalName>bus.inf</OriginalName><ProviderName>Exemple</ProviderName><ClassName>System</ClassName><DriverVersion>08/21/2025 25.30.0.1</DriverVersion></Driver>
            <Driver DriverName="oem29.inf"><OriginalName>bus.inf</OriginalName><ProviderName>Exemple</ProviderName><ClassName>Extension</ClassName><DriverVersion>04/14/2026 26.20.0.1</DriverVersion></Driver>
            <Driver DriverName="oem19.inf"><OriginalName>manette.inf</OriginalName><ProviderName>Exemple</ProviderName><ClassName>System</ClassName><DriverVersion>03/21/2024 24.20.0.10</DriverVersion></Driver>
            <Driver DriverName="oem3.inf"><OriginalName>manette.inf</OriginalName><ProviderName>Exemple</ProviderName><ClassName>System</ClassName><DriverVersion>03/13/2026 26.10.0.1</DriverVersion></Driver>
            <Driver DriverName="piege.inf"><OriginalName>manette.inf</OriginalName><ProviderName>Exemple</ProviderName><ClassName>System</ClassName><DriverVersion>01/01/2020 1.0.0.0</DriverVersion></Driver>
            <Driver DriverName="oem99.inf"><OriginalName>seul.inf</OriginalName><ProviderName>Exemple</ProviderName><ClassName>Net</ClassName><DriverVersion>sans version</DriverVersion></Driver>
        </PnpUtil>
        """;

    private const string Peripheriques = """
        <?xml version="1.0" encoding="utf-8"?>
        <PnpUtil Version="10.0.26100" Command="/enum-devices /drivers /format xml">
            <Device InstanceId="ROOT\MANETTE\0000">
                <DeviceDescription>Contrôleur d'accès direct à la mémoire</DeviceDescription>
                <DriverName>oem19.inf</DriverName>
                <MatchingDrivers>
                    <DriverName DriverName="oem19.inf"><Status>Outranked/Installed</Status></DriverName>
                    <DriverName DriverName="oem3.inf"><Status>BestRanked</Status></DriverName>
                </MatchingDrivers>
            </Device>
            <Device InstanceId="PCI\EXEMPLE">
                <DriverName>oem99.inf</DriverName>
                <MatchingDrivers>
                    <DriverName DriverName="oem62.inf"><Status>BestRanked/Installed/Extension</Status></DriverName>
                    <DriverName DriverName="oem46.inf"><Status>Outranked/Extension</Status></DriverName>
                </MatchingDrivers>
            </Device>
        </PnpUtil>
        """;

    [Fact]
    public void Lit_le_magasin_de_pilotes_malgre_le_texte_qui_precede()
    {
        var paquets = AnciensPilotes.Paquets(Magasin);
        Assert.Equal(9, paquets.Count);
        var premier = paquets[0];
        Assert.Equal(("oem37.inf", "exemplegfx.inf", "Exemple, Inc.", "SoftwareComponent"), (premier.Publie, premier.Origine, premier.Fournisseur, premier.Classe));
        Assert.Equal(new Version(32, 0, 31041, 1004), premier.Version);
        Assert.Equal(new DateTime(2026, 8, 17), premier.Date);
    }

    [Fact]
    public void Repere_les_pilotes_dont_un_peripherique_se_sert()
    {
        var utilises = AnciensPilotes.Utilises(Peripheriques);
        Assert.Equal(["oem19.inf", "oem62.inf", "oem99.inf"], utilises.Order());
    }

    [Fact]
    public void Propose_les_anciennes_versions_sauf_la_plus_recente_et_celles_en_service()
    {
        var remplaces = AnciensPilotes.Remplaces(AnciensPilotes.Paquets(Magasin), AnciensPilotes.Utilises(Peripheriques));
        Assert.Equal(["oem6.inf", "oem37.inf", "oem46.inf"], remplaces.Select(r => r.Ancien.Publie));
        Assert.All(remplaces.Where(r => r.Ancien.Origine == "exemplegfx.inf"), r => Assert.Equal("oem62.inf", r.Remplacant.Publie));
        // À version égale, la date départage.
        Assert.Equal("oem8.inf", remplaces.Single(r => r.Ancien.Publie == "oem6.inf").Remplacant.Publie);
    }

    [Theory]
    [InlineData("08/17/2026 32.0.31041.1004", "2026-08-17", "32.0.31041.1004")]
    [InlineData("32.0.31041.1004", null, "32.0.31041.1004")]
    [InlineData("13/45/2026 1.2", null, "1.2")]
    [InlineData("", null, null)]
    public void Lit_la_date_et_la_version(string texte, string? date, string? version)
    {
        var (d, v) = AnciensPilotes.DateEtVersion(texte);
        Assert.Equal(date is null ? null : DateTime.Parse(date), d);
        Assert.Equal(version, v?.ToString());
    }

    [Fact]
    public async Task Refuse_un_nom_de_paquet_inattendu()
    {
        var piege = new PaquetPilote("oem1.inf & calc.exe", "x.inf", "x", "x", new Version(1, 0), null);
        await Assert.ThrowsAsync<ArgumentException>(() => AnciensPilotes.RetirerAsync(piege));
    }

    // --- Veille prolongée ---

    [Fact]
    public void Sans_demarrage_rapide_propose_de_couper_la_veille_prolongee()
    {
        var avis = VeilleProlongee.Juger(new(true, false, false, 13L << 30));
        Assert.Equal(ActionVeille.Desactiver, avis.Action);
        Assert.Contains("13", avis.Texte);
    }

    [Fact]
    public void Avec_le_demarrage_rapide_propose_de_reduire_le_fichier()
    {
        Assert.Equal(ActionVeille.Reduire, VeilleProlongee.Juger(new(true, false, true, 13L << 30)).Action);
        Assert.Equal(ActionVeille.Aucune, VeilleProlongee.Juger(new(true, true, true, 6L << 30)).Action);
        Assert.Equal(ActionVeille.Reactiver, VeilleProlongee.Juger(new(false, false, true, 0)).Action);
    }

    [Theory]
    [InlineData(ActionVeille.Reduire, "/hibernate /type reduced")]
    [InlineData(ActionVeille.Desactiver, "/hibernate off")]
    [InlineData(ActionVeille.Reactiver, "/hibernate on")]
    [InlineData(ActionVeille.Aucune, null)]
    public void Chaque_geste_a_sa_commande(ActionVeille action, string? arguments) => Assert.Equal(arguments, VeilleProlongee.Arguments(action));

    [Fact]
    public void Lit_l_etat_de_la_veille_dans_le_registre()
    {
        var chemin = @"Software\Hygie.Tests\" + Guid.NewGuid().ToString("N");
        var fichier = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".sys");
        try
        {
            using var machine = Registry.CurrentUser.CreateSubKey(chemin);
            File.WriteAllBytes(fichier, new byte[4096]);
            Assert.Equal(new EtatVeille(true, false, true, 4096), VeilleProlongee.Lire(machine, fichier));

            using (var power = machine.CreateSubKey(@"SYSTEM\CurrentControlSet\Control\Power"))
            {
                power.SetValue("HibernateEnabledDefault", 1);
                power.SetValue("HiberFileType", 1);
            }
            using (var demarrage = machine.CreateSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power"))
                demarrage.SetValue("HiberbootEnabled", 0);
            Assert.Equal(new EtatVeille(true, true, false, 4096), VeilleProlongee.Lire(machine, fichier));

            using (var power = machine.CreateSubKey(@"SYSTEM\CurrentControlSet\Control\Power"))
                power.SetValue("HibernateEnabled", 0);
            Assert.False(VeilleProlongee.Lire(machine, fichier).Active);
            File.Delete(fichier);
            Assert.Equal(0, VeilleProlongee.Lire(machine, fichier).Taille);
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(chemin, throwOnMissingSubKey: false);
            File.Delete(fichier);
        }
    }

    // --- Nettoyage ---

    [Fact]
    public void Les_fichiers_d_installation_des_pilotes_sont_proposes_sans_etre_coches()
    {
        var categorie = CatalogueNettoyage.Toutes().Single(c => c.Id == "installateurs-pilotes");
        Assert.False(categorie.CocheeParDefaut);
        Assert.True(categorie.NecessiteAdmin);
    }
}
