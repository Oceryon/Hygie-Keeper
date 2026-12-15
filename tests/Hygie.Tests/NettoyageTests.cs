using System.Diagnostics;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

public sealed class NettoyageTests : IDisposable
{
    private readonly string _bac = Path.Combine(Path.GetTempPath(), "Hygie.Tests", Guid.NewGuid().ToString("N"));

    public NettoyageTests() => Directory.CreateDirectory(_bac);

    public void Dispose()
    {
        // Les jonctions d'abord, sans suivre : Directory.Delete récursif ne les traverse pas, mais restons explicites.
        foreach (var d in Directory.EnumerateDirectories(_bac, "*", SearchOption.AllDirectories)
                     .Where(d => (File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0).ToList())
            Directory.Delete(d);
        Directory.Delete(_bac, recursive: true);
    }

    private string Fichier(string relatif, int octets = 10, TimeSpan? age = null)
    {
        var chemin = Path.Combine(_bac, relatif);
        Directory.CreateDirectory(Path.GetDirectoryName(chemin)!);
        File.WriteAllBytes(chemin, new byte[octets]);
        if (age is { } a)
        {
            File.SetCreationTimeUtc(chemin, DateTime.UtcNow - a);
            File.SetLastWriteTimeUtc(chemin, DateTime.UtcNow - a);
        }
        return chemin;
    }

    private CategorieDossiers Categorie(params CibleDossier[] cibles) =>
        new("test", "Test", "", "Test", () => cibles);

    [Fact]
    public void Analyse_garde_les_fichiers_recents()
    {
        var racine = Path.Combine(_bac, "temp");
        Fichier(@"temp\vieux.tmp", 100, TimeSpan.FromDays(2));
        Fichier(@"temp\recent.tmp", 50);

        var analyse = Categorie(new CibleDossier(racine, AgeMinimal: TimeSpan.FromDays(1))).Analyser(CancellationToken.None);

        Assert.Single(analyse.Elements);
        Assert.EndsWith("vieux.tmp", analyse.Elements[0].Chemin);
        Assert.Equal(100, analyse.Taille);
    }

    [Fact]
    public void Ne_traverse_jamais_une_jonction()
    {
        var precieux = Fichier(@"documents\precieux.txt");
        var racine = Path.Combine(_bac, "temp");
        Fichier(@"temp\jetable.tmp");
        CreerJonction(Path.Combine(racine, "lien"), Path.Combine(_bac, "documents"));

        var categorie = Categorie(new CibleDossier(racine));
        var analyse = categorie.Analyser(CancellationToken.None);
        categorie.Nettoyer(analyse, null, CancellationToken.None);

        Assert.DoesNotContain(analyse.Elements, e => e.Chemin.Contains("precieux"));
        Assert.True(File.Exists(precieux));
        Assert.True(Directory.Exists(Path.Combine(racine, "lien")), "la jonction elle-même est laissée en place");
    }

    [Fact]
    public void Nettoyer_vide_les_sous_dossiers_mais_garde_la_racine()
    {
        var racine = Path.Combine(_bac, "cache");
        Fichier(@"cache\a.bin", 30);
        Fichier(@"cache\sous\b.bin", 20);
        var lecture = Fichier(@"cache\sous\lecture-seule.bin", 5);
        File.SetAttributes(lecture, FileAttributes.ReadOnly);

        var categorie = Categorie(new CibleDossier(racine));
        var bilan = categorie.Nettoyer(categorie.Analyser(CancellationToken.None), null, CancellationToken.None);

        Assert.Equal(3, bilan.Supprimes);
        Assert.Equal(55, bilan.OctetsLiberes);
        Assert.True(Directory.Exists(racine));
        Assert.False(Directory.Exists(Path.Combine(racine, "sous")));
    }

    [Fact]
    public void Un_fichier_verrouille_est_ignore_sans_erreur()
    {
        var racine = Path.Combine(_bac, "cache");
        var verrouille = Fichier(@"cache\ouvert.bin", 40);
        Fichier(@"cache\libre.bin", 60);

        var categorie = Categorie(new CibleDossier(racine));
        var analyse = categorie.Analyser(CancellationToken.None);
        ResultatNettoyage bilan;
        using (new FileStream(verrouille, FileMode.Open, FileAccess.Read, FileShare.None))
            bilan = categorie.Nettoyer(analyse, null, CancellationToken.None);

        Assert.Equal(1, bilan.Supprimes);
        Assert.Equal(1, bilan.Ignores);
        Assert.Equal(60, bilan.OctetsLiberes);
        Assert.True(File.Exists(verrouille));
    }

    [Fact]
    public void Le_motif_et_la_non_recursion_sont_respectes()
    {
        var racine = Path.Combine(_bac, "explorer");
        Fichier(@"explorer\thumbcache_256.db");
        Fichier(@"explorer\autre.db");
        Fichier(@"explorer\sous\thumbcache_32.db");

        var analyse = Categorie(new CibleDossier(racine, "thumbcache_*.db", Recursif: false)).Analyser(CancellationToken.None);

        Assert.Single(analyse.Elements);
        Assert.EndsWith("thumbcache_256.db", analyse.Elements[0].Chemin);
    }

    [Fact]
    public void Les_caches_chromium_suivent_les_profils()
    {
        var donnees = Path.Combine(_bac, "User Data");
        Fichier(@"User Data\Default\Preferences");
        Fichier(@"User Data\Profile 2\Preferences");
        Directory.CreateDirectory(Path.Combine(donnees, "Crashpad"));

        var cibles = CatalogueNettoyage.CachesChromium(donnees).Select(c => c.Racine).ToList();

        Assert.Contains(Path.Combine(donnees, "Default", "Cache"), cibles);
        Assert.Contains(Path.Combine(donnees, "Profile 2", "Code Cache"), cibles);
        Assert.Contains(Path.Combine(donnees, "ShaderCache"), cibles);
        Assert.DoesNotContain(cibles, c => c.Contains("Crashpad"));
        Assert.DoesNotContain(cibles, c => c.EndsWith("History") || c.Contains("Cookies"));
    }

    [Fact]
    public void Le_journal_trace_chaque_suppression()
    {
        var racine = Path.Combine(_bac, "cache");
        Fichier(@"cache\a.bin");
        var categorie = Categorie(new CibleDossier(racine));

        string chemin;
        using (var journal = JournalNettoyage.Ouvrir(Path.Combine(_bac, "journaux")))
        {
            chemin = journal.Chemin;
            categorie.Nettoyer(categorie.Analyser(CancellationToken.None), journal, CancellationToken.None);
        }

        Assert.Contains(File.ReadAllLines(chemin), l => l.StartsWith("supprimé") && l.EndsWith("a.bin"));
    }

    [Theory]
    [InlineData(0, "0 octet")]
    [InlineData(512, "512 octets")]
    [InlineData(1536, "1,5 Ko")]
    [InlineData(5L * 1024 * 1024 * 1024, "5,0 Go")]
    [InlineData(250L * 1024 * 1024, "250 Mo")]
    public void Les_tailles_sont_ecrites_en_francais(long octets, string attendu) =>
        Assert.Equal(attendu, FormatTaille.Texte(octets));

    [Fact]
    public void Le_catalogue_a_des_identifiants_uniques() =>
        Assert.Equal(CatalogueNettoyage.Toutes().Count, CatalogueNettoyage.Toutes().Select(c => c.Id).Distinct().Count());

    private static void CreerJonction(string lien, string cible)
    {
        using var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{lien}\" \"{cible}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
        })!;
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
    }
}
