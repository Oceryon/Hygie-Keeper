using Hygie.Coeur.Systeme;
using Xunit;

namespace Hygie.Tests;

public sealed class MigrationTests : IDisposable
{
    private readonly string _racine = Path.Combine(Path.GetTempPath(), "hygie-migration-" + Guid.NewGuid().ToString("N"));

    public MigrationTests() => Directory.CreateDirectory(_racine);

    public void Dispose() => Directory.Delete(_racine, true);

    private string Ancien(string relatif) => Path.Combine(_racine, Migration.AncienNom, relatif);
    private string Nouveau(string relatif) => Path.Combine(_racine, "Hygie", relatif);

    private static void Ecrire(string chemin, string texte)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(chemin)!);
        File.WriteAllText(chemin, texte);
    }

    [Fact]
    public void SansAncienDossier_NeFaitRien()
    {
        Assert.Null(Migration.MigrerDonnees(_racine));
        Assert.False(Directory.Exists(Nouveau("")));
    }

    [Fact]
    public void DeplaceLeDossierEntier_ProtectionComprise()
    {
        Ecrire(Ancien("protection.json"), "[1]");
        Ecrire(Ancien(@"journaux\a.log"), "x");

        Assert.NotNull(Migration.MigrerDonnees(_racine));

        Assert.Equal("[1]", File.ReadAllText(Nouveau("protection.json")));
        Assert.True(File.Exists(Nouveau(@"journaux\a.log")));
        Assert.False(Directory.Exists(Ancien("")));
        Assert.Null(Migration.MigrerDonnees(_racine));
    }

    [Fact]
    public void LesDeuxExistent_CompleteSansJamaisEcraser()
    {
        Ecrire(Ancien("protection.json"), "ancien");
        Ecrire(Ancien("exclusions.txt"), "C:\\garder");
        Ecrire(Nouveau("protection.json"), "nouveau");

        Assert.NotNull(Migration.MigrerDonnees(_racine));

        Assert.Equal("nouveau", File.ReadAllText(Nouveau("protection.json")));
        Assert.Equal("C:\\garder", File.ReadAllText(Nouveau("exclusions.txt")));
        Assert.True(File.Exists(Ancien("protection.json")));
        Assert.Null(Migration.MigrerDonnees(_racine));
    }
}
