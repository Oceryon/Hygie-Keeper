using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

public sealed class FamilleTests : IDisposable
{
    private const long Go = 1L << 30;
    private static readonly DateTime Midi = new(2026, 12, 24, 12, 0, 0);
    private readonly string _dossier = Directory.CreateTempSubdirectory("hygie-famille-").FullName;
    private string Commun => Path.Combine(_dossier, "Hygie-Famille");

    public void Dispose() => Directory.Delete(_dossier, recursive: true);

    private static ResumePc Pc(string nom = "PC de Camille", DateTime? date = null, long libre = 100, bool reglee = true, DateTime? sauvegarde = null, params string[] points) =>
        new("CAMILLE", nom, date ?? Midi, [new("C:", libre * Go, 200 * Go)], reglee, sauvegarde ?? Midi.AddDays(-1), points);

    private static string[] Alertes(ResumePc r) => PcDeLaFamille.Juger(r, Midi).Where(a => a.Niveau == Niveau.Alerte).Select(a => a.Texte).ToArray();

    [Fact]
    public void ToutVaBien_UneSeuleLigne() => Assert.Equal(Niveau.Bon, Assert.Single(PcDeLaFamille.Juger(Pc(), Midi)).Niveau);

    [Fact]
    public void CeQuiManqueSeDit()
    {
        Assert.Equal(["Aucune sauvegarde réglée dans Hygie."], Alertes(Pc(reglee: false)));
        Assert.Equal(["Plus sauvegardé depuis le 04/12/2026."], Alertes(Pc(sauvegarde: Midi.AddDays(-20))));
        Assert.Equal(["C: presque plein : 12 Go libres sur 200 Go."], Alertes(Pc(libre: 12)));
        Assert.StartsWith("Un disque donne des signes de panne", Alertes(Pc(libre: 12, points: "Santé des disques"))[0]);
    }

    /// <summary>Un PC portable éteint pendant les vacances n'a rien à copier : il est muet, pas en danger.</summary>
    [Fact]
    public void UnPcEteint_NEstPasUneAlerte()
    {
        var eteint = Pc(date: Midi.AddDays(-30), sauvegarde: Midi.AddDays(-31));
        Assert.Empty(Alertes(eteint));
        Assert.Contains("Pas de nouvelles depuis le 24/11/2026", Assert.Single(PcDeLaFamille.Juger(eteint, Midi)).Texte);
        Assert.Contains("horloge", Assert.Single(PcDeLaFamille.Juger(Pc(date: Midi.AddDays(400), sauvegarde: Midi.AddDays(399)), Midi)).Texte);
    }

    [Fact]
    public void DeposerLireRetirer()
    {
        var moi = PcDeLaFamille.Etablir(" PC du salon ", [new ReglageSauvegarde { Dossiers = [@"C:\Moi"], Volume = "v", Derniere = Midi }], [new("C:", 9 * Go, 90 * Go)],
            new(Midi, [new("Protections", "À revoir : pare-feu.", Niveau.Alerte, ""), new("Place libre", "C: 9 Go", Niveau.Alerte, "")]), Midi);
        PcDeLaFamille.Deposer(_dossier, moi);
        PcDeLaFamille.Deposer(_dossier, Pc());
        var lus = PcDeLaFamille.Lire(_dossier)!;
        Assert.Equal(["PC du salon", "PC de Camille"], lus.Select(r => r.Affiche));
        Assert.True(lus[0].EstCePc);
        // Le sujet passe, jamais son détail ; la place se juge sur les nombres.
        Assert.Equal(["Protections"], lus[0].Points);
        Assert.DoesNotContain("pare-feu", File.ReadAllText(Path.Combine(Commun, Environment.MachineName + ".json")));
        PcDeLaFamille.Retirer(_dossier);
        Assert.Equal(["PC de Camille"], PcDeLaFamille.Lire(_dossier)!.Select(r => r.Affiche));
    }

    [Fact]
    public void UnDossierMuet_NEstPasUneListeVide()
    {
        Assert.Null(PcDeLaFamille.Lire(Path.Combine(_dossier, "absent")));
        Assert.Empty(PcDeLaFamille.Lire(_dossier)!);
        Assert.Throws<DirectoryNotFoundException>(() => PcDeLaFamille.Deposer(Path.Combine(_dossier, "absent"), Pc()));
    }

