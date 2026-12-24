using Hygie.Coeur.Depannage;
using Hygie.Coeur.Entretien;
using Hygie.Coeur.Supervision;

namespace Hygie.Tests;

public sealed class DossierAideTests
{
    private static readonly DateTime Maintenant = new(2026, 12, 24, 10, 0, 0);
    private static readonly (string, string)[] Personne = [("Jeanne Martin", "[nom]"), ("jeanne.martin", "[nom]"), ("SALON-DE-JEANNE", "[PC]"), ("Livebox-4F2A", "[réseau]")];

    private static string Propre(string texte) => DossierAide.Nettoyer(texte, Personne);

    // --- Ce qui ne doit pas partir ---

    [Theory]
    [InlineData(@"C:\Users\Jeanne Martin\AppData\x.exe", @"C:\Users\[nom]\AppData\x.exe")]
    [InlineData(@"d:\users\paul\x.exe", @"d:\users\[nom]\x.exe")]
    [InlineData(@"C:\Users\Public\x.exe", @"C:\Users\Public\x.exe")]
    [InlineData("écris à a.b+c@d-e.exemple.fr.", "écris à [adresse].")]
    [InlineData("https://site.exemple/page?jeton=abc#x puis", "https://site.exemple/page puis")]
    [InlineData("clé ABCDE-12345-FGHIJ-67890-KLMNO", "clé [clé]")]
    [InlineData("compte S-1-5-21-111-222-333-1001", "compte [compte]")]
    [InlineData("carte 00:1A:2b:3C:4D:5E", "carte [adresse]")]
    [InlineData("box 192.168.1.1, 10.0.0.12, 172.20.3.4", "box [adresse], [adresse], [adresse]")]
    [InlineData("SALON-DE-JEANNE sur Livebox-4F2A", "[PC] sur [réseau]")]
    [InlineData("JEANNE et Martin", "[nom] et [nom]")]
    public void Rien_de_personnel_ne_reste(string texte, string attendu) => Assert.Equal(attendu, Propre(texte));

    /// <summary>Un texte troué n'aide personne : les versions et les mots voisins d'un nom restent.</summary>
    [Theory]
    [InlineData("Pilote 32.0.15.6094, Windows 10.0.26300")]
    [InlineData("Martinique, Jeanneton")]
    [InlineData("code 0x80070005 dans ntdll.dll")]
    [InlineData("compte S-1-5-18")]
    public void Ce_qui_aide_reste(string texte) => Assert.Equal(texte, Propre(texte));

    [Fact]
    public void Un_nom_de_compte_banal_ou_trop_court_n_abime_pas_le_texte()
    {
        const string texte = "Windows ne répond plus, le PC redémarre, l'utilisateur attend";
        Assert.Equal(texte, DossierAide.Nettoyer(texte, [("Utilisateur Windows", "[nom]"), ("PC", "[PC]"), ("ne", "[nom]"), ("", "[nom]")]));
    }

    // --- Ce qu'il contient ---

    [Fact]
    public void Le_texte_suit_l_ordre_des_questions()
    {
        var texte = DossierAide.EnTexte(" L'écran se fige ", new()
        {
            Plantages = [new("jeu.exe", NaturePlantage.Plantage, 4, Maintenant, "x.dll", null, "")],
            Programmes = [("Ancien", Maintenant.AddDays(-9)), ("Récent", Maintenant.AddDays(-1))],
            Journal = [new(Maintenant, "demarrage", Gravite.Information, "Se lance avec Windows : X")],
            NonLus = ["les services"],
        }, Maintenant);
        int Place(string mot) => texte.IndexOf(mot, StringComparison.Ordinal) is >= 0 and var i ? i : throw new Xunit.Sdk.XunitException($"« {mot} » absent");
        Assert.True(Place("L'écran se fige") < Place("jeu.exe : se ferme tout seul, 4 fois") && Place("jeu.exe") < Place("Récent") && Place("Récent") < Place("Ancien") && Place("Ancien") < Place("Se lance avec Windows"));
        Assert.Contains("les services", texte);
    }

    /// <summary>Les sites visités, les fichiers et les connexions ne regardent pas la personne qui aide.</summary>
    [Fact]
    public void Le_journal_ne_livre_que_les_changements_du_pc()
    {
        var texte = DossierAide.EnTexte("", new() { Journal = [new(Maintenant, "fichiers", Gravite.Information, "Fichier privé"), new(Maintenant, "comptes", Gravite.Information, "Connexion de nuit"), new(Maintenant, "services", Gravite.Information, "Service ajouté")] }, Maintenant);
        Assert.Contains("Service ajouté", texte);
        Assert.DoesNotContain("Fichier privé", texte);
        Assert.DoesNotContain("Connexion de nuit", texte);
        Assert.Contains("(à décrire)", texte);
        Assert.Contains("- rien", texte);
    }

    [Fact]
    public void Une_longue_liste_est_coupee_et_le_dit()
    {
        var texte = DossierAide.EnTexte("", new() { Programmes = Enumerable.Range(1, 20).Select(i => ($"P{i:00}", (DateTime?)Maintenant)).ToList() }, Maintenant);
        Assert.Contains("- et 5 autres\r\n", texte);
        Assert.DoesNotContain("P16", texte);
    }

    /// <summary>Le vrai texte de ce PC, avec ses vrais noms : aucun ne doit y rester.</summary>
    [EssaiReel]
    public void Ce_pc_ne_se_trahit_pas()
    {
        var releves = DossierAide.Lire(DateTime.Now);
        Assert.Empty(releves.NonLus);
        var identite = DossierAide.Identite();
        Assert.Contains(identite, i => i.Remplace == "[réseau]" && i.Nom.Length > 0);
        var texte = DossierAide.Nettoyer(DossierAide.EnTexte("Essai", releves, DateTime.Now), identite);
        Assert.False(texte.Contains(Environment.UserName, StringComparison.OrdinalIgnoreCase), "le nom du compte est resté");
        Assert.False(texte.Contains(Environment.MachineName, StringComparison.OrdinalIgnoreCase), "le nom du PC est resté");
        Assert.DoesNotMatch(@"[A-Z]:\\Users\\(?!\[nom\]|Public)", texte);
    }
}
