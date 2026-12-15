using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

/// <summary>Le suivi est commun à tout le processus : d'autres essais y écrivent aussi, on ne cherche donc que ses propres lignes.</summary>
[Collection("Sauvegardes")]
public sealed class SuiviTests : IDisposable
{
    private readonly string _dossier = Directory.CreateTempSubdirectory("hygie-suivi-").FullName;
    private readonly string _avant = Suivi.Dossier;
    private readonly string _marque = Guid.NewGuid().ToString("N");

    public SuiviTests() => Suivi.Dossier = _dossier;

    public void Dispose()
    {
        Suivi.Fermer("essai");
        Suivi.Dossier = _avant;
        Suivi.TailleMaximale = 5L << 20;
        Directory.Delete(_dossier, recursive: true);
    }

    private List<string[]> Lignes()
    {
        using var flux = new FileStream(Directory.GetFiles(_dossier, "hygie-*.log").Single(), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return new StreamReader(flux).ReadToEnd().Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('\t')).ToList();
    }

    private void Lever(string texte)
    {
        try { throw new IOException(texte); }
        catch (IOException) { }
    }

    [Fact]
    public void Ferme_il_n_ecrit_rien()
    {
        Suivi.Noter("essai", _marque);
        Assert.False(Suivi.Actif);
        Assert.Empty(Directory.GetFiles(_dossier));
        Assert.Equal(3, Suivi.Mesurer("essai", "calcul", () => 3));
    }

    [Fact]
    public void Chaque_fait_tient_sur_une_ligne_de_quatre_champs()
    {
        Suivi.Ouvrir("essai");
        Suivi.Noter("essai", $"{_marque}\nsuite\tfin");
        Suivi.Mesurer("essai", "calcul", () => 3, v => v.ToString());
        Assert.StartsWith("calcul : 3, en ", Assert.Single(Lignes(), l => l[3].StartsWith("calcul"))[3]);
        Assert.All(Lignes(), l => Assert.Equal(4, l.Length));
        Assert.Equal($"{_marque} | suite fin", Assert.Single(Lignes(), l => l[3].Contains(_marque))[3]);
    }

    [Fact]
    public void Une_erreur_absorbee_s_ecrit_une_fois_puis_se_compte()
    {
        Suivi.Ouvrir("essai");
        for (int i = 0; i < 12; i++)
            Lever(_marque);
        var lignes = Lignes().Where(l => l[3].Contains(_marque)).ToList();
        Assert.Equal(2, lignes.Count);
        Assert.Equal(Suivi.Absorbee, lignes[0][1]);
        Assert.Contains("SuiviTests.Lever", lignes[0][3]);
        Assert.StartsWith("10 fois", lignes[1][3]);
    }

    [Fact]
    public void Une_page_discrete_ne_livre_aucun_nom()
    {
        Suivi.Ouvrir("essai");
        using (Suivi.Taire())
        {
            Lever(_marque);
            Suivi.NoterErreur("essai", new IOException(_marque));
            Assert.Throws<IOException>(() => Suivi.Mesurer<int>("essai", "échoue", () => throw new IOException(_marque)));
        }
        Assert.False(Suivi.Discret);
        Assert.DoesNotContain(Lignes(), l => l[3].Contains(_marque));
        Assert.Contains(Lignes(), l => l[3].StartsWith("IOException (0x"));
    }

    [Fact]
    public void Broyer_ne_laisse_pas_le_nom_du_fichier()
    {
        var fichier = Path.Combine(_dossier, _marque + ".txt");
        File.WriteAllText(fichier, "secret");
        Suivi.Ouvrir("essai");
        using (new FileStream(fichier, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Equal(1, Hygie.Coeur.Confidentialite.Broyeur.Broyer([fichier], null, default).Echecs);
        Assert.Equal(1, Hygie.Coeur.Confidentialite.Broyeur.Broyer([fichier], null, default).Broyes);
        Assert.DoesNotContain(Lignes(), l => l[3].Contains(_marque));
        Assert.Contains(Lignes(), l => l[2] == "broyeur" && l[3].StartsWith("1 broyés"));
    }

    [Fact]
    public void Le_fichier_s_arrete_a_sa_taille_maximale_et_les_vieux_partent()
    {
        var vieux = Path.Combine(_dossier, "hygie-20200101-000000-fenetre-1.log");
        File.WriteAllText(vieux, "");
        File.SetLastWriteTime(vieux, DateTime.Now - Suivi.Conservation - TimeSpan.FromDays(1));
        Suivi.TailleMaximale = 2000;
        Suivi.Ouvrir("essai");
        for (int i = 0; i < 100; i++)
            Suivi.Noter("essai", new string('x', 100));
        Assert.False(File.Exists(vieux));
        Assert.StartsWith("fichier plein", Lignes()[^1][3]);
        Assert.InRange(new FileInfo(Suivi.Fichier!).Length, 2000, 2500);
    }

    [Fact]
    public void Un_reglage_change_se_note_avec_son_avant_et_son_apres()
    {
        var avant = Preferences.Fichier;
        try
        {
            Preferences.Fichier = Path.Combine(_dossier, "preferences.json");
            Suivi.Ouvrir("essai");
            Preferences.Modifier(p => p.SeuilDisque = 20);
            Assert.Equal("SeuilDisque : 10 -> 20", Assert.Single(Lignes(), l => l[2] == "réglage")[3]);
        }
        finally { Preferences.Fichier = avant; }
    }
}
