using Hygie.Coeur.Sauvegarde;

namespace Hygie.Tests;

public sealed class EnLigneTests : IDisposable
{
    private readonly string _bac = Directory.CreateTempSubdirectory("hygie-enligne-").FullName;

    public void Dispose() => Directory.Delete(_bac, recursive: true);

    private string Poser(string relatif, bool enLigne)
    {
        var f = Path.Combine(_bac, "Documents", relatif);
        Directory.CreateDirectory(Path.GetDirectoryName(f)!);
        File.WriteAllText(f, "contenu");
        if (enLigne)
            File.SetAttributes(f, FileAttributes.Offline);
        return f;
    }

    [Fact]
    public void Seuls_les_fichiers_gardes_en_ligne_sont_listes()
    {
        Poser("ici.txt", false);
        Poser("la-bas.txt", true);
        Poser(@"Impôts\2025\avis.pdf", true);

        var lus = EnLigne.Lister([Path.Combine(_bac, "Documents"), Path.Combine(_bac, "absent")], CancellationToken.None);

        Assert.Equal(["Documents", "Documents › Impôts"], lus.Select(f => f.Groupe).Order());
        Assert.All(lus, f => Assert.Equal(7, f.Taille));
    }

    /// <summary>Ici, rien ne vient remplacer la marque : lire ne suffit pas, et le bilan ne le prétend pas.</summary>
    [Fact]
    public void Un_fichier_reste_en_ligne_n_est_pas_dit_revenu()
    {
        Poser("la-bas.txt", true);
        var choisis = EnLigne.Lister([Path.Combine(_bac, "Documents")], CancellationToken.None);
        var bilan = EnLigne.FaireRevenir(choisis, null, CancellationToken.None);
        Assert.Equal(new(0, 1, 7), bilan);
        File.SetAttributes(choisis[0].Chemin, FileAttributes.Normal);
        Assert.Equal(new(1, 0, 7), EnLigne.FaireRevenir(choisis, null, CancellationToken.None));
    }

    [Fact]
    public void Un_disque_qui_deborderait_n_est_pas_rempli()
    {
        const long Go = 1L << 30;
        Assert.Null(EnLigne.Refus(10 * Go, 15 * Go));
        Assert.StartsWith("Il faudrait 10", EnLigne.Refus(10 * Go, 15 * Go - 1));
        Assert.Null(EnLigne.Refus(10 * Go, null));
        var bilan = EnLigne.FaireRevenir([new(Path.Combine(_bac, "enorme"), long.MaxValue / 2, "")], null, CancellationToken.None);
        Assert.Equal((0, 1), (bilan.Revenus, bilan.Laisses));
        Assert.StartsWith("Il faudrait", bilan.Arret);
    }

    [Fact]
    public void Une_panne_generale_se_reconnait()
    {
        Assert.Contains("n'est pas lancé", EnLigne.Panne(unchecked((int)0x8007016A)));
        Assert.Contains("Pas d'Internet", EnLigne.Panne(unchecked((int)0x80070184)));
        Assert.Null(EnLigne.Panne(unchecked((int)0x80070020)));
    }
}
