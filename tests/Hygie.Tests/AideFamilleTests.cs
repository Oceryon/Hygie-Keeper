using Hygie.Coeur.Sauvegarde;

namespace Hygie.Tests;

public sealed class AideFamilleTests : IDisposable
{
    private static readonly DateTime Jour = new(2026, 12, 20, 10, 0, 0, DateTimeKind.Local);
    private readonly string _dossier = Directory.CreateTempSubdirectory("hygie-aide-").FullName;

    public void Dispose() => Directory.Delete(_dossier, recursive: true);

    private static ResumePc Pc(string machine, string appel = "", DateTime? le = null) => new(machine, $"PC {machine}", Jour, [], true, Jour, []) { Appel = appel, AppelLe = le };

    [Fact]
    public void Une_proposition_se_lit_sur_le_PC_a_qui_elle_s_adresse()
    {
        AideFamille.Proposer(_dossier, "LOIN", "PC de Léa", ["redemarrer", "panne"], Jour);
        var lue = AideFamille.Lire(_dossier, "loin", Jour.AddHours(1))!;
        Assert.Equal(("PC de Léa", Jour, "redemarrer, panne"), (lue.De, lue.Date, string.Join(", ", lue.Gestes)));
        Assert.Null(AideFamille.Lire(_dossier, "AUTRE", Jour));
        Assert.Null(AideFamille.Lire(_dossier, "LOIN", Jour.AddDays(15)));
        // Une proposition vide retire la précédente.
        AideFamille.Proposer(_dossier, "LOIN", "", [], Jour);
        Assert.Null(AideFamille.Lire(_dossier, "LOIN", Jour));
        // La liste des PC ne prend pas une réponse pour un résumé.
        Assert.Empty(PcDeLaFamille.Lire(_dossier)!);
    }

    [Fact]
    public void Le_dossier_ne_peut_pas_glisser_un_geste_de_son_cru()
    {
        var p = AideFamille.Propre(new("LOIN", "Banque\u202E\n appelle le 08", Jour, ["Télécharge ceci", "https://exemple.fr", "redemarrer", "redemarrer"]), "LOIN", Jour)!;
        Assert.Equal(["redemarrer"], p.Gestes);
        Assert.Equal("Banque appelle le 08", p.De);
        Assert.Null(AideFamille.Propre(new("LOIN", "", Jour, ["inconnu"]), "LOIN", Jour));
        Assert.Null(AideFamille.Propre(new("LOIN", "", Jour, null!), "LOIN", Jour));
        Assert.Null(AideFamille.Propre(new("AUTRE", "", Jour, ["redemarrer"]), "LOIN", Jour));
        Assert.Null(AideFamille.Propre(new("LOIN", "", Jour.AddYears(3), ["redemarrer"]), "LOIN", Jour));
        Assert.Equal(AideFamille.GestesMaximum, AideFamille.Connus(AideFamille.Gestes.Select(g => g.Id)).Count);
    }

    [Theory]
    [InlineData(@"..\..\ailleurs")]
    [InlineData(@"C:\x")]
    [InlineData("")]
    [InlineData("a:b")]
    public void Le_nom_d_un_PC_ne_choisit_pas_ou_l_on_ecrit(string machine)
    {
        Assert.Throws<IOException>(() => AideFamille.Proposer(_dossier, machine, "", ["redemarrer"], Jour));
        Assert.Empty(Directory.GetFileSystemEntries(_dossier));
    }

    [Fact]
    public void Un_resume_ne_porte_que_des_sujets_et_des_gestes_connus()
    {
        var sale = Pc("LOIN") with { Appel = "Appelle le 08 99", AppelLe = Jour, GestesFaits = ["redemarrer", "Paie ici"] };
        var propre = PcDeLaFamille.Propre(sale, "LOIN");
        Assert.Equal(("", "redemarrer"), (propre.Appel, string.Join(",", propre.GestesFaits)));
        Assert.Equal("internet", PcDeLaFamille.Propre(Pc("LOIN", "internet", Jour), "LOIN").Appel);
        // Le résumé d'une Hygie plus ancienne n'a pas ces champs.
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(_dossier, "Hygie-Famille")).FullName, "VIEUX.json"), """{"Machine":"VIEUX","Nom":"","Date":"2026-12-20T10:00:00","Disques":[],"SauvegardeReglee":false,"Points":[]}""");
        Assert.Equal(("", 0), (Assert.Single(PcDeLaFamille.Lire(_dossier)!).Appel, PcDeLaFamille.Lire(_dossier)![0].GestesFaits.Count));
    }

    [Fact]
    public void Chaque_appel_et_chaque_reponse_ne_s_annoncent_qu_une_fois()
    {
        var propos = new ProposAide(Environment.MachineName, "Léa", Jour, ["redemarrer"]);
        ResumePc[] pcs = [Pc("LOIN", "son", Jour.AddHours(-1)), Pc("CALME"), Pc("VIEUX", "son", Jour.AddDays(-20)), Pc(Environment.MachineName, "son", Jour)];
        var neuves = AideFamille.Annoncer(propos, pcs, [], Jour);
        Assert.Equal(["Ta famille t'a répondu", "PC LOIN demande de l'aide"], neuves.Select(n => n.Titre));
        Assert.Equal([true, false], neuves.Select(n => n.Recue));
        Assert.Empty(AideFamille.Annoncer(propos, pcs, [.. neuves.Select(n => n.Marque)], Jour));
        // Un nouvel appel du même PC se redit.
        Assert.Single(AideFamille.Annoncer(null, [Pc("LOIN", "son", Jour)], [.. neuves.Select(n => n.Marque)], Jour));
    }

    [Fact]
    public void Chaque_sujet_a_des_gestes_conseilles_et_connus()
    {
        Assert.All(AideFamille.Sujets, s => Assert.Equal(AideFamille.Conseilles(s.Id), AideFamille.Connus(AideFamille.Conseilles(s.Id))));
        Assert.All(AideFamille.Sujets, s => Assert.NotEmpty(AideFamille.Conseilles(s.Id)));
        Assert.Equal(AideFamille.Gestes.Count, AideFamille.Gestes.Select(g => g.Id).Distinct().Count());
        // Un geste mène à une page d'Hygie, jamais à une adresse ou à un programme.
        Assert.All(AideFamille.Gestes, g => Assert.DoesNotContain(":", g.Lieu, StringComparison.Ordinal));
    }
}
