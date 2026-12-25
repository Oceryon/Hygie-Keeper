using System.Text;
using Hygie.Coeur.Sauvegarde;

namespace Hygie.Tests;

public sealed class FavorisTests : IDisposable
{
    private readonly string _racine = Directory.CreateTempSubdirectory("hygie-favoris-").FullName;
    private static readonly DateTime Jour = new(2026, 12, 25, 10, 0, 0);

    public void Dispose() => Directory.Delete(_racine, recursive: true);

    private string Poser(string chemin, byte[] octets)
    {
        var complet = Path.Combine(_racine, chemin);
        Directory.CreateDirectory(Path.GetDirectoryName(complet)!);
        File.WriteAllBytes(complet, octets);
        return complet;
    }

    private const string Chrome = """
        {"checksum":"x","roots":{"bookmark_bar":{"type":"folder","name":"Barre","children":[
          {"type":"url","name":"Météo <jour> & nuit","url":"https://meteo.test/?a=1&b=\"2\""},
          {"type":"folder","name":"Cuisine","children":[{"type":"url","name":"","url":"https://recettes.test/"}]},
          {"type":"folder","name":"Vide","children":[]},
          {"type":"url","name":"Piège","url":"javascript:alert(1)"}]},
         "other":{"type":"folder","name":"Autres","children":[]},"synced":7}}
        """;

    private const string Firefox = """{"title":"","children":[{"title":"menu","children":[{"title":"Journal","uri":"https://journal.test/"},{"title":"Récents","uri":"place:sort=8"}]},{"title":"toolbar","children":[]}]}""";

    /// <summary>Le bloc le plus simple que le format permette : tout tel quel.</summary>
    private static byte[] MozLz4(string texte)
    {
        var o = Encoding.UTF8.GetBytes(texte);
        var longueur = new List<byte>();
        for (int reste = o.Length - 15; ; reste -= 255)
        {
            longueur.Add((byte)Math.Min(reste, 255));
            if (reste < 255)
                break;
        }
        return [.. "mozLz40\0"u8, .. BitConverter.GetBytes(o.Length), 0xF0, .. longueur, .. o];
    }

    private IReadOnlyList<FavorisNavigateur> Lire() => Favoris.Lister([("Chrome", Path.Combine(_racine, "chrome"))], Path.Combine(_racine, "firefox"));

    [Fact]
    public void Les_favoris_de_chaque_navigateur_se_lisent()
    {
        Poser(@"chrome\Default\Bookmarks", Encoding.UTF8.GetBytes(Chrome));
        Poser(@"firefox\ab12.default-release\bookmarkbackups\bookmarks-2026-12-24_1_x==.jsonlz4", MozLz4(Firefox));
        var tous = Lire();
        Assert.Equal(["Chrome", "Firefox"], tous.Select(f => f.Titre));
        Assert.Equal([2, 1], tous.Select(f => f.Sites));
        var page = Favoris.EnPage(tous[0]);
        Assert.StartsWith("<!DOCTYPE NETSCAPE-Bookmark-file-1>", page);
        Assert.Contains("HREF=\"https://meteo.test/?a=1&amp;b=&quot;2&quot;\">M", page);
        Assert.Contains("&lt;jour&gt; &amp; nuit", page);
        Assert.Contains("<H3>Cuisine</H3>", page);
        // Un site sans nom prend son adresse ; un programme déguisé en favori, une recherche ou un dossier vide restent dehors.
        Assert.Contains(">https://recettes.test/</A>", page);
        foreach (var absent in new[] { "javascript", "Vide", "Autres" })
            Assert.DoesNotContain(absent, page);
        Assert.Contains("Menu des marque-pages", Favoris.EnPage(tous[1]));
    }

    [Fact]
    public void Deux_profils_se_distinguent_par_le_nom_que_l_utilisateur_leur_a_donne()
    {
        Poser(@"chrome\Default\Bookmarks", Encoding.UTF8.GetBytes(Chrome));
        Poser(@"chrome\Default\Preferences", """{"profile":{"name":"Perso"}}"""u8.ToArray());
        Poser(@"chrome\Profile 1\Bookmarks", Encoding.UTF8.GetBytes(Chrome));
        Poser(@"chrome\Profile 2\Bookmarks", "{ pas du json"u8.ToArray());
        Assert.Equal(["Chrome - Perso", "Chrome - Profile 1"], Lire().Select(f => f.Titre).Order());
    }

    [Fact]
    public void Un_bloc_LZ4_se_deplie_repetitions_comprises()
    {
        // « ab » puis dix lettres recopiées deux crans plus tôt, puis « fin! ».
        Assert.Equal("abababababab" + "fin!", Encoding.ASCII.GetString(Favoris.Deplier([0x26, (byte)'a', (byte)'b', 2, 0, 0x40, .. "fin!"u8], 16)));
    }

