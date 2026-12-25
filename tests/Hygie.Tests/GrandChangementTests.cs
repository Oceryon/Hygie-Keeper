using Hygie.Coeur.Sauvegarde;

namespace Hygie.Tests;

/// <summary>Un dossier vidé ou chiffré ne doit pas emporter sa copie sans qu'on ait répondu.</summary>
public sealed class GrandChangementTests : IDisposable
{
    private readonly string _bac = Directory.CreateTempSubdirectory("hygie-grand-changement-").FullName;
    private static readonly DateTime Lundi = new(2026, 12, 21, 10, 0, 0);

    public void Dispose() => Directory.Delete(_bac, recursive: true);

    private string Pc => Path.Combine(_bac, "pc", "Images");
    private string Disque => Path.Combine(_bac, "disque");
    private string Copie(string relatif) => Path.Combine(Disque, "Images", relatif);

    private void Remplir(string dossier, int nombre, string fin = ".jpg")
    {
        Directory.CreateDirectory(Path.Combine(Pc, dossier));
        for (int i = 0; i < nombre; i++)
            File.WriteAllText(Path.Combine(Pc, dossier, $"{dossier}-{i}{fin}"), new string('x', i % 90 + 1));
    }

    private PlanSauvegarde Prevoir() => CopieSauvegarde.Preparer([Pc], Disque, CancellationToken.None);
    private static BilanSauvegarde Copier(PlanSauvegarde plan, DateTime quand, int jours = 30) => CopieSauvegarde.Executer(plan, quand, jours, null, CancellationToken.None);

    [Fact]
    public void Un_dossier_vide_d_un_coup_attend_une_reponse_et_le_neuf_se_copie()
    {
        Remplir("vacances", 220);
        Remplir("reste", 100);
        Copier(Prevoir(), Lundi);
        Directory.Delete(Path.Combine(Pc, "vacances"), recursive: true);
        File.WriteAllText(Path.Combine(Pc, "neuf.jpg"), "nouveau");
        var vieille = Path.Combine(Disque, CopieSauvegarde.DossierVersions, "2026-01-02 10h00");
        Directory.CreateDirectory(vieille);

        var plan = Prevoir();
        var bilan = Copier(plan.Retenir(), Lundi.AddDays(1));

        Assert.False(plan.Doute!.Otage);
        Assert.Contains("220 fichiers ont disparu", plan.Doute.Texte);
        Assert.Contains(@"Images\vacances (220)", plan.Doute.Texte);
        Assert.Equal((1, 0), (bilan.Nouveaux, bilan.Archives));
        Assert.False(bilan.Complet);
        Assert.Contains("En attente de ta réponse", bilan.Texte);
        Assert.True(File.Exists(Copie(@"vacances\vacances-3.jpg")));
        Assert.True(Directory.Exists(vieille), "Rien ne sort des anciennes versions tant que la réponse manque.");

        // « C'est voulu » : le même plan, entier.
        Assert.Equal(220, Copier(Prevoir(), Lundi.AddDays(2)).Archives);
        Assert.False(Directory.Exists(vieille));
        Assert.Null(Prevoir().Doute);
    }

    [Fact]
    public void Des_fichiers_ranges_ailleurs_ne_sont_pas_perdus()
    {
        Remplir("vrac", 230);
        Copier(Prevoir(), Lundi);
        Directory.Move(Path.Combine(Pc, "vrac"), Path.Combine(Pc, "rangé"));

        Assert.Null(Prevoir().Doute);
    }

    [Fact]
    public void Un_petit_menage_dans_un_grand_dossier_passe()
    {
        Remplir("vieux", 210);
        Remplir("autres", 700);
        Copier(Prevoir(), Lundi);
        Directory.Delete(Path.Combine(Pc, "vieux"), recursive: true);

        Assert.Null(Prevoir().Doute);
    }

    [Fact]
    public void Tout_change_d_un_coup_attend_aussi()
    {
        Remplir("notes", 200, ".txt");
        Copier(Prevoir(), Lundi);
        foreach (var f in Directory.GetFiles(Path.Combine(Pc, "notes")))
            File.AppendAllText(f, "chiffré");

        var plan = Prevoir();

        Assert.Contains("200 fichiers ont changé", plan.Doute!.Texte);
        Assert.Empty(plan.Retenir().Operations);
        Assert.Equal(200, plan.Retenir().Retenues);
    }

    [Fact]
    public void Une_fin_de_nom_ajoutee_partout_se_reconnait_meme_sur_peu_de_fichiers()
    {
        Remplir("compta", 25, ".pdf");
        Remplir("reste", 400);
        Copier(Prevoir(), Lundi);
        foreach (var f in Directory.GetFiles(Path.Combine(Pc, "compta")))
        {
            File.WriteAllText(f + ".id-7F.locked", "illisible");
            File.Delete(f);
        }

        var plan = Prevoir();
        var bilan = Copier(plan.Retenir(), Lundi.AddDays(1));

        Assert.True(plan.Doute!.Otage);
        Assert.Equal((0, 0), (bilan.Nouveaux, bilan.Archives));
        Assert.True(File.Exists(Copie(@"compta\compta-1.pdf")));
        Assert.False(File.Exists(Copie(@"compta\compta-1.pdf.id-7F.locked")));
        // « C'est voulu », dit avant que les fichiers soient pris en otage, ne vaut pas pour eux.
        Assert.True(PassageSauvegarde.Trancher(plan, new() { Attente = "220 fichiers ont disparu." }, voulu: true).Retenues > 0);
        Assert.Equal(0, PassageSauvegarde.Trancher(plan, new() { Attente = "otage", AttenteOtage = true }, voulu: true).Retenues);
        Assert.True(PassageSauvegarde.Trancher(plan, new() { AttenteOtage = true }, voulu: false).Retenues > 0);
    }

    [Fact]
    public void Donner_une_fin_de_nom_a_ses_notes_n_est_pas_une_prise_d_otage()
    {
        Remplir("notes", 40, "");
        Remplir("reste", 400);
        Copier(Prevoir(), Lundi);
        foreach (var f in Directory.GetFiles(Path.Combine(Pc, "notes")))
            File.Move(f, f + ".txt");

        Assert.Null(Prevoir().Doute);
    }

    [Fact]
    public void La_tache_ne_le_redit_qu_une_fois_par_jour_et_l_Accueil_alerte()
    {
        var doute = new Doute("220 fichiers ont disparu.", false, new HashSet<OperationCopie>());
        var issue = new IssueSauvegarde(new(0, 0, 0, 0, 0, [], Doute: doute), null);
        var r = new ReglageSauvegarde { Volume = "v", Dossiers = ["a"], Derniere = Lundi, Attente = doute.Texte };

        Assert.Contains("attend ta réponse", PassageSauvegarde.Annonce(r, issue, Lundi));
        r.DernierRappel = Lundi;
        Assert.Null(PassageSauvegarde.Annonce(r, issue, Lundi.AddHours(3)));
        Assert.NotNull(PassageSauvegarde.Annonce(r, issue, Lundi.AddDays(1)));
        Assert.Equal(Hygie.Coeur.Optimisation.Niveau.Alerte, CopieSauvegarde.Point(r, Lundi.AddHours(1)).Single().Niveau);
    }
}
