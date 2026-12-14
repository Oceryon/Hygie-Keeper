using NettoyeurPC.Coeur.Protection;

namespace NettoyeurPC.Tests;

public sealed class ProtectionTests : IDisposable
{
    private readonly string _bac = Path.Combine(Path.GetTempPath(), "NettoyeurPC.Tests", Guid.NewGuid().ToString("N"));
    private readonly string _etat;
    private readonly string _secret;

    public ProtectionTests()
    {
        _etat = Path.Combine(_bac, "etat", "protection.json");
        _secret = Path.Combine(_bac, "secret");
        Directory.CreateDirectory(Path.Combine(_secret, "sous"));
        File.WriteAllText(Path.Combine(_secret, "a.txt"), "confidentiel");
        File.WriteAllText(Path.Combine(_secret, "sous", "b.txt"), "aussi");
    }

    public void Dispose()
    {
        // Filet de sécurité : jamais laisser un dossier de test verrouillé derrière soi.
        if (Directory.Exists(_secret) && GestionnaireProtection.EstVerrouille(_secret))
            GestionnaireProtection.Verrouiller(_secret, false);
        if (Directory.Exists(_secret))
            File.SetAttributes(_secret, FileAttributes.Directory);
        Directory.Delete(_bac, recursive: true);
    }

    private GestionnaireProtection Ouvert()
    {
        var g = new GestionnaireProtection(_etat);
        g.DefinirMotDePasse("cheval-batterie");
        return g;
    }

    [Fact]
    public void Le_mot_de_passe_est_hache_et_verifie()
    {
        Ouvert();
        var contenu = File.ReadAllText(_etat);
        Assert.DoesNotContain("cheval-batterie", contenu);

        var relu = new GestionnaireProtection(_etat);
        Assert.True(relu.EstConfigure);
        Assert.False(relu.Ouvrir("mauvais"));
        Assert.True(relu.Ouvrir("cheval-batterie"));
    }

    [Fact]
    public void Refuse_un_mot_de_passe_court_et_toute_action_protection_fermee()
    {
        var g = new GestionnaireProtection(_etat);
        Assert.Throws<ArgumentException>(() => g.DefinirMotDePasse("court"));
        g.DefinirMotDePasse("cheval-batterie");
        g.Fermer();
        Assert.Throws<InvalidOperationException>(() => g.Proteger(_secret, true, true));
        Assert.Throws<InvalidOperationException>(() => g.DefinirMotDePasse("nouveau-mot"));
    }

    [Fact]
    public void Verrouille_tout_le_contenu_puis_le_rend()
    {
        var g = Ouvert();
        g.Proteger(_secret, masquer: true, verrouiller: true);

        Assert.True(GestionnaireProtection.EstVerrouille(_secret));
        Assert.Throws<UnauthorizedAccessException>(() => Directory.GetFiles(_secret));
        Assert.Throws<UnauthorizedAccessException>(() => File.ReadAllText(Path.Combine(_secret, "sous", "b.txt")));
        Assert.Throws<UnauthorizedAccessException>(() => Directory.Delete(_secret, recursive: true));

        var dossier = Assert.Single(g.Dossiers);
        g.Ouvrir(dossier);
        Assert.Equal("aussi", File.ReadAllText(Path.Combine(_secret, "sous", "b.txt")));
        Assert.False(new DirectoryInfo(_secret).Attributes.HasFlag(FileAttributes.Hidden));

        g.Refermer(dossier);
        Assert.True(new DirectoryInfo(_secret).Attributes.HasFlag(FileAttributes.Hidden));
        Assert.Throws<UnauthorizedAccessException>(() => File.ReadAllText(Path.Combine(_secret, "a.txt")));

        g.Retirer(dossier);
        Assert.Empty(new GestionnaireProtection(_etat).Dossiers);
        Assert.False(GestionnaireProtection.EstVerrouille(_secret));
        Assert.Equal("confidentiel", File.ReadAllText(Path.Combine(_secret, "a.txt")));
        Assert.Equal(FileAttributes.Directory, new DirectoryInfo(_secret).Attributes & (FileAttributes.Directory | FileAttributes.Hidden | FileAttributes.System));
    }

    [Fact]
    public void Masquer_seul_ne_verrouille_pas()
    {
        var g = Ouvert();
        g.Proteger(_secret, masquer: true, verrouiller: false);

        var attributs = new DirectoryInfo(_secret).Attributes;
        Assert.True(attributs.HasFlag(FileAttributes.Hidden) && attributs.HasFlag(FileAttributes.System));
        Assert.False(GestionnaireProtection.EstVerrouille(_secret));
        Assert.Equal("confidentiel", File.ReadAllText(Path.Combine(_secret, "a.txt")));
    }

    [Fact]
    public void Refuse_les_dossiers_sensibles()
    {
        var g = Ouvert();
        Assert.Throws<InvalidOperationException>(() => g.Proteger(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), true, true));
        Assert.Throws<InvalidOperationException>(() => g.Proteger(Environment.GetFolderPath(Environment.SpecialFolder.Windows), true, true));
        g.Proteger(_secret, true, false);
        Assert.Throws<InvalidOperationException>(() => g.Proteger(_secret, true, false));
    }

    [Fact]
    public void La_commande_de_secours_vise_la_regle_de_NettoyeurPC() =>
        Assert.Equal(@"icacls ""D:\x"" /remove:d *S-1-1-0", GestionnaireProtection.CommandeDeSecours(@"D:\x"));
}
