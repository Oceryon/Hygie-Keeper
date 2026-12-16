using System.IO.Compression;
using Hygie.Coeur.Systeme;
using Hygie.Installateur;

namespace Hygie.Tests;

public sealed class InstallateurTests : IDisposable
{
    private readonly string _bac = Directory.CreateTempSubdirectory("hygie-pose-").FullName;
    private string Cible => Path.Combine(_bac, "Hygie");

    public void Dispose() => Directory.Delete(_bac, recursive: true);

    private static MemoryStream Archive(params (string Nom, string Contenu)[] fichiers)
    {
        var flux = new MemoryStream();
        using (var zip = new ZipArchive(flux, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (nom, contenu) in fichiers)
                using (var e = new StreamWriter(zip.CreateEntry(nom).Open()))
                    e.Write(contenu);
        flux.Position = 0;
        return flux;
    }

    private void Poser(string version) => Pose.Installer(Archive(("Hygie.exe", version), ($"{version}.dll", "")), Cible, essais: 2);

    private string[] Contenu() => [.. Directory.GetFiles(Cible).Select(f => Path.GetFileName(f)).Order()];

    [Fact]
    public void Remplace_tout_et_ne_laisse_rien_a_cote()
    {
        Poser("1");
        Poser("2");

        Assert.Equal(["2.dll", "Hygie.exe"], Contenu());
        Assert.Equal([Cible], Directory.GetDirectories(_bac));
    }

    [Fact]
    public void Un_fichier_ouvert_laisse_l_ancienne_version_entiere()
    {
        Poser("1");
        using (File.Open(Path.Combine(Cible, "1.dll"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<IOException>(() => Poser("2"));

        Assert.Equal(["1.dll", "Hygie.exe"], Contenu());
        Poser("2");
        Assert.Equal(["2.dll", "Hygie.exe"], Contenu());
    }

    [Fact]
    public void Une_coupure_pendant_l_echange_se_rattrape()
    {
        Poser("1");
        Directory.Move(Cible, Cible + ".ancien");

        Assert.Throws<InvalidDataException>(() => Pose.Installer(Archive(("autre.txt", "")), Cible, essais: 1));

        Assert.Equal("1", File.ReadAllText(Path.Combine(Cible, "Hygie.exe")));
    }

    [Fact]
    public void Le_raccourci_remplace_ceux_des_anciens_noms()
    {
        File.WriteAllText(Path.Combine(_bac, "Hygie Cleaner.lnk"), "");

        Installation.PoserRaccourci(Path.Combine(Environment.SystemDirectory, "notepad.exe"), _bac);

        Assert.Equal(["Hygie Keeper.lnk"], Directory.GetFiles(_bac).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData("COR_PROFILER", true)]
    [InlineData("DOTNET_STARTUP_HOOKS", true)]
    [InlineData("PATH", false)]
    public void Les_variables_qui_chargent_du_code_ne_passent_pas(string nom, bool retiree) => Assert.Equal(retiree, MiseAJourHygie.EstVariableDotNet(nom));
}
