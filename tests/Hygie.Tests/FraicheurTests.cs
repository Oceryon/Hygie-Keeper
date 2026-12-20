using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

/// <summary>Le 20/12/2026, la liste de winget datait du lancement d'Hygie, plusieurs jours plus tôt.</summary>
public class FraicheurTests
{
    private DateTime _heure = new(2026, 12, 20, 10, 0, 0);

    private Fraicheur Creer() => new(TimeSpan.FromMinutes(30), () => _heure);

    [Fact]
    public void Se_lit_a_la_premiere_visite_puis_apres_une_demi_heure()
    {
        var f = Creer();
        Assert.True(f.Reprendre());
        Assert.False(f.Reprendre());
        _heure = _heure.AddMinutes(29);
        Assert.False(f.Reprendre());
        _heure = _heure.AddMinutes(1);
        Assert.True(f.Reprendre());
        Assert.False(f.Reprendre());
    }

    [Fact]
    public void Se_relit_apres_des_jours_allumee()
    {
        var f = Creer();
        f.Noter();
        _heure = _heure.AddDays(3);
        Assert.True(f.EstPerimee);
    }

    [Fact]
    public void Une_horloge_reculee_ne_fige_pas_la_page()
    {
        var f = Creer();
        f.Noter();
        _heure = _heure.AddDays(-1);
        Assert.True(f.EstPerimee);
    }

    [Fact]
    public void Un_echec_se_refait_sans_attendre()
    {
        var f = Creer();
        f.Noter();
        f.Oublier();
        Assert.True(f.Reprendre());
    }

    /// <summary>Une page qui retient « déjà chargée » par un simple oui ou non ne se relit plus jamais.</summary>
    [Fact]
    public void Aucune_page_ne_se_charge_une_fois_pour_toutes()
    {
        var dossier = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dossier!.FullName, "Directory.Build.props")))
            dossier = dossier.Parent;
        var fautives = Directory.EnumerateFiles(Path.Combine(dossier.FullName, "src", "Hygie.App", "VuesModeles"), "*.cs")
            .Where(f => System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(f),
                @"if \(_charg\w*\)\s*return;\s*_charg\w* = true;\s*(if|_ =)|if \(!_charg\w*\)"))
            .Select(Path.GetFileName);
        Assert.Empty(fautives);
    }
}
