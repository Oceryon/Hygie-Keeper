using System.Text.Json;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Pilotes;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Securite;
using Hygie.Coeur.Suggestions;
using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

[Collection("Pilotes du magasin")]
public sealed class AccueilEtSuggestionsTests : IDisposable
{
    private static readonly DateTime Maintenant = new(2026, 12, 20, 18, 0, 0);
    private const long Mo = 1L << 20, Go = 1L << 30;

    private readonly string _inf = Examen.DossierPilotes, _bac = Directory.CreateTempSubdirectory("hygie-pilotes-").FullName;

    public AccueilEtSuggestionsTests() => Examen.DossierPilotes = _bac;

    public void Dispose()
    {
        Examen.DossierPilotes = _inf;
        Directory.Delete(_bac, true);
    }

    // --- Accueil ---

    [Theory]
    [InlineData("Nettoyage", "2 Go récupérables.", "Nettoyer")]
    [InlineData("Mises à jour", "3 logiciels ont une version plus récente.", "Choisir")]
    [InlineData("Mises à jour › Hygie Keeper", "La version 2 est disponible.", "Mettre à jour")]
    [InlineData("Sécurité › Protections", "À revoir : Pare-feu.", "Corriger")]
    [InlineData("Supervision › En direct", "Fatigué.", "Voir")]
    [InlineData("Nettoyage", "Non vérifié : accès refusé.", "Voir")]
    public void Le_bouton_dit_son_geste(string page, string detail, string attendu) =>
        Assert.Equal(attendu, new PointVerifie("x", detail, Niveau.Information, page).Geste);

    [Fact]
    public void L_accueil_refait_le_tour_chaque_jour()
    {
        var verification = new DerniereVerification(Maintenant, []);
        Assert.False(verification.EstARefaire(Maintenant.AddHours(19)));
        Assert.True(verification.EstARefaire(Maintenant.AddHours(21)));
        Assert.True(verification.EstARefaire(Maintenant.AddDays(30)));
        Assert.True(verification.EstARefaire(Maintenant.AddMinutes(-5)));
    }

    // --- Failles ---

    private static Faille Faille(string correction) => new("CVE-2026-1", 8, Maintenant, false, false, correction);

    [Fact]
    public void Ce_qui_corrige_une_faille_passe_devant_et_se_nomme()
    {
        MiseAJour anodine = new("Carnet", "Outils.Carnet", "1.0", "1.1", "winget"), urgente = new("Navigateur", "Libre.Navigateur", "128.0", "129.1", "winget");
        LogicielTouche[] touches = [new("Navigateur", "128.0", false, [Faille("129.1")], "129.1"), new("Carnet", "1.0", false, [Faille("2.0")], "2.0")];
        Assert.True(urgente.Corrige(touches));
        Assert.False(anodine.Corrige(touches));
        Assert.False(urgente.Corrige([]));

        var dite = Assert.Single(MisesAJourAttendues.Donner(null, "1", [anodine, urgente], new HashSet<string> { urgente.Id }));
        Assert.Equal(["Navigateur", "Carnet"], dite.Elements.Select(e => e.Nom));
        Assert.Contains("elle corrige une faille connue : Navigateur.", dite.Raison);
        Assert.EndsWith("corrige une faille connue", dite.Elements[0].Detail);
        Assert.Equal("2 logiciels ont une version plus récente, dont 1 corrige une faille connue.", VerificationGenerale.Logiciels(2, 1).Detail);
        Assert.True(MisesAJourAttendues.Est(dite));
    }

    // --- Place à gagner ---

    private static Suggestion Dite(string id, long taille) => new(id, id, "", 1, null, [new(TypeElement.Information, "x", "", taille, "x")]);

    [Fact]
    public void La_place_a_gagner_ne_compte_que_ce_qui_peut_partir()
    {
        Assert.Equal("", Suggestion.GainTexte([]));
        Assert.Equal("", Suggestion.GainTexte([Dite("telechargements", 50 * Mo)]));
        Assert.Equal("", Suggestion.GainTexte([Dite("croissance", 80 * Go)]));
        Assert.Equal($"jusqu'à {FormatTaille.Texte(6 * Go)} à gagner",
            Suggestion.GainTexte([Dite("telechargements", 2 * Go), Dite("programmes", 3 * Go), Dite("anciens-pilotes", Go), Dite("croissance", 80 * Go)]));
    }

    // --- Anciens pilotes ---

    [Fact]
    public void Les_anciens_pilotes_se_proposent_quand_ils_pesent_et_partent_une_fois_retires()
    {
        PaquetPilote Paquet(string publie, int version) => new(publie, "graphique.inf", "Exemple", "Display", new(version, 0), null);
        AncienPilote[] anciens = [new(Paquet("oem1.inf", 1), Paquet("oem3.inf", 3), 400 * Mo), new(Paquet("oem2.inf", 2), Paquet("oem3.inf", 3), 900 * Mo)];
        Assert.Empty(Examen.Pilotes(anciens[..1]));
        var dite = Assert.Single(Examen.Pilotes(anciens));
        Assert.Equal(["oem2.inf", "oem1.inf"], dite.Elements.Select(e => e.Cible));
        Assert.Equal("Mises à jour › Anciens pilotes", dite.Suite!.Cible);

        File.WriteAllText(Path.Combine(_bac, "oem1.inf"), "");
        var relu = JsonSerializer.Deserialize<ResultatExamen>(JsonSerializer.Serialize(new ResultatExamen(Maintenant, [dite], [])))!;
        Assert.Equal("oem1.inf", Assert.Single(Assert.Single(Examen.Actualiser(relu, new HashSet<string>()).Suggestions).Elements).Cible);
    }
}
