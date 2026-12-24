using Hygie.Coeur.Entretien;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Suggestions;
using Hygie.Coeur.Supervision;
using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

public sealed class RapportMoisTests
{
    private const long Go = 1L << 30;
    private static readonly DateTime Decembre = new(2026, 12, 1), Noel = new(2026, 12, 24, 10, 0, 0);

    private static ReglageSauvegarde Copie(params int[] jours) => new()
    {
        Dossiers = [@"C:\Moi"], Volume = "v", Description = "le disque E:", Derniere = jours.Length == 0 ? null : Decembre.AddDays(jours[^1] - 1).AddHours(9), DernierEssai = Noel,
        Reussies = [.. jours.Select(j => Decembre.AddDays(j - 1))],
    };

    private static DerniereVerification Verifie(params PointVerifie[] points) => new(Noel.AddHours(-3), points);

    private static readonly DerniereVerification ToutVaBien = Verifie(new PointVerifie("Protections", "En place.", Niveau.Bon, "Sécurité"));

    private static SourcesRapport Sources(DerniereVerification? verification = null, ReglageSauvegarde? copie = null, IReadOnlyList<Evenement>? evenements = null, IReadOnlyList<Releve>? releves = null,
        IReadOnlyList<Plantage>? plantages = null, IReadOnlyList<DisquePlein>? disques = null) =>
        new(evenements ?? [], [], [], releves ?? [], plantages ?? [], disques ?? [], copie is null ? [] : [copie], verification);

    [Fact]
    public void RienAFaire_QuandToutVaBien() => Assert.Null(RapportMois.Etablir(Decembre, Sources(ToutVaBien, Copie(23, 24)), Noel).AFaire);

    /// <summary>Un disque qui meurt passe avant tout : le reste peut attendre qu'il soit copié.</summary>
    [Fact]
    public void UneSeuleChose_LaPlusGrave()
    {
        var verification = Verifie(new("Place libre", "C: 4 Go.", Niveau.Alerte, "Espace disque"), new("Mises à jour", "3.", Niveau.Information, "Mises à jour"),
            new("Santé des disques", "Défaillant.", Niveau.Alerte, "Supervision › En direct"));
        var aFaire = RapportMois.Etablir(Decembre, Sources(verification, Copie()), Noel).AFaire!;
        Assert.Equal(("Santé des disques : Défaillant.", "Supervision › En direct"), (aFaire.Titre, aFaire.Page));
        // Une copie vieille de trois semaines passe avant la place qui manque.
        Assert.StartsWith("Sauvegarde : ", RapportMois.Etablir(Decembre, Sources(Verifie(verification.Points[0]), Copie(1)), Noel).AFaire!.Titre);
        // Une simple information n'est pas une chose à faire.
        Assert.Null(RapportMois.Etablir(Decembre, Sources(Verifie(verification.Points[1]), Copie(24)), Noel).AFaire);
    }

    [Fact]
    public void SansSauvegardeNiVerification_LeDire()
    {
        Assert.Equal("Choisir où sauvegarder tes fichiers.", RapportMois.Etablir(Decembre, Sources(ToutVaBien), Noel).AFaire!.Titre);
        Assert.Equal("Lancer « Tout vérifier ».", RapportMois.Etablir(Decembre, Sources(null, Copie(24)), Noel).AFaire!.Titre);
        Assert.Equal("Lancer « Tout vérifier ».", RapportMois.Etablir(Decembre, Sources(ToutVaBien with { Date = Noel.AddDays(-9) }, Copie(24)), Noel).AFaire!.Titre);
        // Trois mois plus tôt, la question n'a plus de sens.
        Assert.Null(RapportMois.Etablir(Decembre.AddMonths(-2), Sources(), Noel).AFaire);
    }

    [Fact]
    public void LesSauvegardes_ComptentLesJoursEtLesTrous()
    {
        var ligne = RapportMois.Sauvegarde(Copie(2, 3, 4, 20, 24), Decembre, Noel)!;
        Assert.Equal(("5 jours avec une sauvegarde vers le disque E:", "La dernière le 24/12. Rien pendant 16 jours, à partir du 04/12.", Gravite.Attention), (ligne.Titre, ligne.Detail, ligne.Gravite));
        Assert.Equal(Gravite.Information, RapportMois.Sauvegarde(Copie(20, 24), Decembre, Noel)!.Gravite);
        // Jamais compté avant la version 1.38 : rien n'autorise à dire « aucune ».
        Assert.Null(RapportMois.Sauvegarde(Copie(), Decembre, Noel));
        Assert.Equal(Gravite.Alerte, RapportMois.Sauvegarde(Copie(2), Decembre.AddMonths(1), Noel.AddMonths(1))!.Gravite);
    }