    /// <summary>Tout le monde écrit dans ce dossier : un résumé fabriqué ne passe ni texte à lui, ni autre PC, ni plantage.</summary>
    [Fact]
    public void UnResumeFabrique_NePasseRienDeLui()
    {
        Directory.CreateDirectory(Commun);
        File.WriteAllText(Path.Combine(Commun, "PIEGE.json"), """
            { "Machine": "CAMILLE", "Nom": "Léa\n\u202Eexe.txt et un nom bien trop long pour être honnête, vraiment",
              "Date": "2026-12-24T12:00:00", "SauvegardeReglee": true, "Sauvegarde": null,
              "Disques": [null, { "Nom": "C:", "Libre": -5, "Total": 10 }, { "Nom": "Appelle le 01 23", "Libre": 1, "Total": 10 }, { "Nom": "D:", "Libre": 5, "Total": 10 }],
              "Points": ["Appelle vite ce numéro", null, "Protections", "Protections"] }
            """);
        foreach (var (nom, texte) in new[] { ("VIDE", "null"), ("LISTES", "{\"Machine\":\"X\",\"Nom\":null,\"Disques\":null,\"Points\":null}"), ("ABIME", "{"), ("LOURD", "{\"Nom\":\"" + new string('a', 100_000) + "\"}") })
            File.WriteAllText(Path.Combine(Commun, nom + ".json"), texte);
        var lus = PcDeLaFamille.Lire(_dossier)!;
        var piege = lus.Single(r => r.Machine == "PIEGE");
        Assert.Equal("Léaexe.txt et un nom bien trop long pour", piege.Nom);
        Assert.Equal("D:", Assert.Single(piege.Disques).Nom);
        Assert.Equal(["Protections"], piege.Points);
        Assert.Equal(["LISTES", "PIEGE"], lus.Select(r => r.Machine).Order());
        Assert.All(lus, r => Assert.NotEmpty(PcDeLaFamille.Juger(r, Midi)));
    }

    /// <summary>Un lien laissé dans le dossier partagé ferait lire un fichier de ce PC.</summary>
    [Fact]
    public void UnLien_NeSeSuitPas()
    {
        Directory.CreateDirectory(Commun);
        var ailleurs = Path.Combine(_dossier, "prive.json");
        File.WriteAllText(ailleurs, PcDeLaFamille.Texte(Pc()));
        try { File.CreateSymbolicLink(Path.Combine(Commun, "LIEN.json"), ailleurs); }
        // Sans le mode développeur, Windows réserve les liens aux administrateurs : rien à vérifier ici.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        Assert.Empty(PcDeLaFamille.Lire(_dossier)!);
    }

    [Fact]
    public void UnAvisParSemaine_EtJamaisSurCePc()
    {
        var reglage = new ReglageFamille { Dossier = _dossier };
        var soi = Pc(reglee: false) with { Machine = Environment.MachineName };
        Assert.Null(PcDeLaFamille.Annoncer(reglage, [soi, Pc()], Midi));
        Assert.Equal("PC de Camille : Aucune sauvegarde réglée dans Hygie.", PcDeLaFamille.Annoncer(reglage, [soi, Pc(reglee: false)], Midi));
        reglage.DernierAvis = Midi.AddDays(-3);
        Assert.Null(PcDeLaFamille.Annoncer(reglage, [Pc(reglee: false)], Midi));
        Assert.NotNull(PcDeLaFamille.Annoncer(reglage, [Pc(reglee: false)], Midi.AddDays(5)));
        reglage.Prevenir = false;
        Assert.Null(PcDeLaFamille.Annoncer(reglage, [Pc(reglee: false)], Midi.AddDays(5)));
    }

    [Fact]
    public void QuatreResumesParJour()
    {
        var reglage = new ReglageFamille();
        Assert.False(PcDeLaFamille.DepotDu(reglage, Midi));
        reglage.Dossier = _dossier;
        Assert.True(PcDeLaFamille.DepotDu(reglage, Midi));
        reglage.DernierDepot = Midi.AddHours(-2);
        Assert.False(PcDeLaFamille.DepotDu(reglage, Midi));
        Assert.True(PcDeLaFamille.DepotDu(reglage, Midi.AddHours(5)));
        // L'horloge a reculé.
        Assert.True(PcDeLaFamille.DepotDu(reglage, Midi.AddDays(-9)));
    }
}
