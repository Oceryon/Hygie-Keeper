using Hygie.Coeur.Espace;
using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

[Collection("Sauvegardes")]
public sealed class RangementTests : IDisposable
{
    private static readonly DateTime Midi = new(2026, 12, 24, 12, 0, 0);
    private readonly string _dossier = Directory.CreateTempSubdirectory("hygie-rangement-").FullName;
    private readonly Func<IReadOnlyList<Endroit>> _avant = Rangement.Lister;
    private readonly string _ancien = Rangement.Carnet, _donnees = Directory.CreateTempSubdirectory("hygie-carnet-").FullName;
    private string Range => Path.Combine(_dossier, Rangement.SousDossier);

    public RangementTests()
    {
        Rangement.Lister = () => [new("Téléchargements", _dossier)];
        // Un dossier qui n'existe pas encore, comme au premier lancement, et jamais celui de l'utilisateur.
        Rangement.Carnet = Path.Combine(_donnees, "neuf", "rangements.json");
    }

    public void Dispose()
    {
        Rangement.Lister = _avant;
        Rangement.Carnet = _ancien;
        Directory.Delete(_donnees, recursive: true);
        Directory.Delete(_dossier, recursive: true);
    }

    private string Poser(string nom, int jours = 30, string contenu = "x")
    {
        var chemin = Path.Combine(_dossier, nom);
        Directory.CreateDirectory(Path.GetDirectoryName(chemin)!);
        File.WriteAllText(chemin, contenu);
        File.SetCreationTime(chemin, Midi.AddDays(-jours));
        File.SetLastWriteTime(chemin, Midi.AddDays(-jours));
        return chemin;
    }

