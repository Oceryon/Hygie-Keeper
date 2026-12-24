using Hygie.Coeur.Demarrage;
using Hygie.Coeur.Supervision;
using Microsoft.Win32;

namespace Hygie.Tests;

[Collection("Sauvegardes")]
public sealed class AvantApresTests : IDisposable
{
    private static readonly DateTime Midi = new(2026, 12, 24, 12, 0, 0);
    private readonly string _dossier = Directory.CreateTempSubdirectory("hygie-avant-").FullName;
    private readonly string _cle = @"Software\Hygie.Tests\" + Guid.NewGuid().ToString("N");
    private readonly string _ancien = AvantApres.Fichier;

    public AvantApresTests() => AvantApres.Fichier = Path.Combine(_dossier, "avant-apres.json");

    public void Dispose()
    {
        AvantApres.Fichier = _ancien;
        Registry.CurrentUser.DeleteSubKeyTree(_cle, throwOnMissingSubKey: false);
        Directory.Delete(_dossier, recursive: true);
    }

    private static EtatPc Etat(GenreAjout genre, params (string Cle, string Valeur)[] choses) => new(Midi, false, new() { [genre] = choses.ToDictionary(c => c.Cle, c => c.Valeur) });

    private static IReadOnlyList<Ajout> Comparer(GenreAjout genre, (string, string)[] avant, (string, string)[] apres) => AvantApres.Comparer(Etat(genre, avant), Etat(genre, apres));

    [Fact]
    public void UneMiseAJour_NEstNiUnAjoutNiUnRetrait()
    {
        var ajouts = Comparer(GenreAjout.Programme, [("Outil 1.2.3", "1.2.3"), ("Stable", "7")], [("Outil 1.3.0", "1.3.0"), ("Stable", "7"), ("Neuf", "1")]);
        Assert.Equal(["Installé : Neuf", "Mis à jour : Outil 1.3.0"], ajouts.Select(a => a.Titre));
        Assert.Equal("1.2.3 → 1.3.0", ajouts[1].Detail);
        // Un service dont seul le numéro de version change dans le chemin est le même service.
        Assert.Empty(Comparer(GenreAjout.Service, [("Svc", @"C:\Outil\1.2.3\svc.exe")], [("Svc", @"C:\Outil\1.3.0\svc.exe")]));
        Assert.Equal("Service modifié : Svc", Assert.Single(Comparer(GenreAjout.Service, [("Svc", @"C:\Outil\svc.exe")], [("Svc", @"C:\Temp\autre.exe")])).Titre);
    }

    [Fact]
    public void DeuxVersionsCoteACote_RestentDeux()
    {
        var ajouts = Comparer(GenreAjout.Programme, [("Bibliothèque 14.0", "14.0")], [("Bibliothèque 14.0", "14.0"), ("Bibliothèque 15.0", "15.0")]);
        Assert.Equal("Installé : Bibliothèque 15.0", Assert.Single(ajouts).Titre);
    }

    /// <summary>Ce que Windows n'a pas laissé lire une fois sur deux ne doit pas passer pour cent services de plus.</summary>
    [Fact]
    public void UnePartieIllisible_NeSeComparePas()
    {
        var plein = Etat(GenreAjout.Service, ("A", "a"), ("B", "b"));
        Assert.Empty(AvantApres.Comparer(new(Midi, false, []), plein));
        Assert.Empty(AvantApres.Comparer(plein, new(Midi, false, [])));
    }

    [Fact]
    public void CeQuiSeLanceToutSeulVientEnTete()
    {
        var (avant, apres) = (new EtatPc(Midi, false, []), new EtatPc(Midi, false, []));
        foreach (var genre in Enum.GetValues<GenreAjout>())
        {
            avant.Parties[genre] = new() { ["parti"] = "x" };
            apres.Parties[genre] = new() { [genre switch { GenreAjout.Extension => "Edge | Default | abc", GenreAjout.Demarrage => "RegistreUtilisateur | venu", _ => "venu" }] = "Mon extension" };
        }
        var ajouts = AvantApres.Comparer(avant, apres);
        Assert.Equal(GenreAjout.Demarrage, ajouts[0].Genre);
        Assert.Equal("venu se lance maintenant au démarrage", ajouts[0].Titre);
        Assert.Equal(3, AvantApres.Lancements(ajouts));
        Assert.Contains(ajouts, a => a.Titre == "Nouvelle extension dans Edge : Mon extension");
        // Les départs après les arrivées.
        Assert.True(ajouts.SkipWhile(a => a.Nature != NatureChangement.Disparu).All(a => a.Nature == NatureChangement.Disparu));
        Assert.All(ajouts, a => Assert.DoesNotContain(" | ", a.Titre));
    }

