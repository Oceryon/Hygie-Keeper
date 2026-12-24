using System.Text.RegularExpressions;

namespace Hygie.Tests;

/// <summary>Deux guides, une seule Hygie : ce qui s'ajoute à l'un s'ajoute à l'autre.</summary>
public sealed class GuidesTests
{
    private static readonly string Docs = Trouver();

    private static string Trouver()
    {
        var dossier = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dossier!.FullName, "Directory.Build.props")))
            dossier = dossier.Parent;
        return Path.Combine(dossier.FullName, "docs");
    }

    private static string Lire(string nom) => File.ReadAllText(Path.Combine(Docs, nom));

    [Fact]
    public void Les_deux_guides_ont_les_memes_parties_et_les_memes_images()
    {
        var (francais, anglais) = (Lire("guide.md"), Lire("guide.en.md"));
        Assert.Equal(Niveaux(francais), Niveaux(anglais));
        Assert.Equal(Images(francais), Images(anglais).Select(i => i.Replace("images/en/", "images/", StringComparison.Ordinal)));
        Assert.All(Images(anglais), i => Assert.StartsWith("images/en/", i));

        static IEnumerable<int> Niveaux(string t) => Regex.Matches(t, "^#+", RegexOptions.Multiline).Select(m => m.Length);
    }

    [Theory]
    [InlineData("guide.md")]
    [InlineData("guide.en.md")]
    [InlineData("../README.md")]
    [InlineData("../README.en.md")]
    public void Chaque_image_montree_existe(string nom) =>
        Assert.All(Images(Lire(nom)), i => Assert.True(File.Exists(Path.Combine(Docs, nom, "..", i)), i));

    private static List<string> Images(string t) => Regex.Matches(t, @"!\[[^\]]*\]\(([^)]+)\)|src=""(docs/[^""]+)""").Select(m => m.Groups[1].Value + m.Groups[2].Value).Where(i => !i.StartsWith("http", StringComparison.Ordinal)).ToList();
}
