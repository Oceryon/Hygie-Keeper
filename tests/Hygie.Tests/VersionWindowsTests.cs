using Hygie.Coeur.Entretien;
using Hygie.Coeur.Supervision;

namespace Hygie.Tests;

public class VersionWindowsTests
{
    private static readonly DateTime Jour = new(2026, 12, 20, 10, 0, 0);
    private static readonly EtatVersion Sain = new(new("Windows 11", "25H2", "26200.1", new(2027, 10, 12)), new("26H2", [], false), 200L << 30, Jour.AddHours(-3), false, true, true, false, []);

    private static List<string> Alertes(EtatVersion e) => [.. VersionWindows.Avant(e, Jour).Where(x => x.Niveau == Hygie.Coeur.Optimisation.Niveau.Alerte).Select(x => x.Cle)];

    private static EtatWindows Etat(string version, string[] reglages, string[] protections, string[] pannes, params (GenreAjout Genre, string Cle, string Valeur)[] choses) =>
        new(version, new(Jour, true, Enum.GetValues<GenreAjout>().ToDictionary(g => g, g => choses.Where(c => c.Genre == g).ToDictionary(c => c.Cle, c => c.Valeur))), [.. reglages], [.. protections], [.. pannes]);

    [Theory]
    [InlineData("22631", "Core", "Windows 11", "2025-11-11", "23H2")]
    [InlineData("26300", "Professional", "Windows 11", "2028-10-10", "26H2")]
    [InlineData("19045", "Core", "Windows 10", "2025-10-14", "22H2")]
    // Un an de plus pour les entreprises : ne rien dire plutôt que se tromper.
    [InlineData("26100", "Enterprise", "Windows 11", null, "24H2")]
    [InlineData("28000", "Core", "Windows 11", null, "29H1")]
    public void La_version_en_place_dit_jusqu_a_quand_elle_est_corrigee(string construction, string edition, string produit, string? fin, string nom)
    {
        var w = VersionWindows.EnPlace(nom, construction, 42, edition);
        Assert.Equal((produit, $"{construction}.42", fin is null ? null : (DateTime?)DateTime.Parse(fin, System.Globalization.CultureInfo.InvariantCulture)), (w.Produit, w.Construction, w.Fin));
    }

    [Fact]
    public void La_version_proposee_est_la_plus_recente_au_dela_de_celle_du_PC()
    {
        (string, IReadOnlyList<string>, IReadOnlyList<string>)[] cibles = [("GE25H2", [], []), ("GE26H2", [], ["58200000"]), ("GE24H2", ["CpuFms"], []), ("UNV", ["x"], [])];
        var p = VersionWindows.Propose("24H2", cibles)!;
        Assert.Equal(("26H2", true, "défaut connu n° 58200000"), (p.Nom, p.Retenue, Assert.Single(p.Obstacles)));
        Assert.Null(VersionWindows.Propose("26H2", cibles));
        Assert.Null(VersionWindows.Propose("", cibles));
        var q = VersionWindows.Propose("22H2", [("GE24H2", ["Tpm", "CpuFms"], [])])!;
        Assert.Equal((false, "la puce de sécurité (TPM), le processeur"), (q.Retenue, string.Join(", ", q.Obstacles)));
    }

    [Fact]
    public void Le_retour_en_arriere_a_une_fin_et_demande_l_ancienne_version()
    {
        Assert.Equal(Jour.AddDays(7), VersionWindows.Retour(true, Jour.AddDays(-3), null, Jour));
        Assert.Equal(Jour.AddDays(27), VersionWindows.Retour(true, Jour.AddDays(-3), 30, Jour));
        Assert.Equal(Jour.AddDays(7), VersionWindows.Retour(true, Jour.AddDays(-3), 9999, Jour));
        Assert.Null(VersionWindows.Retour(true, Jour.AddDays(-11), null, Jour));
        Assert.Null(VersionWindows.Retour(false, Jour.AddDays(-3), null, Jour));
        Assert.Null(VersionWindows.Retour(true, null, null, Jour));
    }

    [Fact]
    public void Un_PC_pret_n_alerte_sur_rien()
    {
        Assert.Empty(Alertes(Sain));
        Assert.DoesNotContain(VersionWindows.Avant(Sain with { Chiffre = false }, Jour), e => e.Cle == "cle");
    }

