using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Sauvegarde;

namespace Hygie.Tests;

/// <summary>Copies réelles entre deux dossiers temporaires : le PC d'un côté, le disque de sauvegarde de l'autre.</summary>
public sealed class SauvegardeTests : IDisposable
{
    private readonly string _bac = Directory.CreateTempSubdirectory("hygie-sauvegarde-").FullName;
    private static readonly DateTime Lundi = new(2026, 12, 21, 10, 0, 0);

    public void Dispose()
    {
        // Sans droits d'administrateur, .NET ne sait pas défaire une jonction au milieu d'un arbre.
        var lien = Path.Combine(Pc, "lien");
        if (Directory.Exists(lien))
            Directory.Delete(lien);
        foreach (var f in new DirectoryInfo(_bac).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
            f.Attributes = FileAttributes.Normal;
        Directory.Delete(_bac, recursive: true);
    }

    private string Pc => Path.Combine(_bac, "pc", "Images");
    private string Disque => Path.Combine(_bac, "disque");

    private string Ecrire(string relatif, string contenu, DateTime? date = null)
    {
        var chemin = Path.Combine(_bac, relatif);
        Directory.CreateDirectory(Path.GetDirectoryName(chemin)!);
        File.WriteAllText(chemin, contenu);
        if (date is { } d)
            File.SetLastWriteTime(chemin, d);
        return chemin;
    }

    private BilanSauvegarde Passer(DateTime quand, int jours = 30)
    {
        var plan = CopieSauvegarde.Preparer([Pc], Disque, CancellationToken.None);
        return CopieSauvegarde.Executer(plan, quand, jours, null, CancellationToken.None);
    }

    private string Copie(string relatif) => Path.Combine(Disque, "Images", relatif);

    [Fact]
    public void Premier_passage_copie_tout_avec_les_dates()
    {
        var photo = Ecrire(@"pc\Images\2026\plage.jpg", "sable", Lundi.AddDays(-40));
        Ecrire(@"pc\Images\note.txt", "à garder");

        var bilan = Passer(Lundi);

        Assert.Equal(2, bilan.Nouveaux);
        Assert.True(bilan.Complet);
        Assert.Equal("sable", File.ReadAllText(Copie(@"2026\plage.jpg")));
        Assert.Equal(File.GetLastWriteTimeUtc(photo), File.GetLastWriteTimeUtc(Copie(@"2026\plage.jpg")));
        Assert.True(File.Exists(Path.Combine(Disque, "Lisez-moi Hygie.txt")));
    }

    [Fact]
    public void Second_passage_sans_changement_ne_copie_rien()
    {
        Ecrire(@"pc\Images\a.jpg", "a");
        Passer(Lundi);

        var plan = CopieSauvegarde.Preparer([Pc], Disque, CancellationToken.None);

        Assert.Empty(plan.Operations);
        Assert.Equal("Rien de changé depuis la dernière fois.", Passer(Lundi.AddHours(1)).Texte);
    }

    [Fact]
    public void Fichier_modifie_garde_sa_version_d_avant()
    {
        var a = Ecrire(@"pc\Images\a.txt", "version 1", Lundi.AddDays(-2));
        Passer(Lundi.AddDays(-1));
        File.WriteAllText(a, "version 2, plus longue");

        var bilan = Passer(Lundi);

        Assert.Equal(1, bilan.Modifies);
        Assert.Equal("version 2, plus longue", File.ReadAllText(Copie("a.txt")));
        var ancienne = Path.Combine(Disque, CopieSauvegarde.DossierVersions, "2026-12-21 10h00", "Images", "a.txt");
        Assert.Equal("version 1", File.ReadAllText(ancienne));
    }

    [Fact]
    public void Fichier_efface_du_pc_est_mis_de_cote_jamais_perdu()
    {
        var a = Ecrire(@"pc\Images\a.txt", "unique");
        Ecrire(@"pc\Images\b.txt", "reste");
        Passer(Lundi.AddDays(-1));
        File.Delete(a);

        var bilan = Passer(Lundi);

        Assert.Equal(1, bilan.Archives);
        Assert.False(File.Exists(Copie("a.txt")));
        Assert.Equal("unique", File.ReadAllText(Path.Combine(Disque, CopieSauvegarde.DossierVersions, "2026-12-21 10h00", "Images", "a.txt")));
        Assert.True(File.Exists(Path.Combine(Pc, "b.txt")));
    }

    [Fact]
    public void Rien_n_est_jamais_touche_sur_le_pc()
    {
        Ecrire(@"pc\Images\a.txt", "a");
        Passer(Lundi.AddDays(-1));
        // Un fichier qui n'existe que sur le disque n'est jamais recopié vers le PC.
        Ecrire(@"disque\Images\venu-d-ailleurs.txt", "x");

        Passer(Lundi);

        Assert.Equal(["a.txt"], Directory.GetFiles(Pc).Select(Path.GetFileName));
    }

    [Fact]
    public void Dossier_vide_ou_absent_n_efface_pas_sa_copie()
    {
        var a = Ecrire(@"pc\Images\a.txt", "a");
        Passer(Lundi.AddDays(-1));
        File.Delete(a);

        var plan = CopieSauvegarde.Preparer([Pc], Disque, CancellationToken.None);
        Assert.Empty(plan.Operations);
        Assert.Single(plan.Ecartes);

        Directory.Delete(Pc);
        plan = CopieSauvegarde.Preparer([Pc], Disque, CancellationToken.None);
        Assert.Empty(plan.Operations);
        Assert.Contains("introuvable", plan.Ecartes[0]);
        Assert.True(File.Exists(Copie("a.txt")));
    }

    [Fact]
    public void Copie_coupee_net_n_est_jamais_prise_pour_la_bonne()
    {
        Ecrire(@"pc\Images\a.txt", "complet");
        Ecrire(@"disque\Images\a.txt.hygie-partiel", "comp");

        Passer(Lundi);

        Assert.Equal("complet", File.ReadAllText(Copie("a.txt")));
        Assert.False(File.Exists(Copie("a.txt.hygie-partiel")));
    }

    [Fact]
    public void Ecart_de_deux_secondes_n_est_pas_une_modification()
    {
        // FAT32 et exFAT arrondissent l'heure : sans cette tolérance, tout serait recopié à chaque passage.
        Ecrire(@"pc\Images\a.txt", "a", Lundi.AddDays(-3));
        Passer(Lundi.AddDays(-1));
        File.SetLastWriteTime(Copie("a.txt"), Lundi.AddDays(-3).AddSeconds(1));

        Assert.Empty(CopieSauvegarde.Preparer([Pc], Disque, CancellationToken.None).Operations);
    }

    [Fact]
    public void Fichiers_de_travail_ne_sont_pas_copies()
    {
        Ecrire(@"pc\Images\rapport.docx", "r");
        Ecrire(@"pc\Images\~$rapport.docx", "verrou d'Office");
        Ecrire(@"pc\Images\Thumbs.db", "vignettes");
        Ecrire(@"pc\Images\x.tmp", "t");

        var plan = CopieSauvegarde.Preparer([Pc], Disque, CancellationToken.None);

        Assert.Equal([@"Images\rapport.docx"], plan.Operations.Select(o => o.Relatif));
    }

    // --- Ce qu'on ne voit pas n'est pas effacé pour autant ---

    [Fact]
    public void Fichier_ouvert_garde_sa_copie()
    {
        var a = Ecrire(@"pc\Images\a.txt", "version 1", Lundi.AddDays(-2));
        Passer(Lundi.AddDays(-1));
        File.WriteAllText(a, "version 2, plus longue");
        using (File.Open(a, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var bilan = Passer(Lundi);
            Assert.Equal((0, 1), (bilan.Modifies, bilan.Laisses));
            Assert.Contains("Rien n'a pu être copié", bilan.Texte);
        }
        Assert.Equal("version 1", File.ReadAllText(Copie("a.txt")));
        Assert.False(Directory.Exists(Path.Combine(Disque, CopieSauvegarde.DossierVersions)));
        Assert.Equal(1, Passer(Lundi.AddHours(1)).Modifies);
    }

    [Fact]
    public void Fichier_passe_en_ligne_garde_sa_copie()
    {
        // « Libérer de l'espace » dans OneDrive : le fichier est toujours là, mais plus sur ce disque.
        var a = Ecrire(@"pc\Images\a.txt", "unique");
        Passer(Lundi.AddDays(-1));
        File.SetAttributes(a, FileAttributes.Offline);

        var bilan = Passer(Lundi);

        Assert.Equal(0, bilan.Archives);
        Assert.Contains("1 fichier gardé en ligne", bilan.Texte);
        Assert.True(bilan.Complet);
        Assert.Equal("unique", File.ReadAllText(Copie("a.txt")));
    }

    [Fact]
    public void Sous_dossier_ferme_garde_sa_copie_et_se_dit()
    {
        Ecrire(@"pc\Images\a.txt", "a");
        var ferme = Path.GetDirectoryName(Ecrire(@"pc\Images\fermé\b.txt", "b"))!;
        Ecrire(@"pc\Images\fermé aussi\c.txt", "c");
        Passer(Lundi.AddDays(-1));
        Directory.Delete(Path.Combine(Pc, "fermé aussi"), recursive: true);
        var dossier = new DirectoryInfo(ferme);
        var moi = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
        var refus = new System.Security.AccessControl.FileSystemAccessRule(moi, System.Security.AccessControl.FileSystemRights.ListDirectory, System.Security.AccessControl.AccessControlType.Deny);
        var droits = dossier.GetAccessControl();
        droits.AddAccessRule(refus);
        dossier.SetAccessControl(droits);
        try
        {
            var bilan = Passer(Lundi);
            // Celui qu'on a vraiment effacé part ; celui qu'on ne voit plus reste.
            Assert.Equal(1, bilan.Archives);
            Assert.Contains("1 sous-dossier que Windows ne laisse pas lire", bilan.Texte);
            Assert.True(File.Exists(Copie(@"fermé\b.txt")));
        }
        finally
        {
            droits.RemoveAccessRule(refus);
            dossier.SetAccessControl(droits);
        }
    }

    [Fact]
    public void Un_lien_n_est_pas_suivi_et_se_dit()
    {
        Ecrire(@"pc\Images\a.txt", "a");
        Ecrire(@"ailleurs\b.txt", "b");
        Jonction(Path.Combine(Pc, "lien"), Path.Combine(_bac, "ailleurs"));

        var plan = CopieSauvegarde.Preparer([Pc], Disque, CancellationToken.None);

        Assert.Equal([@"Images\a.txt"], plan.Operations.Select(o => o.Relatif));
        Assert.Contains("1 lien", plan.Dehors);
        // Choisi tel quel, il ne copierait rien : mieux vaut le dire.
        Assert.Contains("est un lien", CopieSauvegarde.Preparer([Path.Combine(Pc, "lien")], Disque, CancellationToken.None).Ecartes[0]);
    }

    private static void Jonction(string lien, string cible)
    {
        using var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{lien}\" \"{cible}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!;
        mklink.WaitForExit();
        Assert.Equal(0, mklink.ExitCode);
    }

    [Fact]
    public void Dossier_a_l_icone_changee_est_copie()
    {
        // L'Explorateur marque « système » un dossier dont on a changé l'icône.
        Ecrire(@"pc\Images\Vacances\mer.jpg", "m");
        File.SetAttributes(Path.Combine(Pc, "Vacances"), FileAttributes.Directory | FileAttributes.System);

        Assert.Equal([@"Images\Vacances\mer.jpg"], CopieSauvegarde.Preparer([Pc], Disque, CancellationToken.None).Operations.Select(o => o.Relatif));
    }

    [Fact]
    public void Rien_de_lu_n_est_pas_une_sauvegarde()
    {
        Ecrire(@"pc\Images\a.txt", "a");
        Passer(Lundi.AddDays(-1));
        Directory.Delete(Pc, recursive: true);

        var bilan = Passer(Lundi);

        Assert.NotNull(bilan.Arret);
        Assert.Contains("introuvable", bilan.Texte);
        Assert.True(File.Exists(Copie("a.txt")));
    }

    [Fact]
    public void Ancienne_version_en_lecture_seule_part_aussi()
    {
        var vieux = Ecrire(@"disque\Anciennes versions\2026-10-01 09h00\Images\vieux.txt", "v");
        File.SetAttributes(vieux, FileAttributes.ReadOnly);

        Assert.Equal(1, CopieSauvegarde.Purger(Path.Combine(Disque, CopieSauvegarde.DossierVersions), Lundi, 30));
        Assert.False(File.Exists(vieux));
    }

    [Fact]
    public void Anciennes_versions_partent_apres_le_delai_et_elles_seules()
    {
        var versions = Path.Combine(Disque, CopieSauvegarde.DossierVersions);
        Ecrire(@"disque\Anciennes versions\2026-10-01 09h00\Images\vieux.txt", "v");
        Ecrire(@"disque\Anciennes versions\2026-12-20 09h00\Images\recent.txt", "r");
        Ecrire(@"disque\Anciennes versions\à garder\perso.txt", "p");

        Assert.Equal(1, CopieSauvegarde.Purger(versions, Lundi, 30));

        Assert.Equal(["2026-12-20 09h00", "à garder"], Directory.GetDirectories(versions).Select(Path.GetFileName).Order());
    }

    [Fact]
    public void Deux_dossiers_du_meme_nom_ne_se_melangent_pas()
    {
        var noms = CopieSauvegarde.Noms([@"C:\Users\moi\Images", @"D:\Images", @"E:\", @"F:\Anciennes versions"]);

        Assert.Equal(["Images", "Images (2)", "Lecteur E", "Anciennes versions (2)"], noms.Select(n => n.Nom));
    }

    [Fact]
    public void Sauvegarde_dans_un_dossier_copie_est_refusee()
    {
        Assert.NotNull(CopieSauvegarde.Refus([@"D:\"], @"D:\Hygie-Sauvegarde\PC"));
        Assert.NotNull(CopieSauvegarde.Refus([@"D:\Hygie-Sauvegarde\PC\Images"], @"D:\Hygie-Sauvegarde\PC"));
        Assert.Null(CopieSauvegarde.Refus([@"C:\Users\moi\Images"], @"D:\Hygie-Sauvegarde\PC"));
        Assert.Throws<InvalidOperationException>(() => CopieSauvegarde.Preparer([_bac], Disque, CancellationToken.None));
    }

    [Fact]
    public void Arret_demande_garde_ce_qui_est_copie()
    {
        Ecrire(@"pc\Images\a.txt", "a");
        var plan = CopieSauvegarde.Preparer([Pc], Disque, CancellationToken.None);

        var bilan = CopieSauvegarde.Executer(plan, Lundi, 30, null, new CancellationToken(true));

        Assert.NotNull(bilan.Arret);
        Assert.False(bilan.Complet);
    }

    [Fact]
    public void Rythme_et_pause()
    {
        var r = new ReglageSauvegarde { Dossiers = [Pc], Volume = "v", Heures = 24 };
        Assert.True(r.EstDue(Lundi));
        r.Derniere = Lundi.AddHours(-23);
        Assert.False(r.EstDue(Lundi));
        r.Derniere = Lundi.AddHours(-24);
        Assert.True(r.EstDue(Lundi));
        r.Active = false;
        Assert.False(r.EstDue(Lundi));
        Assert.False(new ReglageSauvegarde { Volume = "v" }.EstDue(Lundi));
    }

    [Fact]
    public void Accueil_ne_parle_que_d_une_sauvegarde_choisie()
    {
        Assert.Empty(CopieSauvegarde.Point(null, Lundi));
        var r = new ReglageSauvegarde { Dossiers = [Pc], Volume = "v", Description = "le disque E: Sauvegarde", Heures = 24 };

        Assert.Equal(Niveau.Information, CopieSauvegarde.Point(r, Lundi).Single().Niveau);
        r.Derniere = Lundi.AddHours(-3);
        Assert.Equal(Niveau.Bon, CopieSauvegarde.Point(r, Lundi).Single().Niveau);
        r.Incomplete = true;
        Assert.Equal(Niveau.Information, CopieSauvegarde.Point(r, Lundi).Single().Niveau);
        r.Derniere = Lundi.AddDays(-3);
        Assert.Contains("Branche le disque E:", CopieSauvegarde.Point(r, Lundi).Single().Detail);
        r.Derniere = Lundi.AddDays(-20);
        Assert.Equal(Niveau.Alerte, CopieSauvegarde.Point(r, Lundi).Single().Niveau);
    }

    [Fact]
    public void Tache_ne_parle_que_des_problemes_et_des_longs_retards()
    {
        var r = new ReglageSauvegarde { Dossiers = [Pc], Volume = "v", Derniere = Lundi.AddDays(-1) };
        var tranquille = new IssueSauvegarde(new(3, 1, 0, 0, 100, []), null);
        Assert.Null(PassageSauvegarde.Annonce(r, tranquille, Lundi));
        Assert.NotNull(PassageSauvegarde.Annonce(r, new(new(3, 1, 0, 2, 100, []), null), Lundi));
        var arretee = new IssueSauvegarde(new(0, 0, 0, 0, 0, [], "le disque de sauvegarde n'est plus là."), null);
        Assert.NotNull(PassageSauvegarde.Annonce(r, arretee, Lundi));
        r.DernierRappel = Lundi.AddHours(-1);
        Assert.Null(PassageSauvegarde.Annonce(r, arretee, Lundi));
        r.DernierRappel = null;

        var absent = new IssueSauvegarde(null, "le disque E: n'est pas branché.", Absent: true);
        Assert.Null(PassageSauvegarde.Annonce(r, absent, Lundi));
        r.Derniere = Lundi.AddDays(-9);
        Assert.Contains("9 jours", PassageSauvegarde.Annonce(r, absent, Lundi));
        r.DernierRappel = Lundi.AddDays(-1);
        Assert.Null(PassageSauvegarde.Annonce(r, absent, Lundi));
    }

    [Fact]
    public void Lecteur_du_systeme_a_un_identifiant_stable()
    {
        var c = Path.GetPathRoot(Environment.SystemDirectory)!;
        var id = Volumes.Identifiant(c);
        Assert.StartsWith(@"\\?\Volume{", id);
        Assert.Equal(c, Volumes.Retrouver(id!), StringComparer.OrdinalIgnoreCase);
    }
}
