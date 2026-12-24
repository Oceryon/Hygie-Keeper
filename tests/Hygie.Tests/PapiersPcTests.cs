using Hygie.Coeur.Sauvegarde;

namespace Hygie.Tests;

public sealed class PapiersPcTests : IDisposable
{
    private static readonly DateOnly Jour = new(2026, 12, 24);
    private readonly string _racine = Directory.CreateTempSubdirectory("hygie-papiers-").FullName;

    public void Dispose() => Directory.Delete(_racine, recursive: true);

    private string Fichier(string nom)
    {
        var chemin = Path.Combine(Directory.CreateDirectory(Path.Combine(_racine, "ailleurs")).FullName, nom);
        File.WriteAllText(chemin, "contenu");
        return chemin;
    }

    [Fact]
    public void Un_achat_et_ses_papiers_se_retrouvent()
    {
        var racine = Path.Combine(_racine, "Papiers");
        Assert.Empty(PapiersPc.Lire(racine));
        var fiche = new FicheAchat("Écran : 27\"", new(2025, 3, 12), 2, "Magasin", "S1");
        var dossier = PapiersPc.Enregistrer(racine, null, fiche);
        var facture = Fichier("facture.pdf");
        PapiersPc.Ajouter(PapiersPc.Lire(racine)[0], facture);
        PapiersPc.Ajouter(PapiersPc.Lire(racine)[0], facture);
        var o = Assert.Single(PapiersPc.Lire(racine));
        Assert.Equal((dossier, fiche), (o.Dossier, o.Fiche));
        Assert.Equal(["facture (2).pdf", "facture.pdf"], o.Papiers.Select(Path.GetFileName));
        Assert.True(File.Exists(facture));
        // Le corriger garde son dossier ; un autre du même nom prend le sien.
        Assert.Equal(dossier, PapiersPc.Enregistrer(racine, dossier, fiche with { Annees = 5 }));
        Assert.NotEqual(dossier, PapiersPc.Enregistrer(racine, null, fiche));
        Assert.Equal([2, 5], PapiersPc.Lire(racine).Select(x => x.Fiche.Annees).Order());
    }

    [Fact]
    public void Un_dossier_fait_a_la_main_compte_et_un_programme_n_est_pas_un_papier()
    {
        Directory.CreateDirectory(Path.Combine(_racine, "Imprimante"));
        File.WriteAllText(Path.Combine(_racine, "Imprimante", "ticket.jpg"), "x");
        File.WriteAllText(Path.Combine(_racine, "Imprimante", "facture.pdf.exe"), "x");
        File.WriteAllText(Path.Combine(_racine, "Imprimante", PapiersPc.Fiche), "abîmée");
        var o = Assert.Single(PapiersPc.Lire(_racine));
        Assert.Equal(("Imprimante", "ticket.jpg"), (o.Fiche.Nom, Path.GetFileName(Assert.Single(o.Papiers))));
        Assert.Throws<IOException>(() => PapiersPc.Ajouter(o, Fichier("facture.pdf.exe")));
        Assert.Throws<IOException>(() => PapiersPc.Ajouter(o, Fichier("facture.lnk")));
    }

    [Theory]
    [InlineData(@"..\..\ailleurs", @"..\..\ailleurs")]
    [InlineData("CON", "CON")]
    [InlineData("com1.pdf", "com1.pdf")]
    [InlineData("...", "...")]
    [InlineData("", "Appareil")]
    public void Le_nom_d_un_appareil_ne_choisit_que_son_dossier(string nom, string garde)
    {
        var dossier = PapiersPc.Enregistrer(_racine, null, new(nom, null, 0, "", ""));
        Assert.Equal(_racine, Path.GetDirectoryName(dossier));
        Assert.Equal(garde, Assert.Single(PapiersPc.Lire(_racine)).Fiche.Nom);
    }