    /// <summary>Un programme malveillant qui s'appellerait « Hygie » ne doit pas y gagner l'invisibilité.</summary>
    [Fact]
    public void UnNomNeCacheRien() =>
        Assert.Single(Comparer(GenreAjout.Demarrage, [], [("RegistreUtilisateur | Hygie", @"C:\Temp\x.exe")]));

    [Fact]
    public void LEtatDemandePasseAvantCeluiDUneMiseAJour()
    {
        AvantApres.Garder(Etat(GenreAjout.Programme, ("Demandé", "1")));
        var automatique = Etat(GenreAjout.Programme, ("Automatique", "1")) with { Automatique = true };
        AvantApres.GarderAvantMiseAJour(automatique with { Date = Midi.AddDays(1) });
        Assert.Contains("Demandé", AvantApres.Lire()!.Parties[GenreAjout.Programme].Keys);
        AvantApres.GarderAvantMiseAJour(automatique with { Date = Midi.AddDays(8) });
        Assert.Contains("Automatique", AvantApres.Lire()!.Parties[GenreAjout.Programme].Keys);
        // Entre deux mises à jour, la plus récente dit mieux ce que la prochaine aura changé.
        AvantApres.GarderAvantMiseAJour(automatique with { Date = Midi.AddDays(9) });
        Assert.Equal(Midi.AddDays(9), AvantApres.Lire()!.Date);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{\"Date\":\"2026-12-24T12:00:00\",\"Automatique\":false,\"Parties\":null}")]
    [InlineData("{\"Date\":\"2026-12-24T12:00:00\",\"Automatique\":false,\"Parties\":{\"Service\":null}}")]
    [InlineData("{\"Date\":\"2026-12-24T12:00:00\",\"Automatique\":false,\"Parties\":{\"Service\":{\"a\":null}}}")]
    [InlineData("{\"Date\":\"2026-12-24T12:00:00\",\"Automatique\":false,\"Parties\":{\"Inconnu\":{}}}")]
    [InlineData("{pas du json")]
    public void UnEtatAbime_VautAucunEtat(string texte)
    {
        File.WriteAllText(AvantApres.Fichier, texte);
        Assert.Null(AvantApres.Lire());
    }

    [Fact]
    public void CouperPuisRemettre_UnLancementAjoute()
    {
        using var utilisateur = Registry.CurrentUser.CreateSubKey(_cle + @"\utilisateur");
        using var machine = Registry.CurrentUser.CreateSubKey(_cle + @"\machine");
        using (var run = utilisateur.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
            run.SetValue("Outil 2.1", @"C:\Windows\notepad.exe");
        var gestion = new GestionnaireDemarrage(new(utilisateur, machine, _dossier, _dossier));
        var lancement = LancementAjoute.Chercheur(gestion)(new(GenreAjout.Demarrage, NatureChangement.Apparu, "RegistreUtilisateur | Outil", "", ""))!;
        Assert.True(lancement is { Actif: true, NecessiteAdmin: false });
        lancement.Changer(false);
        Assert.False(gestion.Lister().Single().EstActif);
        lancement.Changer(true);
        Assert.True(gestion.Lister().Single().EstActif);
        // Parti, il n'y a plus rien à couper.
        Assert.Null(LancementAjoute.Chercheur(gestion)(new(GenreAjout.Demarrage, NatureChangement.Disparu, "RegistreUtilisateur | Outil", "", "")));
    }

    /// <summary>Le vrai PC, lu deux fois de suite : tout se lit, et rien ne semble avoir changé.</summary>
    [Fact]
    public void CePc_LuDeuxFois_NAPasChange()
    {
        var (avant, manquees) = AvantApres.Observer(Midi);
        Assert.Empty(manquees);
        Assert.Equal(Enum.GetValues<GenreAjout>().Length, avant.Parties.Count);
        AvantApres.Garder(avant);
        Assert.Empty(AvantApres.Comparer(AvantApres.Lire()!, AvantApres.Observer(Midi).Etat));
    }
}