    [Fact]
    public void Reussites_UneParJour_TroisMois()
    {
        var copie = new ReglageSauvegarde();
        for (int heure = 0; heure < 24 * 150; heure += 7)
            copie.NoterReussite(Decembre.AddHours(heure));
        Assert.InRange(copie.Reussies.Count, 99, 101);
        Assert.Equal(copie.Reussies.Count, copie.Reussies.Distinct().Count());
        // L'horloge a reculé : ce qui est daté du futur s'oublie.
        copie.NoterReussite(Decembre);
        Assert.Equal([Decembre], copie.Reussies);
    }

    [Fact]
    public void LaPlace_SeCompareAuDebutDuMois()
    {
        Releve R(int jour, long libre) => new(Decembre.AddDays(jour - 1).AddHours(12), [], true, new() { ["C:"] = libre * Go });
        var s = Sources(ToutVaBien, releves: [R(1, 200), R(15, 190), R(24, 180)], disques: [new("C:", 180 * Go, 400 * Go)]);
        var place = RapportMois.Etablir(Decembre, s, Noel).Parties.Single(p => p.Titre == "La place").Lignes[0];
        Assert.Equal(("C: 180 Go libres sur 400 Go", "20 Go de moins que le 01/12."), (place.Titre, place.Detail));
        // Un mois fini se lit sur ses relevés, pas sur le disque d'aujourd'hui.
        place = RapportMois.Etablir(Decembre, s with { Disques = [new("C:", 5 * Go, 400 * Go)] }, Noel.AddMonths(1)).Parties.Single(p => p.Titre == "La place").Lignes[0];
        Assert.Equal("C: 180 Go libres à la fin du mois", place.Titre);
    }

    [Fact]
    public void LesPannes_NeSeDisentQuUneFois()
    {
        var parties = RapportMois.Etablir(Decembre, Sources(ToutVaBien,
            evenements: [new(Noel, "plantages", Gravite.Attention, "Jeu a planté"), new(Noel, "accroches", Gravite.Alerte, "Winlogon : modifié")],
            plantages: [new(Noel, NaturePlantage.Plantage, "Jeu.exe"), new(Noel.AddDays(-1), NaturePlantage.Plantage, "Jeu.exe"), new(Noel, NaturePlantage.EcranBleu, "Windows", "0x9F"), new(Decembre.AddDays(-3), NaturePlantage.Plantage, "Vieux.exe")]), Noel).Parties;
        Assert.Equal(["1 écran bleu", "Jeu.exe a planté 2 fois"], parties.Single(p => p.Titre == "Les pannes").Lignes.Select(l => l.Titre));
        Assert.Equal(["Winlogon : modifié"], parties.Single(p => p.Titre == "À regarder").Lignes.Select(l => l.Titre));
    }

    [Fact]
    public void Annonce_UneFoisParMois_JamaisLePremier()
    {
        var trois = new DateTime(2027, 1, 3);
        Assert.Null(RapportMois.AAnnoncer(trois, null));
        Assert.Equal(Decembre, RapportMois.AAnnoncer(trois, Decembre.AddMonths(-1)));
        Assert.Null(RapportMois.AAnnoncer(trois, Decembre));
        Assert.Null(RapportMois.AAnnoncer(trois.AddDays(10), Decembre.AddMonths(-1)));
        Assert.Equal(Decembre, RapportMois.ParDefaut(trois));
        Assert.Equal(new DateTime(2027, 1, 1), RapportMois.ParDefaut(trois.AddDays(10)));
    }

    [Fact]
    public void LeTexteDitLaMemeChose()
    {
        var texte = RapportMois.Etablir(Decembre, Sources(ToutVaBien, Copie(23, 24)), Noel).Texte(Noel);
        Assert.StartsWith("Rapport du PC, décembre 2026", texte);
        Assert.Contains("Rien à faire.", texte);
        Assert.Contains("- 2 jours avec une sauvegarde vers le disque E:. La dernière le 24/12.", texte);
    }
}
