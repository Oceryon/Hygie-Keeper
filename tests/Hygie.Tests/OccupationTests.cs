using System.Text.Json;
using Hygie.Coeur.Programmes;
using Windows.ApplicationModel;

namespace Hygie.Tests;

/// <summary>« Je ne vois pas Claude dans la liste, et j'aimerais savoir combien de place il prend » (24/12/2026).</summary>
public sealed class OccupationTests : IDisposable
{
    private readonly string _bac = Directory.CreateTempSubdirectory("hygie-occupation-").FullName;

    public void Dispose() => Directory.Delete(_bac, recursive: true);

    private LieuxOccupation Lieux => new(_bac, Path.Combine(_bac, "Local"), Path.Combine(_bac, "Roaming"), Path.Combine(_bac, "LocalLow"), Path.Combine(_bac, "Commun"), Path.Combine(_bac, "Temp"));

    private string Poser(string relatif, int octets)
    {
        var f = Path.Combine(_bac, relatif);
        Directory.CreateDirectory(Path.GetDirectoryName(f)!);
        File.WriteAllBytes(f, new byte[octets]);
        return f;
    }

    private static ProgrammeInstalle Un(string nom, string editeur = "Exemple", string? dossier = null) => new(nom, editeur, "1.0", null, null, dossier, "", PorteeInstallation.Utilisateur, nom);

    private IReadOnlyList<LieuOccupe> Peser(ProgrammeInstalle p) => Occupation.Peser(p, Lieux, CancellationToken.None);

    [Fact]
    public void Un_programme_compte_aussi_ce_qu_il_range_ailleurs()
    {
        Poser(@"Programmes\Atelier\atelier.exe", 100);
        Poser(@"Roaming\Atelier\projets.db", 40);
        Poser(@"Local\Exemple\Atelier\cache.bin", 7);
        Poser(@"Local\Autre\Atelier\cache.bin", 999);
        var lus = Peser(Un("Atelier 3.2.1", dossier: Path.Combine(_bac, "Programmes", "Atelier")));
        Assert.Equal([("Le programme", 100L), ("Ses données", 40L), ("Ses données", 7L)], lus.Select(l => (l.Quoi, l.Taille)));
    }

    [Fact]
    public void Un_nom_trop_commun_ne_pese_pas_les_autres()
    {
        Poser(@"Local\Packages\x\a.bin", 10);
        Poser(@"Local\Temp\a.bin", 10);
        Assert.Empty(Peser(Un("Temp")));
        Assert.Empty(Peser(Un("Packages")));
    }

    /// <summary>L'application ne pèse que le dixième de ce qu'elle occupe : le reste est à côté, et ne se compte qu'une fois.</summary>
    [Fact]
    public void Claude_se_compte_en_entier_et_une_seule_fois()
    {
        Poser(@"Apps\Claude\app\Claude.exe", 50);
        Poser(@"Local\Claude-Data\claude_abc\vm_bundles\systeme.bundle", 800);
        Poser(@"Local\Claude-Data\claude_abc\claude-code\2.1\claude.exe", 30);
        Poser(@"Local\Claude-Data\claude_abc\Cache\Cache_Data\f", 20);
        Poser(@"Local\Claude-Data\claude_abc\reglages.json", 3);
        Poser(@"Local\Packages\Claude_abc\LocalCache\Local\NuGet\x", 9);
        Poser(@".claude\projects\p\seance.jsonl", 60);
        Poser(@".claude\settings.json", 2);
        Poser(@".local\bin\claude.exe", 25);
        Poser(@"Temp\claude\brouillon.txt", 5);
        var projet = Path.Combine(_bac, "Travail");
        Poser(@"Travail\.claude\worktrees\essai\code.cs", 11);
        Poser(@"Travail\.claude\worktrees\autre\code.cs", 12);
        Poser(@"Travail\code.cs", 1000);
        // Le même projet sous ses deux écritures, et l'une de ses copies ouverte comme un projet.
        File.WriteAllText(Path.Combine(_bac, ".claude.json"), JsonSerializer.Serialize(new { projects = new Dictionary<string, object>
        {
            [projet] = new { }, [projet.Replace('\\', '/')] = new { }, [projet + @"\.claude\worktrees\essai\sous"] = new { }, [@"C:\absent"] = new { }, [@"\\serveur\partage"] = new { },
        } }));
        var claude = Un("Claude", "Anthropic, PBC", Path.Combine(_bac, "Apps", "Claude")) with { Paquet = "Claude_1.0_x64__abc", CleRegistre = "Claude_abc" };
        var lus = Peser(claude).ToDictionary(l => l.Quoi, l => l.Taille);
        Assert.Equal(new Dictionary<string, long>
        {
            ["Sa machine virtuelle"] = 800, ["Historique des conversations"] = 60, ["Le programme"] = 50, ["Claude Code, dans l'application"] = 30, ["Claude Code, en ligne de commande"] = 25,
            ["Copie des pages affichées"] = 20, ["Arbre de travail : autre"] = 12, ["Arbre de travail : essai"] = 11, ["Ses données"] = 9, ["Fichiers de passage"] = 5,
            ["Données de l'application"] = 3, ["Réglages et greffons"] = 2,
        }, lus);
        Assert.Contains("« Travail »", Peser(claude).First(l => l.Quoi.EndsWith("essai", StringComparison.Ordinal)).Detail);
    }