    [Fact]
    public void Chaque_manque_se_dit()
    {
        Assert.Equal(["obstacle", "place", "copie", "cle", "pilotes"], Alertes(Sain with { Propose = new("26H2", ["le processeur"], false), Libre = 8L << 30, Copie = null, CleNotee = false, EnPanne = ["Webcam"] }));
        Assert.Equal(["copie"], Alertes(Sain with { Copie = Jour.AddDays(-10) }));
        Assert.Equal(["copie"], Alertes(Sain with { CopieIncomplete = true }));
        // L'entreprise tient la clé et les copies.
        Assert.Empty(Alertes(Sain with { Gere = true, Copie = null, CleNotee = false }));
    }

    [Fact]
    public void Apres_seul_ce_qui_compte_se_montre()
    {
        var avant = Etat("24H2", ["a", "b", "inconnu"], ["Pare-feu", "Restauration"], ["Vieille webcam"], (GenreAjout.Programme, "Cartes", "1"), (GenreAjout.Association, ".pdf", "Lecteur"), (GenreAjout.Service, "Ancien", @"C:\x"));
        var apres = Etat("25H2", ["b"], ["Pare-feu"], ["Vieille webcam", "Micro"], (GenreAjout.Programme, "Copilot", "2"), (GenreAjout.Association, ".pdf", "Edge"), (GenreAjout.Service, "Nouveau", @"C:\y"), (GenreAjout.Tache, @"\T", "z"));
        var ecarts = VersionWindows.Comparer(avant, apres, id => id == "inconnu" ? null : $"Réglage {id}");
        Assert.Equal([(GenreEcart.Materiel, "Micro"), (GenreEcart.Protection, "Restauration"), (GenreEcart.Reglage, "Réglage a"), (GenreEcart.Retire, "Désinstallé : Cartes"), (GenreEcart.Defaut, ".pdf : l'application par défaut a changé"), (GenreEcart.Ajoute, "Installé : Copilot")],
            ecarts.Select(e => (e.Genre, e.Nom)));
        Assert.Equal("a", ecarts[2].Reglage);
        // Protections illisibles aujourd'hui : on n'en conclut rien.
        Assert.DoesNotContain(VersionWindows.Comparer(avant, apres with { Protections = [] }, _ => null), e => e.Genre == GenreEcart.Protection);
    }

    [Fact]
    public void L_etat_se_note_chaque_semaine_et_se_garde_quand_Windows_change()
    {
        VersionWindows.Suite Suite(string? version, int jours, string annoncee = "") => VersionWindows.Decider(version is null ? null : (version, Jour.AddDays(-jours)), "25H2", annoncee, Jour);
        Assert.Equal(VersionWindows.Suite.Noter, Suite(null, 0));
        Assert.Equal(VersionWindows.Suite.Rien, Suite("25H2", 3));
        Assert.Equal(VersionWindows.Suite.Noter, Suite("25H2", 8));
        Assert.Equal(VersionWindows.Suite.Noter, Suite("25H2", -1));
        Assert.Equal(VersionWindows.Suite.Annoncer, Suite("24H2", 8));
        Assert.Equal(VersionWindows.Suite.Rien, Suite("24H2", 20, "25H2"));
        Assert.Equal(VersionWindows.Suite.Noter, Suite("24H2", 61, "25H2"));
        Assert.Equal(VersionWindows.Suite.Rien, VersionWindows.Decider(null, "", "", Jour));
    }

    [Fact]
    public void L_etat_se_note_et_se_relit_sur_ce_PC()
    {
        var (dossier, avant) = (Directory.CreateTempSubdirectory("hygie-version-").FullName, VersionWindows.Fichier);
        try
        {
            VersionWindows.Fichier = Path.Combine(dossier, "avant.json");
            Assert.Null(VersionWindows.Relire());
            VersionWindows.Noter(Jour);
            var lu = VersionWindows.Relire()!;
            Assert.Equal((VersionWindows.EnPlace().Nom, Jour), (lu.Version, lu.Pc.Date));
            Assert.Empty(VersionWindows.Lire(Jour, default).Precedente);
            File.WriteAllText(VersionWindows.Fichier, """{"Version":"24H2","Pc":{"Parties":{"Programme":null}},"Reglages":[],"Protections":[],"EnPanne":[]}""");
            Assert.Null(VersionWindows.Relire());
        }
        finally
        {
            VersionWindows.Fichier = avant;
            Directory.Delete(dossier, recursive: true);
        }
    }
}
