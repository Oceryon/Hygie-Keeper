using Hygie.Coeur.Espace;

namespace Hygie.Tests;

public sealed class EspaceTests : IDisposable
{
    private readonly string _bac = Path.Combine(Path.GetTempPath(), "Hygie.Tests", Guid.NewGuid().ToString("N"));

    public EspaceTests() => Directory.CreateDirectory(_bac);

    public void Dispose() => Directory.Delete(_bac, recursive: true);

    private string Fichier(string relatif, int taille, byte remplissage = 0)
    {
        var chemin = Path.Combine(_bac, relatif);
        Directory.CreateDirectory(Path.GetDirectoryName(chemin)!);
        var contenu = new byte[taille];
        Array.Fill(contenu, remplissage);
        File.WriteAllBytes(chemin, contenu);
        return chemin;
    }

    [Fact]
    public void Compte_chaque_fichier_dans_son_dossier_de_premier_niveau()
    {
        Fichier(@"Jeux\a\b\gros.bin", 5000);
        Fichier(@"Jeux\petit.bin", 100);
        Fichier(@"Photos\p.jpg", 2000);
        Fichier("racine.txt", 10);

        var r = AnalyseEspace.Analyser(_bac, 2, null, CancellationToken.None);

        Assert.Equal(7110, r.Total);
        Assert.Equal(4, r.Fichiers);
        Assert.Equal(Path.Combine(_bac, "Jeux"), r.Dossiers[0].Chemin);
        Assert.Equal(5100, r.Dossiers[0].Taille);
        Assert.Equal(2, r.Dossiers[0].Fichiers);
        Assert.Contains(r.Dossiers, d => d.Chemin.EndsWith("(fichiers à la racine)") && d.Taille == 10);
        Assert.Equal([5000L, 2000L], r.GrosFichiers.Select(f => f.Taille));
    }

    [Fact]
    public void Trouve_les_doublons_au_contenu_pres()
    {
        var a = Fichier(@"x\a.bin", 200_000, 7);
        var b = Fichier(@"y\copie de a.bin", 200_000, 7);
        var c = Fichier(@"z\a encore.bin", 200_000, 7);
        Fichier(@"x\meme taille.bin", 200_000, 8);
        // Même début (64 Ko) mais fin différente : pas un doublon.
        var debut = Fichier(@"x\debut.bin", 300_000, 1);
        var autre = Path.Combine(_bac, @"y\debut-fin.bin");
        var contenu = File.ReadAllBytes(debut);
        contenu[^1] = 2;
        File.WriteAllBytes(autre, contenu);
        Fichier(@"x\petit1.bin", 10, 3);
        Fichier(@"y\petit2.bin", 10, 3);

        var groupes = AnalyseEspace.ChercherDoublons(_bac, 1000, null, CancellationToken.None);

        var groupe = Assert.Single(groupes);
        // L'exemplaire nommé « copie » vient en dernier : c'est l'un de ceux que « Cocher tout sauf le premier » coche.
        Assert.Equal([a, c, b], groupe.Chemins);
        Assert.Equal(400_000, groupe.Gaspille);
    }
}