    private string[] Restes() => Directory.GetFiles(_dossier).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal).ToArray();

    [Fact]
    public void SeulCeQuiSeReconnaitBouge()
    {
        foreach (var nom in new[] { "plage.JPG", "facture.pdf", "installe.exe", "Jeu.lnk", "site.url", "greffon.dll", "inconnu.xyz", "sansextension", @"Roman\chapitre.docx" })
            Poser(nom);
        Poser("vide.mp4", contenu: "");
        Poser("film.mkv");
        Poser("film.mkv.part");
        File.SetAttributes(Poser("cache.pdf"), FileAttributes.Hidden);
        Assert.Equal([("facture.pdf", "Documents"), ("plage.JPG", "Images"), ("installe.exe", "Programmes")],
            Rangement.Prevoir(_dossier, 7, Midi).Select(f => (Path.GetFileName(f.Chemin), f.Dossier)));
    }

    /// <summary>Un fichier copié hier garde sa vieille date d'écriture : c'est son arrivée qui compte.</summary>
    [Fact]
    public void CeQuiVientDArriver_Reste()
    {
        Poser("vieux.pdf", 40);
        File.SetCreationTime(Poser("copie.pdf", 40), Midi.AddDays(-1));
        Assert.Equal("vieux.pdf", Path.GetFileName(Assert.Single(Rangement.Prevoir(_dossier, 7, Midi)).Chemin));
        Assert.Equal(2, Rangement.Prevoir(_dossier, 0, Midi).Count);
    }

    [Fact]
    public void RangerPuisDefaire_RendToutCommeAvant()
    {
        Poser("plage.jpg", contenu: "neuve");
        Poser("facture.pdf", 400);
        Poser("notes.xyz");
        Directory.CreateDirectory(Path.Combine(Range, @"Images\2026"));
        File.WriteAllText(Path.Combine(Range, @"Images\2026\plage.jpg"), "ancienne");
        var bilan = Rangement.Ranger(_dossier, Rangement.Prevoir(_dossier, 7, Midi), parAnnee: true, Midi);
        Assert.Equal(2, bilan.Faits);
        Assert.Empty(bilan.Laisses);
        Assert.Equal(["notes.xyz"], Restes());
        // Deux photos du même nom : aucune n'écrase l'autre.
        Assert.Equal("ancienne", File.ReadAllText(Path.Combine(Range, @"Images\2026\plage.jpg")));
        Assert.Equal("neuve", File.ReadAllText(Path.Combine(Range, @"Images\2026\plage (2).jpg")));
        Assert.True(File.Exists(Path.Combine(Range, @"Documents\2025\facture.pdf")));

        var retour = Rangement.Defaire(Rangement.Dernier(_dossier)!);
        Assert.Equal((2, 0), (retour.Faits, retour.Laisses.Count));
        Assert.Equal(["facture.pdf", "notes.xyz", "plage.jpg"], Restes());
        Assert.Equal("neuve", File.ReadAllText(Path.Combine(_dossier, "plage.jpg")));
        // Les dossiers qu'il a créés partent, celui qui servait déjà reste.
        Assert.False(Directory.Exists(Path.Combine(Range, "Documents")));
        Assert.True(File.Exists(Path.Combine(Range, @"Images\2026\plage.jpg")));
        Assert.Null(Rangement.Dernier(_dossier));
    }

    [Fact]
    public void CeQuiABougeDepuis_NEstPasTouche()
    {
        Poser("a.pdf");
        Poser("b.pdf");
        Poser("c.pdf");
        Rangement.Ranger(_dossier, Rangement.Prevoir(_dossier, 7, Midi), false, Midi);
        File.Delete(Path.Combine(Range, @"Documents\a.pdf"));
        Poser("b.pdf", contenu: "une autre");
        var bilan = Rangement.Defaire(Rangement.Dernier(_dossier)!);
        Assert.Equal(1, bilan.Faits);
        Assert.Equal(["a.pdf", "b.pdf"], bilan.Laisses);
        Assert.Equal("une autre", File.ReadAllText(Path.Combine(_dossier, "b.pdf")));
        Assert.True(File.Exists(Path.Combine(Range, @"Documents\b.pdf")));
    }

    [Fact]
    public void UnFichierOuvert_Reste()
    {
        using (new FileStream(Poser("ouvert.pdf"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Poser("libre.pdf");
            var bilan = Rangement.Ranger(_dossier, Rangement.Prevoir(_dossier, 7, Midi), false, Midi);
            Assert.Equal(["ouvert.pdf"], bilan.Laisses);
            Assert.Equal(1, bilan.Faits);
        }
        Assert.Equal(["ouvert.pdf"], Restes());
    }

    /// <summary>Le carnet se modifie sans droits : il ne doit pas faire déplacer à Hygie administrateur ce qu'elle n'a pas rangé.</summary>
    [Fact]
    public void DefaireSeReprend_QuandUnFichierEtaitOuvert()
    {
        Poser("facture.pdf");
        Poser("plage.jpg");
        Rangement.Ranger(_dossier, Rangement.Prevoir(_dossier, 7, Midi), parAnnee: false, Midi);
        using (new FileStream(Path.Combine(Range, @"Images\plage.jpg"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var bilan = Rangement.Defaire(Rangement.Dernier(_dossier)!);
            Assert.Equal((1, "plage.jpg"), (bilan.Faits, Assert.Single(bilan.Laisses)));
        }
        Assert.Equal("plage.jpg", Assert.Single(Rangement.Dernier(_dossier)!.Deplacements).Ancien);
        Assert.Equal(1, Rangement.Defaire(Rangement.Dernier(_dossier)!).Faits);
        Assert.Equal(["facture.pdf", "plage.jpg"], Restes());
        Assert.Null(Rangement.Dernier(_dossier));
    }

    [Fact]
    public void UnCarnetFabrique_NeFaitRienSortir()
    {
        var ailleurs = Directory.CreateTempSubdirectory("hygie-ailleurs-").FullName;
        try
        {
            var prive = Path.Combine(ailleurs, "prive.txt");
            File.WriteAllText(prive, "secret");
            Assert.Throws<IOException>(() => Rangement.Defaire(new(Midi, ailleurs, [new("a.txt", "prive.txt")])));
            Assert.Throws<IOException>(() => Rangement.Ranger(ailleurs, [new(prive, "Documents", 6, Midi)], false, Midi));

            Directory.CreateDirectory(Range);
            File.WriteAllText(Path.Combine(Range, "bon.txt"), "x");
            var piege = Path.GetRelativePath(Range, prive);
            var bilan = Rangement.Defaire(new(Midi, _dossier, [new("vole.txt", piege), new("vole.txt", prive), new(@"..\sorti.txt", "bon.txt"), new("bon.txt:flux", "bon.txt"), new("..", "bon.txt")]));
            Assert.Equal(0, bilan.Faits);
            Assert.Equal("secret", File.ReadAllText(prive));
            Assert.Empty(Restes());
            Assert.True(File.Exists(Path.Combine(Range, "bon.txt")));
        }
        finally { Directory.Delete(ailleurs, recursive: true); }
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[null, {\"Dossier\":null}, {\"Dossier\":\"C:\\\\\",\"Deplacements\":null}]")]
    public void UnCarnetAbime_NEmpechePasDeRanger(string contenu)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Rangement.Carnet)!);
        File.WriteAllText(Rangement.Carnet, contenu);
        Assert.Null(Rangement.Dernier(_dossier));
        Poser("a.pdf");
        Assert.Equal(1, Rangement.Ranger(_dossier, Rangement.Prevoir(_dossier, 7, Midi), false, Midi).Faits);
        Assert.NotNull(Rangement.Dernier(_dossier));
    }

    /// <summary>En administrateur, les dossiers sont tenus pendant le déplacement : rien ne doit rester derrière.</summary>
    [Fact]
    public void EnAdministrateur_LesDossiersSontTenus()
    {
        var avant = CheminReel.Exige;
        CheminReel.Exige = true;
        try
        {
            Poser("a.pdf");
            Assert.Equal(1, Rangement.Ranger(_dossier, Rangement.Prevoir(_dossier, 7, Midi), true, Midi).Faits);
            Assert.Single(Directory.GetFiles(_dossier, "*", SearchOption.AllDirectories));
            Assert.Equal(1, Rangement.Defaire(Rangement.Dernier(_dossier)!).Faits);
            Assert.Equal(["a.pdf"], Restes());
            Assert.False(Directory.Exists(Range));
        }
        finally { CheminReel.Exige = avant; }
    }
}
