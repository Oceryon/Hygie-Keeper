using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Supervision;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

/// <summary>Ce que la première vraie soirée d'usage, le 15/12/2026, a montré : mises à jour bavardes, échecs obscurs.</summary>
public sealed class PremierSoirTests : IDisposable
{
    private static readonly DateTime Midi = new(2026, 12, 16, 12, 0, 0);
    private readonly string _dossier = Directory.CreateTempSubdirectory("hygie-soir-").FullName;
    private readonly MesuresCommunes _mesures = new();

    public void Dispose()
    {
        _mesures.Dispose();
        Directory.Delete(_dossier, recursive: true);
    }

    private SondeEtat Programmes(Func<Dictionary<string, string>> lire) => new(new Contexte(_dossier, "programmes", () => 0, _mesures, () => []), lire,
        c => new Vu(Gravite.Information, $"{c.Nature} {c.Cle}", $"{c.Avant} > {c.Apres}"), rapprocher: new CatalogueSupervision.Versions().Rapprocher);

    [Fact]
    public void Un_programme_qui_porte_sa_version_dans_son_nom_se_dit_mis_a_jour_une_seule_fois()
    {
        var etat = new Dictionary<string, string> { ["7-Zip 24.09 (x64)"] = "24.09", ["Ditto 3.24.246.0"] = "3.24.246.0", ["Autre"] = "1.0" };
        var sonde = Programmes(() => etat);
        sonde.Observer(Midi);
        // Pendant l'installation, les deux versions se côtoient.
        etat["7-Zip 26.06 (x64)"] = "26.06";
        etat["Ditto"] = "3.25.113.0";
        Assert.Equal(["Modifie 7-Zip (x64) : 24.09 > 26.06", "Modifie Ditto : 3.24.246.0 > 3.25.113.0"],
            sonde.Observer(Midi).Select(v => $"{v.Titre} : {v.Detail}"));
        etat.Remove("7-Zip 24.09 (x64)");
        etat.Remove("Ditto 3.24.246.0");
        Assert.Empty(sonde.Observer(Midi));
        Assert.Empty(sonde.Observer(Midi));
        // Une vraie désinstallation se dit toujours.
        etat.Remove("7-Zip 26.06 (x64)");
        sonde.Observer(Midi);
        Assert.Equal("Disparu 7-Zip 26.06 (x64)", Assert.Single(sonde.Observer(Midi)).Titre);
    }

    /// <summary>Vu le 16/12/2026 : treize « Désinstallé » au premier lancement qui suivait des mises à jour.</summary>
    [Fact]
    public void Une_ancienne_version_qui_part_apres_un_redemarrage_n_est_pas_une_desinstallation()
    {
        var etat = new Dictionary<string, string> { ["7-Zip 24.09 (x64)"] = "24.09", ["7-Zip 26.06 (x64)"] = "26.06", ["Ditto 3.24.246.0"] = "", ["Seul 1.2"] = "1.2" };
        Programmes(() => etat).Observer(Midi);
        etat = new() { ["7-Zip 26.06 (x64)"] = "26.06", ["Ditto"] = "3.25.113.0" };
        var relancee = Programmes(() => etat);
        var dits = relancee.Observer(Midi).Concat(relancee.Observer(Midi)).Select(v => $"{v.Titre} : {v.Detail}").ToList();
        Assert.Contains(dits, d => d.StartsWith("Disparu 7-Zip 24.09 (x64) : 24.09 > 26.06"));
        Assert.Contains(dits, d => d.StartsWith("Disparu Seul 1.2 : 1.2 > ") && !d.Contains("> 1"));
        Assert.DoesNotContain(dits, d => d.StartsWith("Disparu Ditto"));
    }

