using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

[Collection("Sauvegardes")]
public sealed class CleDeSecoursTests : IDisposable
{
    private const string Identifiant = "4F2A91C7-0D3B-4E6F-8A11-22B3C4D5E6F7", Cle = "000000-000011-000022-720885-000033-110000-123431-000044";
    private static readonly DateTime Jour = new(2026, 12, 24);
    private readonly string _bac = Directory.CreateTempSubdirectory("hygie-cle-").FullName, _ancien = Preferences.Fichier;

    public CleDeSecoursTests() => Preferences.Fichier = Path.Combine(_bac, "preferences.json");

    public void Dispose()
    {
        Preferences.Fichier = _ancien;
        Directory.Delete(_bac, recursive: true);
    }

    private static DisqueChiffre Disque(EtatChiffrement etat = EtatChiffrement.Protege, params string[] cles) => new("C:", "volume-c", etat, cles, true);

    [Theory]
    [InlineData(0u, 0u, EtatChiffrement.PasChiffre)]
    [InlineData(1u, 1u, EtatChiffrement.Protege)]
    [InlineData(2u, 1u, EtatChiffrement.Protege)]
    [InlineData(1u, 0u, EtatChiffrement.Ouvert)]
    [InlineData(3u, 0u, EtatChiffrement.PasChiffre)]
    [InlineData(null, 2u, EtatChiffrement.Verrouille)]
    [InlineData(null, null, EtatChiffrement.PasChiffre)]
    public void L_etat_se_deduit_de_ce_que_dit_Windows(uint? conversion, uint? protection, EtatChiffrement attendu) => Assert.Equal(attendu, CleDeSecours.Etat(conversion, protection));

    [Fact]
    public void L_avis_dit_ce_qui_manque()
    {
        AvisCle Avis(DisqueChiffre d, string? notee = null) => CleDeSecours.Juger(d, notee is null ? null : new() { Identifiant = notee, Date = Jour });
        Assert.Equal(Niveau.Information, Avis(Disque(EtatChiffrement.PasChiffre)).Niveau);
        Assert.Contains("aucune clé de récupération", Avis(Disque()).Texte);
        Assert.Contains("rien ne dit", Avis(Disque(cles: Identifiant)).Texte);
        Assert.Contains("suspendue", Avis(Disque(EtatChiffrement.Ouvert, Identifiant), Identifiant).Texte);
        Assert.Contains("a changé depuis le 24/12/2026", Avis(Disque(cles: "AUTRE"), Identifiant).Texte);
        Assert.Equal(new(Niveau.Bon, "C: est chiffré, et sa clé est à l'abri depuis le 24/12/2026."), Avis(Disque(cles: ["AUTRE", Identifiant]), Identifiant.ToLowerInvariant()));
    }

    /// <summary>Un PC sans disque chiffré n'a pas à en entendre parler sur l'Accueil.</summary>
    [Fact]
    public void L_accueil_ne_parle_que_des_disques_chiffres()
    {
        Assert.Empty(CleDeSecours.Points([Disque(EtatChiffrement.PasChiffre), Disque(EtatChiffrement.Verrouille)], new()));
        Assert.Equal(CleDeSecours.Page, Assert.Single(CleDeSecours.Points([Disque(EtatChiffrement.Cache)], new())).Page);
    }

    [Theory]
    [InlineData("4F2A91C7", true)]
    [InlineData(" 4f2a91c7-0d3b ", true)]
    [InlineData("{4F2A91C7-0D3B-4E6F-8A11-22B3C4D5E6F7}", true)]
    [InlineData("4F2A91", false)]
    [InlineData("4F2A91C8", false)]
    public void Une_copie_se_reconnait_au_debut_de_son_identifiant(string saisi, bool oui) => Assert.Equal(oui ? Identifiant : null, CleDeSecours.Reconnaitre(Disque(cles: ["AUTRE", Identifiant]), saisi));

    [Theory]
    [InlineData(Cle, true)]
    [InlineData("000000-000011-000022-720885-000033-110000-123431", false)]
    [InlineData("000000-000011-000022-720885-000033-110000-123431-000045", false)]
    [InlineData("000000-000011-000022-720896-000033-110000-123431-000044", false)]
    public void Une_cle_se_controle(string cle, bool oui) => Assert.Equal(oui, CleDeSecours.EstUneCle(cle));

    [Fact]
    public void La_cle_ne_s_enferme_pas_dans_son_disque()
    {
        string? Refus(string fichier, string? volume, int? physique, bool chiffre = false) =>
            CleDeSecours.Refus(fichier, Disque(cles: Identifiant), f => f.StartsWith('C') ? ("volume-c", 0) : (volume, physique), _ => chiffre);
        Assert.Contains("enfermée dedans", Refus(@"C:\Users\moi\cle.txt", null, null));
        Assert.Contains("même disque", Refus(@"D:\cle.txt", "volume-d", 0));
        Assert.Contains("chiffré lui aussi", Refus(@"E:\cle.txt", "volume-e", 1, chiffre: true));
        Assert.Null(Refus(@"E:\cle.txt", "volume-e", 1));
        Assert.Null(Refus(@"\\boite\partage\cle.txt", null, null));
    }

    [Fact]
    public void Le_fichier_dit_tout_ce_qu_il_faudra_le_jour_venu()
    {
        var fichier = Path.Combine(_bac, "cle.txt");
        CleDeSecours.Ecrire(fichier, CleDeSecours.Texte("C:", Identifiant, Cle, "SALON", Jour));
        var lu = File.ReadAllText(fichier);
        Assert.Contains($"Identifiant : {Identifiant}", lu);
        Assert.Contains($"Clé : {Cle}", lu);
        Assert.Contains("PC : SALON, disque C:, le 24/12/2026", lu);
    }

    [Fact]
    public void Seul_l_identifiant_est_retenu()
    {
        CleDeSecours.Noter(Disque(cles: Identifiant), Identifiant, true, Jour);
        Assert.Equal(Identifiant, CleDeSecours.Notee(Preferences.Lire(), Disque())!.Identifiant);
        Assert.Equal(["Date", "Identifiant", "ParHygie"], typeof(CleNotee).GetProperties().Select(p => p.Name).Order());
        File.WriteAllText(Preferences.Fichier, "{\"ClesDeSecours\":{\"a\":null,\"b\":{\"Identifiant\":null}}}");
        Assert.Empty(Preferences.Lire().ClesDeSecours);
    }

    [Fact]
    public void Ce_PC_se_lit_sans_droits() => Assert.Contains(CleDeSecours.Lire(), d => d.EstWindows);
}
