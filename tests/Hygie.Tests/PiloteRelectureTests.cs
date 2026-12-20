using Hygie.Coeur.Pilotes;

namespace Hygie.Tests;

public sealed class PiloteRelectureTests
{
    private static PiloteMateriel Son(string version, string id = @"HDAUDIO\FUNC_01&VEN_0000") => new(FamillePilote.Son, "Son Exemple", "Exemple", version, null, null, id, null);

    [Fact]
    public void Une_fois_installee_la_version_du_catalogue_n_est_plus_proposee()
    {
        var connue = PilotesMateriel.Comparer("6.0.9982.1", "6.0.9800.1", null, "Le catalogue", null) with { IdCatalogue = "x", Taille = 13 };
        Assert.True(connue.PlusRecente);
        var lu = Son("6.0.9800.1").Retrouver([Son("1.0", "AUTRE"), Son("6.0.9982.1", @"hdaudio\func_01&ven_0000")])!;
        var face = connue.Face(lu);
        Assert.False(face.PlusRecente);
        Assert.Equal(("x", 13L), (face.IdCatalogue, face.Taille));
        Assert.Null(Son("1.0").Retrouver([]));
    }

    [Theory]
    // pnputil : 0 réussi, 259 rien à changer, 3010 redémarrage attendu.
    [InlineData(0, "2.0", true, "Installé : la version 2.0 est en service.")]
    [InlineData(259, "2.0", true, "La version 2.0 est déjà en service.")]
    [InlineData(259, "1.0", false, "Windows a gardé le pilote en service : il le juge mieux adapté que celui-ci.")]
    [InlineData(0, "1.0", false, "Windows a pris la version 2.0, mais la 1.0 est encore en service. Redémarre Windows, puis relance la recherche.")]
    [InlineData(0, "2.0.0.1", true, "Installé : Windows l'a mis en service.")]
    [InlineData(0, null, true, "Installé : Windows l'a mis en service.")]
    [InlineData(3010, "1.0", true, "Installé : redémarre Windows pour finir.")]
    public void La_version_en_service_fait_foi(int code, string? apres, bool reussie, string message)
    {
        var constat = InstallationCatalogue.Constater(InstallationCatalogue.Bilan(code, ""), "2.0", "1.0", apres);
        Assert.Equal((reussie, message), (constat.Reussie, constat.Message));
    }
}
