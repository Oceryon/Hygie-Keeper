using NettoyeurPC.Coeur.Nettoyage;

namespace NettoyeurPC.Tests;

[Collection("Historique")]
public sealed class ExclusionsTests : IDisposable
{
    private readonly string _bac = Path.Combine(Path.GetTempPath(), "NettoyeurPC.Tests", Guid.NewGuid().ToString("N"));
    private readonly string _ancien = Exclusions.Fichier;

    public ExclusionsTests()
    {
        Directory.CreateDirectory(_bac);
        Exclusions.Fichier = Path.Combine(_bac, "exclusions.txt");
    }

    public void Dispose()
    {
        Exclusions.Fichier = _ancien;
        Directory.Delete(_bac, recursive: true);
    }

    [Fact]
    public void Un_dossier_exclu_protege_son_contenu_mais_pas_ses_voisins()
    {
        var garde = Path.Combine(_bac, "cache", "garde");
        Exclusions.Ajouter(garde + Path.DirectorySeparatorChar);

        Assert.True(Exclusions.Contient(garde));
        Assert.True(Exclusions.Contient(Path.Combine(garde, "a", "b.tmp")));
        Assert.False(Exclusions.Contient(garde + "rie.tmp"));
        Assert.False(Exclusions.Contient(Path.Combine(_bac, "cache", "x.tmp")));

        Exclusions.Retirer(garde);
        Assert.Empty(Exclusions.Lister());
    }

    [Fact]
    public void Le_nettoyage_saute_les_exclusions_meme_ajoutees_apres_l_analyse()
    {
        var cache = Directory.CreateDirectory(Path.Combine(_bac, "cache")).FullName;
        Directory.CreateDirectory(Path.Combine(cache, "garde"));
        foreach (var f in new[] { "a.tmp", "b.tmp", @"garde\c.tmp" })
            File.WriteAllText(Path.Combine(cache, f), "x");
        Exclusions.Ajouter(Path.Combine(cache, "garde"));
        var categorie = new CategorieDossiers("c", "c", "", "g", () => [new CibleDossier(cache)]);

        var analyse = categorie.Analyser(CancellationToken.None);
        Assert.Equal(2, analyse.Nombre);

        Exclusions.Ajouter(Path.Combine(cache, "b.tmp"));
        var bilan = categorie.Nettoyer(analyse, null, CancellationToken.None);

        Assert.Equal(1, bilan.Supprimes);
        Assert.True(File.Exists(Path.Combine(cache, "b.tmp")));
        Assert.True(File.Exists(Path.Combine(cache, "garde", "c.tmp")));
    }
}
