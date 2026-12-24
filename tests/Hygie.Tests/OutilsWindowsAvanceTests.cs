using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

public sealed class OutilsWindowsAvanceTests
{
    private sealed class Releve(string lu) : IProgress<double>
    {
        public List<double> Valeurs { get; } = [];

        public void Report(double valeur)
        {
            Valeurs.Add(valeur);
            File.WriteAllText(lu, "");
        }
    }

    [Fact]
    public async Task L_avancement_se_lit_au_fil_de_la_sortie()
    {
        var dossier = Directory.CreateTempSubdirectory("hygie-avance-").FullName;
        var lu = Path.Combine(dossier, "lu");
        var releve = new Releve(lu);
        // La barre de DISM, dessinée en deux temps : l'outil n'écrit la suite qu'une fois le début lu, trente secondes au plus.
        var (code, sortie) = await OutilsWindows.ExecuterAsync("cmd.exe",
            $"/d /c \"echo [==  10.0%  ]& (for /l %i in (1,1,30) do @if not exist \"{lu}\" ping -n 2 127.0.0.1 >nul)& echo [=====70.0%====  ]& exit 5\"",
            TimeSpan.FromMinutes(1), avance: releve);
        Directory.Delete(dossier, recursive: true);
        Assert.Equal(5, code);
        Assert.Contains("70.0%", sortie);
        Assert.Equal(10, releve.Valeurs[0]);
        Assert.Equal(70, releve.Valeurs[^1]);
    }

    [Theory]
    [InlineData(0, 300, "Composants nettoyés. ", "de plus sur C:")]
    [InlineData(0, 3, "Composants nettoyés. ", "presque rien à gagner.")]
    [InlineData(0, -40, "Composants nettoyés. ", "presque rien à gagner.")]
    [InlineData(3010, 300, "Composants nettoyés. ", "pour finir.")]
    [InlineData(unchecked((int)0x800F0806), 0, "Windows attend un redémarrage", "puis recommence.")]
    [InlineData(740, 0, "DISM s'est arrêté sur l'erreur 0x000002E4", "dism.log.")]
    public void Le_compte_rendu_dit_la_suite(int code, long megaoctets, string debut, string fin)
    {
        var texte = OutilsWindows.CompteRendu(code, megaoctets << 20, "C:");
        Assert.StartsWith(debut, texte);
        Assert.EndsWith(fin, texte);
    }
}
