using Hygie.Coeur.Pilotes;
using Hygie.Coeur.Programmes;

namespace Hygie.Tests;

public sealed class PilotesTests
{
    [Theory]
    [InlineData("2026-09-14", true)]
    [InlineData("2026-09-16", false)]
    [InlineData(null, false)]
    public void Alerte_au_dela_de_trois_mois(string? date, bool attendu) =>
        Assert.Equal(attendu, new PiloteGraphique("Carte", "1", date is null ? null : DateTime.Parse(date), null, null).EstDate(new DateTime(2026, 12, 15)));

    [Theory]
    [InlineData(@"PCI\VEN_1002&DEV_7480", "amd.com")]
    [InlineData(@"PCI\VEN_10DE&DEV_2684", "nvidia.com")]
    [InlineData(@"PCI\VEN_8086&DEV_56A0", "intel.fr")]
    public void Renvoie_au_fabricant(string id, string site) => Assert.Contains(site, PilotesGraphiques.Page(id));

    [Fact]
    public void Aucune_page_pour_un_fabricant_inconnu() => Assert.Null(PilotesGraphiques.Page(@"PCI\VEN_1AF4"));

    [Fact]
    public void Un_microprogramme_se_reconnait() =>
        Assert.True(new PilotePropose("1", "BIOS", "GIGABYTE", "Carte mère", "Firmware", null, 0).EstMicroprogramme);

    [Fact]
    public async Task Le_passage_planifie_ne_touche_que_les_logiciels_suivis()
    {
        var bac = Path.Combine(Path.GetTempPath(), "Hygie.Tests", Guid.NewGuid().ToString("N"));
        var ancien = MisesAJourPlanifiees.Journal;
        MisesAJourPlanifiees.Journal = Path.Combine(bac, "maj.log");
        try
        {
            var demandes = new List<string>();
            var bilan = await MisesAJourPlanifiees.ExecuterAsync(new(["Editeur.Bon", "editeur.casse", "Editeur.DejaAJour", "Microsoft.Edge"]),
                () => Task.FromResult<IReadOnlyList<MiseAJour>>(
                [
                    new("Bon", "Editeur.Bon", "1", "2", "winget"),
                    new("Cassé", "Editeur.Casse", "1", "2", "winget"),
                    new("Pas suivi", "Editeur.Autre", "1", "2", "winget"),
                    new("Tronqué", "Editeur.B…", "1", "2", "winget"),
                    new("Microsoft Edge", "Microsoft.Edge", "1", "2", "winget"),
                ]),
                id =>
                {
                    demandes.Add(id);
                    return Task.FromResult(id == "Editeur.Bon" ? new ResultatMiseAJour(true, 0, "") : new ResultatMiseAJour(false, 5, "refusé"));
                });
            Assert.Equal(["Editeur.Bon", "Editeur.Casse"], demandes);
            Assert.Equal("À jour : Bon. Échec : Cassé.", bilan.Texte);
            Assert.EndsWith("À jour : Bon. Échec : Cassé.", MisesAJourPlanifiees.DernierPassage());

            demandes.Clear();
            await MisesAJourPlanifiees.ExecuterAsync(new([]), () => throw new InvalidOperationException("winget ne doit pas être interrogé"));
            Assert.Empty(demandes);
        }
        finally
        {
            MisesAJourPlanifiees.Journal = ancien;
            Directory.Delete(bac, recursive: true);
        }
    }
}
