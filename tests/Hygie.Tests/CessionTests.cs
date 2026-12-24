using Hygie.Coeur.Entretien;
using Hygie.Coeur.Optimisation;

namespace Hygie.Tests;

public sealed class CessionTests
{
    /// <summary>Le carnet du PC ne garde aucun mot de passe : promettre les clés Wi-Fi ferait effacer un PC pour rien.</summary>
    [Fact]
    public void Le_carnet_ne_promet_aucun_mot_de_passe()
    {
        var etape = Cession.Etapes(new(DateTime.Today, true, 0, [], false, []), DateTime.Today).Single(e => e.Cle == "programmes");
        Assert.Contains("Aucun mot de passe n'y est", etape.Detail);
    }

    private static readonly DateTime Midi = new(2026, 12, 24, 12, 0, 0);
    private static readonly EtatCession Pret = new(Midi.AddHours(-2), false, 0, [], true, []);

    private static EtapeCession Etape(EtatCession e, string cle) => Cession.Etapes(e, Midi).Single(x => x.Cle == cle);

    [Fact]
    public void Sans_copie_du_jour_la_premiere_etape_alerte()
    {
        Assert.Equal(Niveau.Bon, Etape(Pret, "copie").Niveau);
        Assert.Equal(Niveau.Alerte, Etape(Pret with { Copie = null }, "copie").Niveau);
        Assert.Equal(Niveau.Alerte, Etape(Pret with { Copie = Midi.AddDays(-2) }, "copie").Niveau);
        Assert.Contains("n'est pas complète", Etape(Pret with { CopieIncomplete = true }, "copie").Detail);
    }

    [Fact]
    public void L_effacement_vient_apres_tout_ce_qui_se_perd()
    {
        var cles = Cession.Etapes(Pret with { EnLigne = 3, Licences = ["Adobe"] }, Midi).Select(e => e.Cle).ToList();
        Assert.Equal("copie", cles[0]);
        Assert.Equal(["effacer", "compte"], cles[^2..]);
        Assert.Equal(cles.Count, cles.Distinct().Count());
    }

    [Fact]
    public void Un_disque_en_clair_se_reecrit()
    {
        Assert.Contains("suffit", Etape(Pret, Cession.Effacer).Detail);
        Assert.Contains("Nettoyer les données", Etape(Pret with { Chiffre = false }, Cession.Effacer).Detail);
        // Dans le doute, la voie la plus sûre.
        Assert.Contains("Nettoyer les données", Etape(Pret with { Chiffre = null }, Cession.Effacer).Detail);
        Assert.EndsWith("D: n'est pas touché sinon.", Etape(Pret with { AutresDisques = ["D:"] }, Cession.Effacer).Detail);
        Assert.EndsWith("D:, E: ne sont pas touchés sinon.", Etape(Pret with { AutresDisques = ["D:", "E:"] }, Cession.Effacer).Detail);
    }

    [Fact]
    public void Seules_les_licences_a_rendre_sont_nommees() => Assert.Equal(["Adobe", "Autodesk"],
        Cession.Licences(["Adobe Photoshop 2026", "Adobe Lightroom", "Adobe Acrobat Reader", "AutoCAD LT 2025", "Lecteur Adobe", "7-Zip"]));

    [Theory]
    [InlineData("Adobe Acrobat Reader")]
    [InlineData("Adobe Acrobat (64-bit)")]
    [InlineData("Adobe Refresh Manager")]
    public void Un_logiciel_gratuit_n_a_pas_de_licence_a_rendre(string nom) => Assert.Empty(Cession.Licences([nom]));

    [Fact]
    public void Ce_PC_se_lit() => Assert.NotEmpty(Cession.Etapes(Cession.Lire(CancellationToken.None), DateTime.Now));
}