    [Theory]
    [InlineData(new byte[] { 0x26, 97, 98, 9, 0 }, 12u)]    // recopie d'avant le début
    [InlineData(new byte[] { 0x26, 97, 98, 0, 0 }, 12u)]    // recul nul
    [InlineData(new byte[] { 0xF0, 255, 255 }, 9u)]         // longueur coupée
    [InlineData(new byte[] { 0x50, 97 }, 5u)]               // contenu coupé
    [InlineData(new byte[] { 0x10, 97 }, 5u)]               // plus court qu'annoncé
    [InlineData(new byte[] { 0x2F, 97, 98, 1, 0, 255, 0 }, 5u)] // plus long qu'annoncé
    [InlineData(new byte[] { 0x10, 97 }, uint.MaxValue)]    // taille folle
    public void Un_bloc_trafique_est_refuse(byte[] bloc, uint taille) => Assert.Throws<InvalidDataException>(() => Favoris.Deplier(bloc, taille));

    [Fact]
    public void Un_dossier_sans_fond_ne_fait_pas_tomber_Hygie()
    {
        var puits = string.Concat(Enumerable.Repeat("""{"name":"x","children":[""", 60)) + """{"name":"s","url":"https://s.test/"}""" + string.Concat(Enumerable.Repeat("]}", 60));
        // Trop profond pour être un vrai rangement : laissé, comme un JSON que Windows refuse de lire.
        Poser(@"chrome\Default\Bookmarks", Encoding.UTF8.GetBytes("{\"roots\":{\"bookmark_bar\":" + puits + "}}"));
        Assert.Empty(Lire());
    }

    // --- Dans la sauvegarde ---

    private static FavorisNavigateur Avec(int sites, string navigateur = "Chrome") => new(navigateur, "", Jour, [new("Barre", null, Enumerable.Range(1, sites).Select(i => new Favori($"Site {i}", $"https://s{i}.test/", [])).ToList())]);

    [Fact]
    public void La_sauvegarde_n_ecrit_que_ce_qui_a_change_et_en_garde_douze()
    {
        void Passer(int sites, int jour) => Favoris.TenirAJour(() => [Avec(sites)], _racine, Jour.AddDays(jour));
        Passer(3, 0);
        Passer(3, 1);
        Assert.Equal(Jour.Date, Assert.Single(Favoris.Sauves(_racine)).Date);
        for (int i = 2; i < 20; i++)
            Passer(i + 5, i);
        var sauves = Favoris.Sauves(_racine);
        Assert.Equal(Favoris.Gardes, sauves.Count);
        Assert.Equal(Jour.AddDays(19).Date, sauves[0].Date);
        // Deux navigateurs ne se chassent pas l'un l'autre.
        Favoris.TenirAJour(() => [Avec(1, "Edge")], _racine, Jour.AddDays(20));
        Assert.Equal(Favoris.Gardes + 1, Favoris.Sauves(_racine).Count);
    }

    [Fact]
    public void Un_navigateur_desinstalle_garde_ses_derniers_favoris()
    {
        Favoris.TenirAJour(() => [Avec(3)], _racine, Jour);
        Favoris.TenirAJour(() => [], _racine, Jour.AddDays(1));
        Assert.Single(Favoris.Sauves(_racine));
    }

    [Fact]
    public void Rendre_pose_le_dernier_etat_de_chacun_dans_un_dossier_neuf()
    {
        var (sauvegarde, documents) = (Path.Combine(_racine, "s"), Directory.CreateDirectory(Path.Combine(_racine, "docs")).FullName);
        Assert.Null(Favoris.Rendre(sauvegarde, documents));
        Favoris.TenirAJour(() => [Avec(3), Avec(2, "Edge")], sauvegarde, Jour);
        Favoris.TenirAJour(() => [Avec(4)], sauvegarde, Jour.AddDays(1));
        File.WriteAllText(Path.Combine(sauvegarde, Favoris.Dossier, "intrus.html"), "x");
        var rendu = Favoris.Rendre(sauvegarde, documents)!;
        Assert.Equal(["Chrome 2026-12-26.html", "Edge 2026-12-25.html"], Directory.GetFiles(rendu).Select(Path.GetFileName).Order());
        Assert.NotEqual(rendu, Favoris.Rendre(sauvegarde, documents));
    }

    /// <summary>Le dossier des favoris n'est la copie d'aucun dossier du PC : le contrôle, la reprise et la recherche le laissent.</summary>
    [Fact]
    public void Le_dossier_des_favoris_ne_passe_pour_la_copie_d_aucun_dossier_du_PC()
    {
        Assert.True(CopieSauvegarde.EstAHygie(Favoris.Dossier));
        Assert.True(CopieSauvegarde.EstAHygie("anciennes versions"));
        Assert.False(CopieSauvegarde.EstAHygie("Documents"));
        Assert.NotEqual(Favoris.Dossier, CopieSauvegarde.Noms([@"C:\Users\moi\" + Favoris.Dossier])[0].Nom);
        Favoris.TenirAJour(() => [Avec(3)], _racine, Jour);
        Directory.CreateDirectory(Path.Combine(_racine, "Documents"));
        Assert.Equal("Documents", Path.GetFileName(Assert.Single(RepriseFichiers.Dossiers(new SauvegardeTrouvee("PC", _racine, null))).Source));
    }
}
