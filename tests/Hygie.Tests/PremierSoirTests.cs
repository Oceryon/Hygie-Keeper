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
        Assert.Equal(Gravite.Information, CatalogueSupervision.Lancements.Decrire("x", chemin, misesAJour: true).Gravite);
        using (PassageMisesAJour.Commencer())
            Assert.True(PassageMisesAJour.EnCours);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(0x8A150109, true)]
    [InlineData(0x8A15008E, false)]
    [InlineData(0x8A15002B, false)]
    [InlineData(0x8A150105, false)]
    public void Chaque_reponse_de_winget_se_comprend(uint code, bool reussi)
    {
        var r = ResultatMiseAJour.Lire(unchecked((int)code), "message de winget");
        Assert.Equal(reussi, r.Reussi);
        Assert.Equal(code is 0 or 0x8A150105, r.Message == "message de winget");
    }

    [Fact]
    public void Le_cache_de_Steam_ne_contient_que_des_caches()
    {
        foreach (var cible in CatalogueNettoyage.Toutes().OfType<CategorieDossiers>().Single(c => c.Id == "steam").Cibles())
            Assert.Contains("Cache", Path.GetFileName(cible.Racine), StringComparison.Ordinal);
    }
}
