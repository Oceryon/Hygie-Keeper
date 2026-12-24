using System.Text;
using Hygie.Coeur.Entretien;
using Hygie.Coeur.Supervision;
using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

public sealed class PannesRapprocheesTests
{
    private static readonly DateTime Debut = new(2026, 11, 1, 8, 0, 0);
    private static readonly List<DateTime> Allumages = Enumerable.Range(0, 20).Select(i => Debut.AddDays(i)).ToList();

    private static EchecService Echec(int jour, string nom = "Clavier", int numero = 7000, int? code = 1053) => new(Debut.AddDays(jour).AddSeconds(40), nom, nom, numero, code);

    private static IReadOnlyList<ServiceEnEchec> Regrouper(params EchecService[] echecs) => ServicesEnEchec.Regrouper(echecs, Allumages, _ => false);

    [Fact]
    public void Un_service_qui_echoue_a_chaque_allumage_se_dit_avec_sa_date()
    {
        var s = Assert.Single(Regrouper(Enumerable.Range(5, 15).SelectMany(j => new[] { Echec(j), Echec(j, numero: 7009, code: null) }).ToArray()));
        Assert.Equal((15, 15), (s.Demarrages, s.Sur));
        Assert.Equal("Échoue à chaque démarrage depuis le 06/11/2026.", s.Constat);
        Assert.Equal("Il n'a pas répondu à temps.", s.Motif);
    }

    [Fact]
    public void Un_incident_isole_ou_termine_ne_se_dit_pas()
    {
        Assert.Empty(Regrouper(Echec(18), Echec(19)));
        // Dix échecs le même jour ne font qu'un démarrage.
        Assert.Empty(Regrouper(Enumerable.Repeat(Echec(19), 10).ToArray()));
        // Réparé il y a dix jours.
        Assert.Empty(Regrouper(Enumerable.Range(0, 10).Select(j => Echec(j)).ToArray()));
        // Une fois sur cinq : un hasard, pas une panne installée.
        Assert.Empty(Regrouper(Echec(4), Echec(9), Echec(14), Echec(19)));
    }

    [Fact]
    public void Lit_les_evenements_de_windows()
    {
        object?[] cartes = ["Gestionnaire des cartes téléchargées", "%%50", Encoding.Unicode.GetBytes("MapsBroker\0")];
        Assert.Equal(new EchecService(Debut, "Gestionnaire des cartes téléchargées", "MapsBroker", 7023, 50), ServicesEnEchec.Decrire(7023, Debut, cartes).Single());
        Assert.Equal(unchecked((int)0x8007045B), ServicesEnEchec.Decrire(7024, Debut, ["BITS", "%%2147943515"]).Single().Code);
        Assert.Equal("Steam Client Service", ServicesEnEchec.Decrire(7009, Debut, ["30000", "Steam Client Service"]).Single().Nom);
        Assert.Equal("Spouleur", ServicesEnEchec.Decrire(7031, Debut, ["Spouleur", "1", "5000"]).Single().Nom);
        Assert.Equal(["wesp", "autre"], ServicesEnEchec.Decrire(7026, Debut, ["\r\ndam\r\nwesp\r\nautre"]).Select(e => e.Nom));
        Assert.Contains("(code 0x8007045B)", ServicesEnEchec.Dire(unchecked((int)0x8007045B)));
    }

    private static GroupePlantages Groupe(DateTime premier, int nombre = 4, string programme = "Atelier.exe", string? module = null) =>
        new(programme, NaturePlantage.Plantage, nombre, premier.AddDays(5), module, null, "", null, premier);

    private static readonly List<Evenement> Journal =
    [
        new(Debut.AddDays(9.8), "programmes", Gravite.Information, "Mis à jour : Pandoc"),
        new(Debut.AddDays(9.5), "programmes", Gravite.Information, $"Mis à jour : {Produit.Nom}"),
        new(Debut.AddDays(9), "versions", Gravite.Information, "Pilote graphique : nouvelle version"),
        new(Debut.AddDays(8.5), "programmes", Gravite.Information, "Mis à jour : Atelier Vidéo"),
        new(Debut.AddDays(8.4), "marche", Gravite.Information, "PC allumé"),
        new(Debut.AddDays(3), "programmes", Gravite.Information, "Installé : Trop vieux"),
    ];

    [Fact]
    public void Une_serie_se_rapproche_de_ce_qui_a_change_juste_avant()
    {
        var phrase = AvantPlantages.Dire(Groupe(Debut.AddDays(10)), Debut, Journal);
        Assert.StartsWith("Commence le 11/11. Dans les trois jours d'avant : Mis à jour : Atelier Vidéo (le 09/11) ; Mis à jour : Pandoc", phrase);
        Assert.DoesNotContain(Produit.Nom, phrase);
        Assert.DoesNotContain("Trop vieux", phrase);
        Assert.Contains("coïncidence", phrase);
        // Arrêté dans un pilote graphique : le pilote passe devant.
        Assert.Contains("d'avant : Pilote graphique", AvantPlantages.Dire(Groupe(Debut.AddDays(10), programme: "Jeu.exe", module: "amdxx64.dll"), Debut, Journal));
    }

    [Fact]
    public void Sans_certitude_sur_le_debut_rien_ne_se_dit()
    {
        Assert.Equal("", AvantPlantages.Dire(Groupe(Debut.AddDays(10), nombre: 1), Debut, Journal));
        // Déjà là au début de la période lue : il a pu commencer avant.
        Assert.Equal("", AvantPlantages.Dire(Groupe(Debut.AddDays(10)), Debut.AddDays(6), Journal));
        // La supervision ne tournait pas encore.
        Assert.Equal("", AvantPlantages.Dire(Groupe(Debut.AddDays(5)), Debut.AddDays(-10), Journal));
        Assert.Equal("", AvantPlantages.Dire(Groupe(Debut.AddDays(10)), Debut, []));
    }

    [Fact]
    public void Une_ouverture_qui_traine_ne_retient_pas_la_fenetre_mais_une_erreur_se_dit()
    {
        using var bloque = new ManualResetEventSlim();
        var depart = System.Diagnostics.Stopwatch.GetTimestamp();
        Lancement.SansGeler(bloque.Wait);
        Assert.True(System.Diagnostics.Stopwatch.GetElapsedTime(depart) < TimeSpan.FromSeconds(20));
        bloque.Set();
        Assert.Throws<InvalidOperationException>(() => Lancement.SansGeler(() => throw new InvalidOperationException("refus")));
    }
}