    /// <summary>Certains Windows acceptent un dossier « CON », d'autres non, et beaucoup de programmes s'y perdent.</summary>
    [Theory]
    [InlineData("CON", "CON (appareil)")]
    [InlineData("com1.pdf", "com1.pdf (appareil)")]
    [InlineData("Console", "Console")]
    public void Un_nom_reserve_par_Windows_est_complete(string nom, string attendu) => Assert.Equal(attendu, PapiersPc.NomDeDossier(nom));

    [Theory]
    [InlineData("2024-12-23", 2, EtatGarantie.Finie)]
    [InlineData("2024-12-24", 2, EtatGarantie.Bientot)]
    [InlineData("2025-02-07", 2, EtatGarantie.Bientot)]
    [InlineData("2025-02-08", 2, EtatGarantie.EnCours)]
    [InlineData("2025-02-08", 0, EtatGarantie.Inconnue)]
    public void La_fin_d_une_garantie_s_annonce_a_temps(string achat, int annees, EtatGarantie attendu) =>
        Assert.Equal(attendu, PapiersPc.Juger(new("x", DateOnly.Parse(achat, System.Globalization.CultureInfo.InvariantCulture), annees, "", ""), Jour));

    [Fact]
    public void Un_rappel_ne_se_dit_qu_une_fois_sauf_si_la_garantie_change()
    {
        var o = new ObjetAchete(@"C:\p\Écran", new("Écran", new(2025, 1, 10), 2, "", ""), []);
        var marque = Assert.Single(PapiersPc.Rappels([o], [], Jour)).Marque;
        Assert.Empty(PapiersPc.Rappels([o], [marque], Jour));
        Assert.Single(PapiersPc.Rappels([o with { Fiche = o.Fiche with { Achat = new(2025, 1, 20) } }], [marque], Jour));
        Assert.Empty(PapiersPc.Rappels([o with { Fiche = o.Fiche with { Annees = 5 } }], [], Jour));
    }

    [Theory]
    [InlineData("24/12/2025", "2025-12-24")]
    [InlineData(" 1-2-26 ", "2026-02-01")]
    [InlineData("1.2.2026", "2026-02-01")]
    [InlineData("25/12/2026", null)]
    [InlineData("31/02/2025", null)]
    [InlineData("hier", null)]
    [InlineData("01/01/1950", null)]
    public void Une_date_se_lit_comme_on_l_ecrit(string texte, string? attendue) =>
        Assert.Equal(attendue is null ? null : (DateOnly?)DateOnly.Parse(attendue, System.Globalization.CultureInfo.InvariantCulture), PapiersPc.LireDate(texte, Jour));

    [Fact]
    public void Un_fabricant_qui_n_a_rien_rempli_n_a_pas_de_numero()
    {
        Assert.Equal(["", "", "", "", "PF3X9K2"], new[] { "To be filled by O.E.M.", "Default string", "00000000", " ", " PF3X9K2 " }.Select(PapiersPc.Utile));
        Assert.Equal(["Ce PC", "Acme A1", "Acme A1"], new[] { PapiersPc.NomDuPc("Acme", ""), PapiersPc.NomDuPc("Acme", "A1"), PapiersPc.NomDuPc("Acme", "Acme A1") });
        Assert.NotEmpty(PapiersPc.CePc().Nom);
    }

    [Fact]
    public void Il_faut_que_la_sauvegarde_prenne_ce_dossier()
    {
        ReglageSauvegarde Vers(string dossier) => new() { Volume = "x", Dossiers = [dossier] };
        Assert.True(PapiersPc.EstSauvegarde(@"C:\moi\Documents\Papiers du PC", [Vers(@"C:\moi\Images"), Vers(@"C:\moi\Documents")]));
        Assert.False(PapiersPc.EstSauvegarde(@"C:\moi\Documents\Papiers du PC", [Vers(@"C:\moi\Doc"), new() { Dossiers = [@"C:\moi\Documents"] }]));
    }
}