    [Fact]
    public void Entre_deux_versions_presentes_la_plus_proche_est_remplacee()
    {
        var etat = new Dictionary<string, string> { ["Python 3.13.2 (64-bit)"] = "3.13", ["Python 3.14.4 (64-bit)"] = "3.14.4150.0" };
        var sonde = Programmes(() => etat);
        sonde.Observer(Midi);
        etat["Python 3.14.11 (64-bit)"] = "3.14.11150.0";
        Assert.Equal("3.14.4150.0 > 3.14.11150.0", Assert.Single(sonde.Observer(Midi)).Detail);
        etat.Remove("Python 3.14.4 (64-bit)");
        etat.Remove("Python 3.13.2 (64-bit)");
        sonde.Observer(Midi);
        Assert.Equal("Disparu Python 3.13.2 (64-bit)", Assert.Single(sonde.Observer(Midi)).Titre);
    }

    [Theory]
    [InlineData("Microsoft Visual C++ v14 Redistributable (x64) - 14.52.37029", "Microsoft Visual C++ v14 Redistributable (x64)")]
    [InlineData("LibreOffice 26.8.3.1", "LibreOffice")]
    [InlineData("Microsoft Visual C++ 2015 Redistributable", "Microsoft Visual C++ 2015 Redistributable")]
    [InlineData("Notepad++ (64-bit x64)", "Notepad++ (64-bit x64)")]
    [InlineData("Outil v2.1", "Outil")]
    public void Seul_le_numero_de_version_sort_du_nom(string nom, string racine) => Assert.Equal(racine, CatalogueSupervision.Versions.Racine(nom));

    [Fact]
    public void Hygie_ne_se_signale_pas_mais_son_imitation_si()
    {
        var hygie = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Hygie", "Hygie.exe");
        bool Tait(string commande) => CatalogueSupervision.EstHygie(new(NatureChangement.Apparu, "Hygie", "", commande), hygie);
        Assert.True(Tait($"activé | \"{hygie}\" --zone"));
        Assert.True(Tait($"\"{hygie}\" {NettoyagePlanifie.ArgumentMisesAJour}"));
        Assert.False(Tait($"\"{hygie}\" --desinstaller"));
        Assert.False(Tait($"C:\\Temp\\virus.exe \"{hygie}\" --zone"));
        Assert.False(Tait("\"C:\\Temp\\Hygie.exe\" --zone"));
        // Hors de Program Files, n'importe qui peut avoir remplacé l'exécutable.
        Assert.False(CatalogueSupervision.EstHygie(new(NatureChangement.Apparu, "Hygie", "", "\"C:\\Temp\\Hygie.exe\" --zone"), @"C:\Temp\Hygie.exe"));
    }

    [Fact]
    public void Un_installateur_lance_par_les_mises_a_jour_n_inquiete_pas()
    {
        var chemin = Path.Combine(Path.GetTempPath(), "WinGet", "x.exe");
        Assert.Equal(Gravite.Attention, CatalogueSupervision.Lancements.Decrire("x", chemin).Gravite);
        Assert.Equal(Gravite.Information, CatalogueSupervision.Lancements.Decrire("x", chemin, "pendant les mises à jour demandées à Hygie").Gravite);
        using (PassageMisesAJour.Commencer())
            Assert.True(PassageMisesAJour.EnCours);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(0x8A150109, true)]
    [InlineData(0x8A15008E, false)]
    [InlineData(0x8A150105, false)]
    public void Chaque_reponse_de_winget_se_comprend(uint code, bool reussi)
    {
        var r = ResultatMiseAJour.Lire(unchecked((int)code), "message de winget");
        Assert.Equal(reussi, r.Reussi);
        Assert.Equal(code is 0 or 0x8A150105, r.Message == "message de winget");
    }

    private const int Absent = unchecked((int)0x8A150014);

