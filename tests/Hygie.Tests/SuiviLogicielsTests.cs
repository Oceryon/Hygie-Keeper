using Hygie.Coeur.Programmes;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

/// <summary>Ce que le passage planifié a le droit de toucher, et quand il s'abstient.</summary>
[Collection("Sauvegardes")]
public sealed class SuiviLogicielsTests : IDisposable
{
    private readonly string _bac = Directory.CreateTempSubdirectory("hygie-suivi-").FullName;
    private readonly string _ancien = MisesAJourPlanifiees.Journal;

    public SuiviLogicielsTests() => MisesAJourPlanifiees.Journal = Path.Combine(_bac, "maj.log");

    public void Dispose()
    {
        MisesAJourPlanifiees.Journal = _ancien;
        Directory.Delete(_bac, recursive: true);
    }

    private static MiseAJour Paquet(string id, string nom = "Bon", string version = "2") => new(nom, id, "1", version, "winget");

    private static async Task<(List<string> Demandes, BilanMisesAJour Bilan)> Passer(ChoixSuivi choix, IReadOnlyList<MiseAJour> liste,
        Func<MiseAJour, bool>? ouvert = null, Dictionary<string, EchecMiseAJour>? echecs = null, bool reussi = true)
    {
        var demandes = new List<string>();
        var bilan = await MisesAJourPlanifiees.ExecuterAsync(choix, () => Task.FromResult(liste), id =>
        {
            demandes.Add(id);
            return Task.FromResult(new ResultatMiseAJour(reussi, reussi ? 0 : 5, ""));
        }, ouvert, echecs);
        return (demandes, bilan);
    }

    [Fact]
    public async Task Tout_suivre_sauf_les_laisses_et_la_carte_mere()
    {
        MiseAJour[] liste = [Paquet("Editeur.A"), Paquet("Editeur.B"), Paquet("GIGABYTE.BIOS"), Paquet("Intel.Outil", "Intel Firmware Update"), Paquet("Microsoft.Edge"), Paquet("Oceryon.HygieKeeper"), Paquet("Editeur.Tronq…")];
        Assert.Equal(["Editeur.A"], (await Passer(new([], Tout: true, ["editeur.b"]), liste)).Demandes);
        // Choisi un par un, un outil de BIOS reste suivi.
        Assert.Equal(["Editeur.A", "GIGABYTE.BIOS"], (await Passer(new(["GIGABYTE.BIOS"], Tout: true, ["Editeur.B"]), liste)).Demandes);
        Assert.Equal(["Editeur.B"], (await Passer(new(["Editeur.B"], Tout: false, ["Editeur.B"]), liste)).Demandes);
    }

    [Fact]
    public async Task Un_logiciel_ouvert_attend_et_le_bilan_le_dit()
    {
        var (demandes, bilan) = await Passer(new([], Tout: true), [Paquet("E.A", "Ouvert"), Paquet("E.B", "Fermé")], p => p.Nom == "Ouvert");
        Assert.Equal(["E.B"], demandes);
        Assert.Equal("À jour : Fermé. Laissés parce qu'ils étaient ouverts : Ouvert.", bilan.Texte);
    }

    [Fact]
    public async Task Une_version_refusee_attend_une_semaine_pas_la_suivante()
    {
        var echecs = new Dictionary<string, EchecMiseAJour>();
        var choix = new ChoixSuivi(["E.A"]);
        Assert.Single((await Passer(choix, [Paquet("E.A")], echecs: echecs, reussi: false)).Demandes);
        Assert.Empty((await Passer(choix, [Paquet("E.A")], echecs: echecs)).Demandes);
        Assert.True(echecs["E.A"].TropTot(Paquet("E.A"), DateTime.Now.AddDays(6)));
        Assert.False(echecs["E.A"].TropTot(Paquet("E.A"), DateTime.Now.AddDays(7)));
        Assert.Single((await Passer(choix, [Paquet("E.A", version: "3")], echecs: echecs)).Demandes);
        Assert.Empty(echecs);
    }

    private static ProgrammeInstalle Programme(string nom, string? dossier) => new(nom, null, null, null, null, dossier, "x", PorteeInstallation.Machine, "c");

    [Theory]
    [InlineData(@"C:\Jeux\Atelier", @"C:\Jeux\Atelier\bin\a.exe", true)]
    [InlineData("\"C:\\Jeux\\Atelier\\\"", @"C:\Jeux\atelier\a.exe", true)]
    [InlineData(@"C:\Jeux\Atelier", @"C:\Jeux\Atelier 2\a.exe", false)]
    [InlineData(@"C:\", @"C:\Jeux\a.exe", false)]
    [InlineData(null, @"C:\Jeux\a.exe", false)]
    public void Ouvert_se_lit_au_dossier_d_installation(string? dossier, string enCours, bool attendu) =>
        Assert.Equal(attendu, ProgrammesOuverts.Est(Paquet("E.A", "Atelier"), [Programme("Autre", @"C:\Jeux"), Programme("Atelier", dossier)], [enCours]));

    [Fact]
    public void Un_dossier_commun_ne_dit_rien() =>
        Assert.False(ProgrammesOuverts.Est(Paquet("E.A", "Atelier"), [Programme("Atelier", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + "\\")],
            [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Autre", "a.exe")]));

    [Fact]
    public async Task Absent_seulement_si_winget_et_Windows_ne_le_voient_plus()
    {
        var absents = await SuivisAbsents.ChercherAsync(["BleachBit.BleachBit", "Discord.Discord", "Microsoft.DotNet.DesktopRuntime.8", "E.Muet", "E.Present"],
            id => Task.FromResult<bool?>(id switch { "E.Present" => true, "E.Muet" => null, _ => false }),
            ["Discord", "Microsoft Windows Desktop Runtime - 10.0.1 (x64)"]);
        Assert.Equal(["BleachBit.BleachBit", "Microsoft.DotNet.DesktopRuntime.8"], absents);
    }

    [Fact]
    public void L_attente_finit_quand_le_PC_est_libre_quand_on_renonce_ou_quand_c_est_trop_long()
    {
        int tours = 0;
        Assert.True(PcLibre.Attendre(TimeSpan.FromHours(4), _ => { tours++; return true; }, () => tours < 3));
        Assert.Equal(3, tours);
        Assert.False(PcLibre.Attendre(TimeSpan.FromHours(4), _ => false, () => true));
        var ecoule = TimeSpan.Zero;
        Assert.True(PcLibre.Attendre(TimeSpan.FromHours(4), p => { ecoule += p; return true; }, () => true, () => ecoule));
        Assert.Equal(TimeSpan.FromHours(4), ecoule);
    }

    [Fact]
    public void Un_passage_quotidien_se_lit_et_commence_au_prochain_creneau()
    {
        Assert.Equal((DayOfWeek.Sunday, 3, true), NettoyagePlanifie.Creneau(127, "2026-12-20T03:00:00"));
        var soir = new DateTime(2026, 12, 23, 21, 0, 0);
        Assert.Equal(new DateTime(2026, 12, 24, 3, 0, 0), NettoyagePlanifie.ProchainDebut(soir, 3));
        Assert.Equal(new DateTime(2026, 12, 23, 22, 0, 0), NettoyagePlanifie.ProchainDebut(soir, 22));
        Assert.Equal("Chaque jour à 3 h.", new Planification(DayOfWeek.Sunday, 3, "", null, null, Quotidien: true).Texte);
    }
}
