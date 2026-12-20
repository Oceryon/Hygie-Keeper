using Hygie.Coeur.Programmes;
using Hygie.Coeur.Suggestions;
using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

public sealed class MisesAJourAttenduesTests
{
    private static readonly DateTime Maintenant = new(2026, 12, 20, 18, 0, 0);
    private static readonly MiseAJour Carnet = new("Carnet", "PetitsOutils.Carnet", "2.8", "2.9", "winget"),
        Atelier = new("Atelier", "StudioExemple.Atelier", "9.4", "9.5", "winget"),
        Edge = new("Microsoft Edge", "Microsoft.Edge", "128.0", "128.1", "winget");

    [Fact]
    public void Rien_n_attend_rien_ne_se_dit() => Assert.Empty(MisesAJourAttendues.Donner(null, "1.0.0", []));

    [Fact]
    public void Dit_la_nouvelle_hygie_puis_les_logiciels_avec_leur_version()
    {
        var dites = MisesAJourAttendues.Donner("2.0.0", "1.0.0", [Carnet, Atelier]);
        Assert.Equal(2, dites.Count);
        Assert.Contains("2.0.0", dites[0].Titre);
        Assert.Equal(new Suite("Voir la nouvelle version", TypeSuite.Page, VerificationGenerale.PageHygie), dites[0].Suite);
        Assert.StartsWith("2 logiciels", dites[1].Titre);
        Assert.Equal(VerificationGenerale.PageLogiciels, dites[1].Suite!.Cible);
        Assert.Equal(["2.8 → 2.9", "9.4 → 9.5"], dites[1].Elements.Select(e => e.Detail));
        Assert.StartsWith("1 logiciel à", MisesAJourAttendues.Donner(null, "1.0.0", [Carnet])[0].Titre);
    }

    /// <summary>La page n'en montre que cinq et l'Accueil trois : derrière des gigaoctets à libérer, elles resteraient invisibles.</summary>
    [Fact]
    public void Passent_devant_les_suggestions_de_l_examen()
    {
        var lourdes = Enumerable.Range(0, 6).Select(i => new Suggestion($"s{i}", "Place à gagner", "", 3, null, [new(TypeElement.Fichier, "x", "", 50L << 30, "x")]));
        var toutes = Reponses.Filtrer([.. lourdes, .. MisesAJourAttendues.Donner("2.0.0", "1.0.0", [Carnet])], new Dictionary<string, DateTime?>(), Maintenant);
        Assert.Equal(["hygie-2.0.0", MisesAJourAttendues.Logiciels], toutes.Take(2).Select(s => s.Id));
    }

    [Fact]
    public void Faire_taire_une_version_d_hygie_ne_tait_pas_la_suivante()
    {
        var ecartees = new Dictionary<string, DateTime?> { ["hygie-2.0.0"] = null };
        Assert.Empty(Reponses.Filtrer(MisesAJourAttendues.Donner("2.0.0", "1.0.0", []), ecartees, Maintenant));
        Assert.Single(Reponses.Filtrer(MisesAJourAttendues.Donner("2.0.1", "1.0.0", []), ecartees, Maintenant));
    }

    [Fact]
    public void Ce_qui_est_fait_n_attend_plus_et_edge_ne_compte_pas()
    {
        int annonces = 0;
        void Compter() => annonces++;
        MisesAJour.ProposeesChangees += Compter;
        try
        {
            MisesAJour.Annoncer([Carnet, Atelier, Edge]);
            Assert.Equal(["Carnet", "Atelier"], MisesAJour.Proposees!.Select(p => p.Nom));
            MisesAJour.Oublier(["petitsoutils.carnet"]);
            Assert.Equal(["Atelier"], MisesAJour.Proposees!.Select(p => p.Nom));
            Assert.Equal(2, annonces);
        }
        finally { MisesAJour.ProposeesChangees -= Compter; }
    }

    [Theory]
    [InlineData("AccueilVM.cs", "VeilleLogiciels.Change +=", "VeilleLogiciels.Suggestions()", "Attendues()")]
    [InlineData("SuggestionsVM.cs", "VeilleLogiciels.Change +=", "VeilleLogiciels.Suggestions()")]
    [InlineData("MisesAJourVM.cs", "VeilleLogiciels.Change +=", "MisesAJour.Oublier(")]
    public void Les_pages_suivent_ce_qui_attend(string fichier, params string[] attendus)
    {
        var dossier = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dossier!.FullName, "Directory.Build.props")))
            dossier = dossier.Parent;
        var source = File.ReadAllText(Path.Combine(dossier.FullName, "src", "Hygie.App", "VuesModeles", fichier));
        Assert.All(attendus, a => Assert.Contains(a, source));
    }
}