    /// <summary>Joue winget : note le premier mot de chaque commande, et rend le code prévu pour lui.</summary>
    private static async Task<(string Suite, ResultatMiseAJour Resultat)> Reinstaller(params (string Commande, int Code)[] codes)
    {
        var file = new Queue<(string Commande, int Code)>(codes);
        var faits = new List<string>();
        var resultat = await MisesAJour.ReinstallerAsync("Editeur.Outil", null, arguments =>
        {
            var (commande, code) = file.Dequeue();
            Assert.StartsWith(commande + " --id \"Editeur.Outil\" --exact", arguments);
            faits.Add(commande);
            return Task.FromResult((code, "réponse de winget"));
        }, TimeSpan.Zero);
        Assert.Empty(file);
        return (string.Join(' ', faits), resultat);
    }

    [Fact]
    public async Task Reinstaller_attend_la_fin_de_la_desinstallation()
    {
        var (_, resultat) = await Reinstaller(("download", 0), ("uninstall", 0), ("list", 0), ("list", 0), ("list", Absent), ("install", 0));
        Assert.True(resultat.Reussi);
    }

    [Fact]
    public async Task Reinstaller_ne_desinstalle_rien_si_le_telechargement_echoue()
    {
        var (suite, resultat) = await Reinstaller(("download", 5));
        Assert.Equal("download", suite);
        Assert.False(resultat.Reussi);
        Assert.Contains("rien n'a changé", resultat.Message);
        (suite, resultat) = await Reinstaller(("download", 0), ("uninstall", 5));
        Assert.DoesNotContain(" install", suite);
        (_, resultat) = await Reinstaller(("download", 0), ("uninstall", 0), ("list", Absent), ("install", 5));
        Assert.Contains("À installer à la main (identifiant Editeur.Outil)", resultat.Message);
    }

    [Theory]
    [InlineData("Microsoft.Edge", true)]
    [InlineData("microsoft.edge", true)]
    [InlineData("Microsoft.EdgeWebView2Runtime", true)]
    [InlineData("Microsoft.Edge.Beta", false)]
    [InlineData("Editeur.Outil", false)]
    public async Task Edge_se_met_a_jour_seul_et_ne_se_reinstalle_jamais(string id, bool seul)
    {
        var paquet = new MiseAJour("Nom", id, "1", "2", "winget");
        Assert.Equal(seul, paquet.SeMetAJourSeul);
        Assert.Equal(!seul, paquet.ADemander);
        Assert.Equal(seul, paquet.Empechement.Length > 0);
        int commandes = 0;
        Task<ResultatMiseAJour> Essai() => MisesAJour.ReinstallerAsync(id, null, _ => { commandes++; return Task.FromResult((5, "refus")); }, TimeSpan.Zero);
        if (seul)
            await Assert.ThrowsAsync<InvalidOperationException>(Essai);
        else
            await Essai();
        Assert.Equal(seul ? 0 : 1, commandes);
    }

    [Fact]
    public void Un_logiciel_sans_version_n_est_plus_propose_une_fois_pose()
    {
        var epson = new MiseAJour("Scan", "Editeur.Scan", "Unknown", "6.7", "winget");
        var p = new Preferences();
        Assert.True(MisesAJour.AProposer(epson, p));
        p.VersionsPosees["Editeur.Scan"] = "6.7";
        Assert.False(MisesAJour.AProposer(epson, p));
        Assert.True(MisesAJour.AProposer(epson with { Disponible = "6.8" }, p));
        // Une version déclarée fait foi, même si Hygie a posé la même.
        Assert.True(MisesAJour.AProposer(epson with { Version = "6.5" }, p));
        p.MisesAJourEcartees.Add("editeur.scan");
        Assert.False(MisesAJour.AProposer(epson with { Disponible = "6.8" }, p));
    }

    [Fact]
    public void Le_cache_de_Steam_ne_contient_que_des_caches()
    {
        foreach (var cible in CatalogueNettoyage.Toutes().OfType<CategorieDossiers>().Single(c => c.Id == "steam").Cibles())
            Assert.Contains("Cache", Path.GetFileName(cible.Racine), StringComparison.Ordinal);
    }
}
