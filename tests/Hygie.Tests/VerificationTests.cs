using Hygie.Coeur.Demarrage;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

public sealed class VerificationTests
{
    private sealed class Categorie(long taille, bool cochee = true, bool admin = false, bool presente = true) : ICategorieNettoyage
    {
        public string Id => "essai";
        public string Nom => "essai";
        public string Description => "";
        public string Groupe => "";
        public bool CocheeParDefaut => cochee;
        public bool NecessiteAdmin => admin;
        public IReadOnlyList<string> ProcessusBloquants => [];
        public bool EstPresente => presente;
        public ResultatAnalyse Analyser(CancellationToken jeton) => new(taille, 1, []);
        public ResultatNettoyage Nettoyer(ResultatAnalyse analyse, JournalNettoyage? journal, CancellationToken jeton) =>
            throw new InvalidOperationException("une vérification ne nettoie jamais");
    }

    private const long Go = 1L << 30;

    [Fact]
    public void Le_nettoyage_ne_compte_que_ce_qui_serait_nettoye()
    {
        ICategorieNettoyage[] categories = [new Categorie(Go), new Categorie(Go, cochee: false), new Categorie(Go, admin: true), new Categorie(Go, presente: false)];
        Assert.Contains(FormatTaille.Texte(Go), VerificationGenerale.Nettoyage(categories, false, default).Detail);
        Assert.Contains(FormatTaille.Texte(2 * Go), VerificationGenerale.Nettoyage(categories, true, default).Detail);
        Assert.Equal(Niveau.Bon, VerificationGenerale.Nettoyage([new Categorie(1000)], true, default).Niveau);
    }

    [Fact]
    public void Un_disque_defaillant_est_une_alerte()
    {
        var bon = new SanteDisque("A", "SSD", 1, "Bon", false, null, null, null, null);
        Assert.Equal(Niveau.Bon, Assert.Single(VerificationGenerale.Disques([bon])).Niveau);
        var alerte = Assert.Single(VerificationGenerale.Disques([bon, bon with { Nom = "B", Sante = "Défaillant", Alerte = true }]));
        Assert.Equal(Niveau.Alerte, alerte.Niveau);
        Assert.Equal(Niveau.Information, Assert.Single(VerificationGenerale.Disques([])).Niveau);
    }

    [Fact]
    public void Orphelins_comptes()
    {
        var e = new ElementDemarrage("a", "a", "a.exe", null, null, OrigineDemarrage.RegistreUtilisateur, true, false);
        Assert.Equal(Niveau.Bon, VerificationGenerale.Orphelins([e]).Niveau);
        Assert.StartsWith("1 ", VerificationGenerale.Orphelins([e, e with { CibleIntrouvable = true }]).Detail);
    }

    [Fact]
    public async Task L_echec_d_une_verification_n_arrete_pas_les_autres()
    {
        var recus = new List<PointVerifie>();
        await VerificationGenerale.ExecuterAsync(
        [
            new("Casse", "Page", _ => throw new InvalidOperationException("panne")),
            new("Marche", "Page", _ => Task.FromResult<IReadOnlyList<PointVerifie>>([new("Marche", "ok", Niveau.Bon, "Page")])),
        ], p => { lock (recus) recus.AddRange(p); }, default);
        Assert.Equal(["Casse", "Marche"], recus.Select(p => p.Sujet).Order());
        Assert.Equal("Non vérifié : panne", recus.Single(p => p.Sujet == "Casse").Detail);
    }

    [Fact]
    public void Chaque_verification_mene_a_une_page_existante()
    {
        var sections = File.ReadAllText(Path.Combine(Racine(), "src", "Hygie.App", "VuesModeles", "Sections.cs"))
            + string.Concat(Directory.GetFiles(Path.Combine(Racine(), "src", "Hygie.App", "VuesModeles"), "*VM.cs").Select(File.ReadAllText));
        foreach (var page in VerificationGenerale.Toutes().Select(v => v.Page)
            .Concat(Hygie.Coeur.Supervision.CatalogueSupervision.Tous.Select(v => v.Page).Where(p => p.Length > 0)).Distinct())
            foreach (var nom in page.Split(" › "))
                Assert.Contains($"\"{nom}\"", sections);
        // Les liens écrits en toutes lettres dans le code, comme « Mises à jour › Pilotes ».
        var liens = Directory.GetFiles(Path.Combine(Racine(), "src"), "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(@"\obj\"))
            .SelectMany(f => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), "(?:Aller\\(|Niveau\\.\\w+, |Page = |Page => )\"([^\"{]+)\"")).Select(m => m.Groups[1].Value)
            .Where(l => l.Contains(" › ")).Distinct().ToList();
        Assert.True(liens.Count > 5);
        foreach (var nom in liens.SelectMany(l => l.Split(" › ")))
            Assert.Contains($"\"{nom}\"", sections);
    }

    private static string Racine()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(d!.FullName, "Directory.Build.props")))
            d = d.Parent;
        return d.FullName;
    }
}