    [Theory]
    [InlineData("pas du json")]
    [InlineData("[]")]
    [InlineData("""{"projects":3}""")]
    public void Une_liste_de_projets_illisible_n_empeche_rien(string contenu)
    {
        var f = Path.Combine(_bac, ".claude.json");
        Assert.Empty(Occupation.ArbresDeTravail(f));
        File.WriteAllText(f, contenu);
        Assert.Empty(Occupation.ArbresDeTravail(f));
    }

    // --- La liste ---

    [Fact]
    public void Un_paquet_prend_sa_place_dans_la_liste_sans_doubler_un_programme()
    {
        var paquet = Un("Claude", "Anthropic, PBC") with { Paquet = "Claude_1.0_x64__abc" };
        var liste = ProgrammesAPart.Completer([Un("Atelier"), Un("Zone")], [paquet, Un("ZONE") with { Paquet = "z" }], Lieux);
        Assert.Equal(["Atelier", "Claude", "Zone"], liste.Select(p => p.Nom));
        Assert.True(liste[1].DesinstallateurPresent);
    }

    /// <summary>Claude Code seul ne s'inscrit nulle part : sans cela, il manquerait à la liste. Avec l'application, une ligne suffit.</summary>
    [Fact]
    public void Claude_code_seul_se_montre_sans_passer_pour_abime()
    {
        Assert.Empty(ProgrammesAPart.Completer([], [], Lieux));
        Poser(@".local\bin\claude.exe", 25);
        var seul = Assert.Single(ProgrammesAPart.Completer([], [], Lieux));
        Assert.Equal(("Claude Code", false, true), (seul.Nom, seul.DesinstallateurPresent, seul.NonInscrit));
        Assert.Equal("Claude", Assert.Single(ProgrammesAPart.Completer([], [Un("Claude") with { Paquet = "c" }], Lieux)).Nom);
    }

    [Theory]
    [InlineData(PackageSignatureKind.Developer, "CN=\"Anthropic, PBC\", O=\"Anthropic, PBC\"", true)]
    [InlineData(PackageSignatureKind.Enterprise, "CN=Exemple", true)]
    [InlineData(PackageSignatureKind.Store, "CN=Exemple", false)]
    [InlineData(PackageSignatureKind.System, "CN=Exemple", false)]
    [InlineData(PackageSignatureKind.Developer, "CN=Microsoft Corporation, O=Microsoft Corporation", false)]
    public void Hors_du_store_veut_dire_signe_par_son_editeur(PackageSignatureKind signature, string editeur, bool attendu) =>
        Assert.Equal(attendu, ApplicationsStore.EstHorsDuStore(signature, editeur));

    [EssaiReel]
    public void Ce_pc_se_lit()
    {
        var liste = ProgrammesAPart.Completer(new InventaireProgrammes(SourcesProgrammes.Systeme()).Lister());
        Assert.Equal(liste.Count, liste.DistinctBy(p => (p.Nom.ToLowerInvariant(), p.Version)).Count());
        if (liste.FirstOrDefault(Occupation.EstClaude) is { } claude)
            Assert.NotEmpty(Occupation.Peser(claude));
    }
}
