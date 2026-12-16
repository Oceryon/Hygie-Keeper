using Hygie.Coeur.Supervision;

namespace Hygie.Tests;

/// <summary>Les répétitions vues dans le journal du 16/12/2026 : chacune se dit une fois, ou pas du tout.</summary>
public sealed class JournalCalmeTests : IDisposable
{
    private static readonly DateTime Midi = new(2026, 12, 16, 12, 0, 0);
    private readonly string _dossier = Directory.CreateTempSubdirectory("hygie-calme-").FullName;
    private readonly MesuresCommunes _mesures = new();
    private Dictionary<string, string> _etat = new() { ["autre"] = "x", ["encore"] = "y" };

    public void Dispose()
    {
        _mesures.Dispose();
        Directory.Delete(_dossier, recursive: true);
    }

    private Contexte Contexte() => new(_dossier, "essai", () => 0, _mesures, () => []);

    private static Vu Nature(Changement c) => new(Gravite.Information, $"{c.Nature} {c.Cle}", $"{c.Avant}>{c.Apres}");

    private SondeEtat Sonde() => new(Contexte(), () => _etat, Nature, confirmer: false, seSouvenir: true);

    private string Passer(Sonde sonde, string? valeur)
    {
        _etat = new(_etat);
        if (valeur is null)
            _etat.Remove("AMD");
        else
            _etat["AMD"] = valeur;
        return string.Join(" | ", sonde.Observer(Midi).Select(v => $"{v.Titre} {v.Detail}"));
    }

    [Fact]
    public void CeQuiPartEtRevientEstReconnu_MemeApresUnRedemarrageDHygie()
    {
        var sonde = Sonde();
        sonde.Observer(Midi);
        Assert.Equal("Apparu AMD >maj.exe -Auto", Passer(sonde, "maj.exe -Auto"));
        Assert.Equal("Disparu AMD maj.exe -Auto>", Passer(sonde, null));
        Assert.Equal("Revenu AMD >maj.exe -Auto", Passer(sonde, "maj.exe -Auto"));
        Passer(sonde, null);
        Assert.StartsWith("Revenu AMD", Passer(Sonde(), "maj.exe -Auto"));
        // Sous le même nom, une autre commande n'est pas un retour : elle se montre, avec l'ancienne.
        Passer(sonde, null);
        Assert.Equal("Modifie AMD maj.exe -Auto>virus.exe", Passer(sonde, "virus.exe"));
    }

    [Fact]
    public void ChangerDeWifiHabituelNeSeDitPas()
    {
        const string Cle = "Serveurs DNS de Wi-Fi";
        Assert.NotNull(CatalogueSupervision.DecrireReseau(new(NatureChangement.Apparu, Cle, "", "10.0.0.1")));
        Assert.NotNull(CatalogueSupervision.DecrireReseau(new(NatureChangement.Modifie, Cle, "10.0.0.1", "6.6.6.6")));
        Assert.Null(CatalogueSupervision.DecrireReseau(new(NatureChangement.Disparu, Cle, "10.0.0.1", "")));
        Assert.Null(CatalogueSupervision.DecrireReseau(new(NatureChangement.Revenu, Cle, "", "10.0.0.1")));
        // Le fichier hosts ou le proxy qui reprennent une ancienne valeur restent un changement.
        Assert.Equal(Gravite.Attention, CatalogueSupervision.DecrireReseau(new(NatureChangement.Revenu, "Proxy", "aucun", "1.2.3.4"))!.Gravite);
    }

    [Fact]
    public void PiloteMisAJour_NEstPasUnNouveauPilote()
    {
        const string Ancien = @"pilote | \SystemRoot\System32\DriverStore\FileRepository\u1.inf_amd64_aa\B1\amdkmdag.sys", Neuf = @"pilote | \SystemRoot\System32\DriverStore\FileRepository\u2.inf_amd64_bb\B2\amdkmdag.sys";
        var avant = new Dictionary<string, string> { ["amd-1"] = Ancien };
        var deux = new Dictionary<string, string> { ["amd-1"] = Ancien, ["amd-2"] = Neuf };
        Assert.Equal(NatureChangement.Modifie, CatalogueSupervision.RemplacerPilote(new(NatureChangement.Apparu, "amd-2", "", Neuf), avant, deux)!.Nature);
        Assert.Null(CatalogueSupervision.RemplacerPilote(new(NatureChangement.Disparu, "amd-1", Ancien, ""), deux, new Dictionary<string, string> { ["amd-2"] = Neuf }));
        // Hors de la réserve de Windows, le même nom de fichier ne prouve rien.
        var imite = new Changement(NatureChangement.Apparu, "amd-3", "", @"pilote | C:\Temp\amdkmdag.sys");
        Assert.Same(imite, CatalogueSupervision.RemplacerPilote(imite, avant, deux));
    }

    [Fact]
    public void InstallateursDUneMiseAJour_UneSeuleLigne()
    {
        string T(string fin) => Path.Combine(Path.GetTempPath(), fin);
        var chemins = new[] { T(@"{2B3B}\.cr\python-3.14.11.exe"), T(@"{6CC2}\.be\python-3.14.12.exe"), T(@"is-Q48.tmp\outil.exe") };
        Assert.Equal(CatalogueSupervision.Lancements.Cle(chemins[0]), CatalogueSupervision.Lancements.Cle(chemins[1]));
        Assert.NotEqual(CatalogueSupervision.Lancements.Cle(chemins[0]), CatalogueSupervision.Lancements.Cle(@"C:\Python\python-3.14.11.exe"));
        // Demain, le même nom sera de nouveau signalé : n'importe quoi peut s'appeler « setup.exe ».
        Assert.NotEqual(CatalogueSupervision.Lancements.Cle(chemins[0], Midi), CatalogueSupervision.Lancements.Cle(chemins[0], Midi.AddDays(1)));
        var vus = chemins.Append(@"C:\Programmes\Neuf\neuf.exe").Select(c => CatalogueSupervision.Lancements.Decrire(Path.GetFileNameWithoutExtension(c), c)).ToList();
        var dits = CatalogueSupervision.Lancements.Reunir(vus).ToList();
        Assert.Equal(["Premier lancement de neuf", "3 programmes lancés pour la première fois depuis un dossier temporaire"], dits.Select(d => d.Titre));
        Assert.Equal(Gravite.Attention, dits[1].Gravite);
        Assert.Contains("outil.exe", dits[1].Detail);
    }

    [Fact]
    public void EcranReconnuANouveau_NEstPasUnAppareilNeuf()
    {
        var presents = new Dictionary<string, string> { ["ecran-1"] = "Écran", ["souris"] = "Souris" };
        var sonde = new SondeAppareils(Contexte(), () => presents);
        sonde.Observer(Midi);
        presents = new() { ["ecran-2"] = "Écran", ["souris"] = "Souris" };
        Assert.Empty(sonde.Observer(Midi));
        presents = new() { ["souris"] = "Souris" };
        Assert.Equal("Écran débranché", Assert.Single(sonde.Observer(Midi)).Titre);
        presents = new() { ["ecran-2"] = "Écran", ["souris"] = "Souris" };
        Assert.Equal("Écran branché", Assert.Single(sonde.Observer(Midi)).Titre);
    }
}
