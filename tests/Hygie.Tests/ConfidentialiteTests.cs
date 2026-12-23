using Hygie.Coeur.Systeme;
using Microsoft.Win32;
using Hygie.Coeur.Confidentialite;

namespace Hygie.Tests;

public sealed class ConfidentialiteTests : IDisposable
{
    private readonly string _cheminCle = @"Software\Hygie.Tests\" + Guid.NewGuid().ToString("N");
    private readonly RegistryKey _racine;
    private readonly string _bac = Path.Combine(Path.GetTempPath(), "Hygie.Tests", Guid.NewGuid().ToString("N"));

    public ConfidentialiteTests()
    {
        _racine = Registry.CurrentUser.CreateSubKey(_cheminCle);
        Directory.CreateDirectory(_bac);
    }

    public void Dispose()
    {
        _racine.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_cheminCle, throwOnMissingSubKey: false);
        Directory.Delete(_bac, recursive: true);
    }

    [Fact]
    public void Efface_les_valeurs_mais_garde_les_cles()
    {
        using (var cle = _racine.CreateSubKey(@"Explorer\ComDlg32"))
        {
            cle.SetValue("a", "x");
            using var sous = cle.CreateSubKey(@"OpenSavePidlMRU\txt");
            sous.SetValue("0", new byte[] { 1 });
            sous.SetValue("MRUListEx", new byte[] { 0 });
        }
        var categorie = new CategorieValeursRegistre("t", "T", "", _racine, @"Explorer\ComDlg32", sousCles: true);

        var analyse = categorie.Analyser(CancellationToken.None);
        var bilan = categorie.Nettoyer(analyse, null, CancellationToken.None);

        Assert.Equal(3, analyse.Nombre);
        Assert.Equal(3, bilan.Supprimes);
        using var apres = _racine.OpenSubKey(@"Explorer\ComDlg32\OpenSavePidlMRU\txt");
        Assert.NotNull(apres);
        Assert.Empty(apres.GetValueNames());
    }

    [Fact]
    public void Sans_sous_cles_ne_touche_que_la_cle_visee()
    {
        using (var cle = _racine.CreateSubKey("RunMRU"))
        {
            cle.SetValue("a", "notepad\\1");
            using var sous = cle.CreateSubKey("Autre");
            sous.SetValue("garde", "1");
        }
        var categorie = new CategorieValeursRegistre("t", "T", "", _racine, "RunMRU");
        categorie.Nettoyer(categorie.Analyser(CancellationToken.None), null, CancellationToken.None);

        using var autre = _racine.OpenSubKey(@"RunMRU\Autre");
        Assert.Equal("1", autre!.GetValue("garde"));
    }

    [Fact]
    public void Vise_les_fichiers_d_historique_de_chaque_profil_et_rien_d_autre()
    {
        var donnees = Path.Combine(_bac, "User Data");
        foreach (var profil in new[] { "Default", "Profile 1" })
        {
            Directory.CreateDirectory(Path.Combine(donnees, profil, "Network"));
            File.WriteAllText(Path.Combine(donnees, profil, "Preferences"), "{}");
            File.WriteAllText(Path.Combine(donnees, profil, "History"), "h");
            File.WriteAllText(Path.Combine(donnees, profil, "Bookmarks"), "favoris");
            File.WriteAllText(Path.Combine(donnees, profil, "Login Data"), "mots de passe");
            File.WriteAllText(Path.Combine(donnees, profil, "Network", "Cookies"), "c");
        }
        var historique = new Hygie.Coeur.Nettoyage.CategorieDossiers("h", "h", "", "g",
            () => CatalogueConfidentialite.FichiersDeProfils(donnees, ["History", @"Network\Cookies"]));

        var chemins = historique.Analyser(CancellationToken.None).Elements.Select(e => Path.GetRelativePath(donnees, e.Chemin)).ToList();

        Assert.Equal(4, chemins.Count);
        Assert.Contains(@"Profile 1\Network\Cookies", chemins);
        Assert.DoesNotContain(chemins, c => c.Contains("Bookmarks") || c.Contains("Login Data"));
    }

    [Fact]
    public void Les_bases_des_navigateurs_exigent_leur_fermeture_et_les_cookies_sont_decoches()
    {
        var catalogue = CatalogueConfidentialite.Toutes(_racine);
        Assert.All(catalogue.Where(c => c.Groupe == "Navigateurs"), c => Assert.True(c.ExigeFermeture));
        Assert.All(catalogue.Where(c => c.Id.EndsWith("-cookies")), c => Assert.False(c.CocheeParDefaut));
        Assert.DoesNotContain(catalogue, c => c.Nom.Contains("mot de passe", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Ecrase_le_contenu_sans_changer_la_taille()
    {
        var fichier = Path.Combine(_bac, "secret.txt");
        var original = new byte[3_000_000];
        File.WriteAllBytes(fichier, original);

        Broyeur.Ecraser(fichier).Dispose();

        var apres = File.ReadAllBytes(fichier);
        Assert.Equal(original.Length, apres.Length);
        Assert.True(apres.Count(o => o != 0) > apres.Length / 2);
    }

    [Fact]
    public void Broie_un_dossier_entier_sans_suivre_les_jonctions()
    {
        var precieux = Path.Combine(_bac, "precieux");
        Directory.CreateDirectory(precieux);
        File.WriteAllText(Path.Combine(precieux, "garde.txt"), "à garder");
        var cible = Path.Combine(_bac, "a-broyer");
        Directory.CreateDirectory(Path.Combine(cible, "sous"));
        File.WriteAllText(Path.Combine(cible, "a.txt"), "a");
        File.WriteAllText(Path.Combine(cible, "sous", "b.txt"), "bb");
        File.SetAttributes(Path.Combine(cible, "a.txt"), FileAttributes.ReadOnly);
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe",
                   $"/c mklink /J \"{Path.Combine(cible, "lien")}\" \"{precieux}\"") { CreateNoWindow = true, UseShellExecute = false })!)
            p.WaitForExit();

        var bilan = Broyeur.Broyer([cible], null, CancellationToken.None);

        Assert.Equal(2, bilan.Broyes);
        Assert.Equal(3, bilan.Octets);
        Assert.True(File.Exists(Path.Combine(precieux, "garde.txt")));
        Assert.False(File.Exists(Path.Combine(cible, "a.txt")));
        // La jonction elle-même reste (on ne la traverse ni ne la détruit) : à retirer à la main.
        if (Directory.Exists(Path.Combine(cible, "lien")))
            Directory.Delete(Path.Combine(cible, "lien"));
    }

    [Fact]
    public void Refuse_les_dossiers_systeme_et_personnels_racines()
    {
        Assert.False(Broyeur.EstAutorise(@"C:\"));
        Assert.False(Broyeur.EstAutorise(Environment.GetFolderPath(Environment.SpecialFolder.Windows)));
        Assert.False(Broyeur.EstAutorise(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32")));
        Assert.False(Broyeur.EstAutorise(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)));
        Assert.False(Broyeur.EstAutorise(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + "\\"));
        Assert.True(Broyeur.EstAutorise(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "secret.txt")));
        Assert.Throws<InvalidOperationException>(() => Broyeur.Broyer([@"C:\"], null, CancellationToken.None));
    }

    /// <summary>Le disque virtuel des machines de GitHub ne répond pas à cette question.</summary>
    [Fact]
    public void Sait_dire_si_le_disque_systeme_est_un_SSD()
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true")
            Assert.NotNull(Disques.EstSsd(Environment.GetFolderPath(Environment.SpecialFolder.Windows)));
    }

    /// <summary>
    /// Trouvé chez GitHub, où le dépôt et les fichiers d'essai sont sur deux disques : le changement de nom déplaçait le
    /// fichier dans le dossier de travail, donc rien ne se broyait hors du disque d'Hygie.
    /// </summary>
    [Fact]
    public void Le_fichier_broye_change_de_nom_sans_changer_de_dossier()
    {
        var bac = Directory.CreateTempSubdirectory("hygie-nom-").FullName;
        try
        {
            var fichier = Path.Combine(bac, "secret.txt");
            File.WriteAllText(fichier, "secret");
            using (var flux = Broyeur.Ecraser(fichier))
            {
                CheminReel.Renommer(flux.SafeFileHandle, "0123456789");
                Assert.Equal("0123456789", Path.GetFileName(CheminReel.De(flux.SafeFileHandle)));
                Assert.Equal(["0123456789"], Directory.GetFiles(bac).Select(Path.GetFileName));
            }
        }
        finally { Directory.Delete(bac, recursive: true); }
    }
}
