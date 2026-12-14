using Hygie.Coeur.Programmes;
using Xunit;

namespace Hygie.Tests;

public sealed class MisesAJourTests
{
    // Extrait de la vraie sortie de « winget upgrade --include-unknown » (v1.30, Windows en français), 14/12/2026.
    private const string Francais =
        "   - \r   \\ \r   | \r" +
        "Nom                                                          ID                                     Version         Disponible      Source\r\n" +
        "------------------------------------------------------------------------------------------------------------------------------------------\r\n" +
        "7-Zip 24.09 (x64)                                            7zip.7zip                              24.09           26.06           winget\r\n" +
        "Epson Scan 2                                                 EPSON.EpsonScan2                       Unknown         6.7.89.1        winget\r\n" +
        "Python Launcher                                              Python.Launcher                        < 3.14.7        3.15.3          winget\r\n" +
        "Sous-système Windows pour Linux                              Microsoft.WSL                          2.6.3.0         3.0.5           winget\r\n" +
        "41 mises à niveau disponibles.\r\n";

    [Fact]
    public void LitLeTableauFrancais_SpinnerEtPiedCompris()
    {
        var liste = MisesAJour.Analyser(Francais);

        Assert.Equal(4, liste.Count);
        Assert.Equal(new MiseAJour("7-Zip 24.09 (x64)", "7zip.7zip", "24.09", "26.06", "winget"), liste[0]);
        Assert.Equal("Unknown", liste[1].Version);
        Assert.Equal("< 3.14.7", liste[2].Version);
        Assert.Equal("Sous-système Windows pour Linux", liste[3].Nom);
        Assert.Equal("Microsoft.WSL", liste[3].Id);
    }

    [Fact]
    public void LitUnSecondTableau_EtSignaleUnIdentifiantTronque()
    {
        const string sortie =
            "Name                 Id                  Version Available Source\n" +
            "-----------------------------------------------------------------\n" +
            "Outil                Editeur.Outil       1.0     2.0       winget\n" +
            "1 upgrades available.\n\n" +
            "The following packages have an upgrade available, but require explicit targeting for upgrade:\n" +
            "Name                 Id                  Version Available Source\n" +
            "-----------------------------------------------------------------\n" +
            "Très long nom tron…  Editeur.TresLongId… 3.1     3.2       winget\n";

        var liste = MisesAJour.Analyser(sortie);

        Assert.Equal(2, liste.Count);
        Assert.True(liste[0].IdComplet);
        Assert.False(liste[1].IdComplet);
    }

    [Fact]
    public void SansMiseAJour_RendUneListeVide()
    {
        Assert.Empty(MisesAJour.Analyser("Aucune mise à niveau disponible.\r\n"));
        Assert.Empty(MisesAJour.Analyser(""));
    }
}
