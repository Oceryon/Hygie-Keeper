using Hygie.Coeur.Entretien;
using Hygie.Coeur.Sauvegarde;

namespace Hygie.Tests;

public sealed class HorsDesDossiersTests : IDisposable
{
    private readonly string _bac = Directory.CreateTempSubdirectory("hygie-oublies-").FullName;

    public void Dispose() => Directory.Delete(_bac, recursive: true);

    private LieuxProgrammes Lieux => new(Path.Combine(_bac, "Roaming"), Path.Combine(_bac, "Local"), Path.Combine(_bac, "LocalLow"), _bac, Path.Combine(_bac, "Saved Games"), Path.Combine(_bac, "PF86"), Path.Combine(_bac, "Steam"));

    private void Poser(string relatif, string contenu = "contenu")
    {
        var f = Path.Combine(_bac, relatif);
        Directory.CreateDirectory(Path.GetDirectoryName(f)!);
        File.WriteAllText(f, contenu);
    }

    private IReadOnlyList<DossierOublie> Chercher(params string[] copies) => HorsDesDossiers.Chercher(Lieux, copies, CancellationToken.None);

    [Fact]
    public void Un_pc_sans_rien_ne_propose_rien() => Assert.Empty(Chercher());

    [Fact]
    public void Courriels_puis_jeux_avec_leur_taille()
    {
        Poser(@"Roaming\.minecraft\saves\Monde\level.dat");
        Poser(@"Roaming\Thunderbird\Profiles\abc\Mail\Inbox");
        Poser(@"Local\JeuDesIles\Saved\SaveGames\partie1.sav");
        Poser(@"Steam\userdata\1234\remote\x.bin");
        var lus = Chercher();
        Assert.Equal(["Thunderbird", "JeuDesIles", "Minecraft (Java)", "Parties Steam"], lus.Select(o => o.Nom));
        Assert.Equal(GenreOublie.Courriel, lus[0].Genre);
        Assert.Contains("mots de passe", lus[0].Remarque);
        Assert.All(lus, o => Assert.Equal(7, o.Taille));
    }

    /// <summary>Un jeu désinstallé laisse souvent son dossier, et Windows un desktop.ini dans « Parties enregistrées ».</summary>
    [Fact]
    public void Un_dossier_vide_ne_se_propose_pas()
    {
        Directory.CreateDirectory(Path.Combine(_bac, "Roaming", ".minecraft", "saves", "Vide"));
        Poser(@"Saved Games\desktop.ini");
        Assert.Empty(Chercher());
    }

    [Fact]
    public void Ce_que_la_sauvegarde_prend_deja_ne_se_propose_pas()
    {
        Poser(@"Saved Games\Jeu\partie.sav");
        Assert.Single(Chercher());
        Assert.Empty(Chercher(Path.Combine(_bac, "Saved Games")));
        Assert.Empty(Chercher(_bac));
    }

    /// <summary>Le « .ost » se refait tout seul depuis le serveur ; il pèse souvent plusieurs Go pour rien.</summary>
    [Fact]
    public void Outlook_ne_compte_que_s_il_a_une_archive()
    {
        Poser(@"Local\Microsoft\Outlook\compte.ost");
        Assert.Empty(Chercher());
        Poser(@"Local\Microsoft\Outlook\Archive.PST");
        Assert.Contains(".pst", Assert.Single(Chercher()).Nom);
    }

    [Fact]
    public void Un_jeu_unity_se_reconnait_a_ses_fichiers()
    {
        Poser(@"LocalLow\Studio\Jeu\Player.log");
        Poser(@"LocalLow\Studio\Autre\save01.dat");
        Poser(@"LocalLow\Studio\Encore\Saves\a.txt");
        Poser(@"LocalLow\Microsoft\Truc\save.dat");
        Assert.Equal(["Autre", "Encore"], Chercher().Select(o => o.Nom));
    }

    [Theory]
    [InlineData("partie.sav", true)]
    [InlineData("SaveSlot1.json", true)]
    [InlineData("settings.json", false)]
    [InlineData("save.log", false)]
    public void Une_partie_se_reconnait_a_son_nom(string nom, bool partie) => Assert.Equal(partie, HorsDesDossiers.EstUnePartie(new(nom)));

    [Fact]
    public void Ceder_ce_pc_les_nomme()
    {
        EtapeCession Autres(params string[] oublies) => Cession.Etapes(new(DateTime.Today, false, 0, [], true, []) { Oublies = oublies }, DateTime.Today).Single(e => e.Cle == "autres");
        Assert.Null(Autres().Niveau);
        Assert.Contains("Thunderbird, Balatro", Autres("Thunderbird", "Balatro").Detail);
        Assert.Equal("Sauvegarde › Copier", Autres("Thunderbird").Lien);
    }

    /// <summary>« saves » ne dit pas de quel jeu il vient : le disque de sauvegarde le note.</summary>
    [Fact]
    public void Le_lisez_moi_dit_d_ou_vient_chaque_dossier()
    {
        Poser(@"Roaming\.minecraft\saves\Monde\level.dat");
        Poser(@"Roaming\Factorio\saves\a.zip");
        var dossiers = Chercher().Select(o => o.Chemin).ToList();
        var racine = Directory.CreateDirectory(Path.Combine(_bac, "Disque")).FullName;
        CopieSauvegarde.Executer(CopieSauvegarde.Preparer(dossiers, racine, CancellationToken.None), DateTime.Now, 30, null, CancellationToken.None);
        var note = File.ReadAllText(Path.Combine(racine, CopieSauvegarde.LisezMoi));
        Assert.Contains($"- saves : {dossiers[0]}", note);
        Assert.Contains($"- saves (2) : {dossiers[1]}", note);
    }

    [EssaiReel]
    public void Ce_pc_se_lit() => Assert.All(HorsDesDossiers.Chercher([], CancellationToken.None), o => Assert.True(o.Taille > 0 && Directory.Exists(o.Chemin)));
}
