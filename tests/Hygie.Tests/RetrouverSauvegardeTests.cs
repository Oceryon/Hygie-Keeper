using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Sauvegarde;

namespace Hygie.Tests;

/// <summary>Retrouver un fichier dans une vraie sauvegarde, faite par de vrais passages entre deux dossiers temporaires.</summary>
public sealed class RetrouverSauvegardeTests : IDisposable
{
    private readonly string _bac = Directory.CreateTempSubdirectory("hygie-retrouver-").FullName;
    private static readonly DateTime Lundi = new(2026, 12, 21, 10, 0, 0);

    private string Pc => Path.Combine(_bac, "pc", "Images");
    private string Disque => Path.Combine(_bac, "disque");

    public void Dispose() => Directory.Delete(_bac, recursive: true);

    private string Ecrire(string relatif, string contenu, DateTime date)
    {
        var chemin = Path.Combine(Pc, relatif);
        Directory.CreateDirectory(Path.GetDirectoryName(chemin)!);
        File.WriteAllText(chemin, contenu);
        File.SetLastWriteTime(chemin, date);
        return chemin;
    }

    private void Passer(DateTime quand) =>
        CopieSauvegarde.Executer(CopieSauvegarde.Preparer([Pc], Disque, CancellationToken.None), quand, 30, null, CancellationToken.None);

    private TrouvailleSauvegarde Chercher(string texte) => RetrouverSauvegarde.Chercher(Disque, [Pc], texte, CancellationToken.None);

    /// <summary>Trois passages : écrit, modifié, effacé.</summary>
    private string Histoire()
    {
        var a = Ecrire(@"été\Plage.txt", "version 1", Lundi.AddDays(-5));
        Ecrire("autre.txt", "tranquille", Lundi.AddDays(-5));
        Passer(Lundi.AddDays(-4));
        Ecrire(@"été\Plage.txt", "version 2, plus longue", Lundi.AddDays(-3));
        Passer(Lundi.AddDays(-2));
        File.Delete(a);
        Passer(Lundi);
        return a;
    }

    [Fact]
    public void Un_fichier_efface_se_retrouve_avec_toutes_ses_versions()
    {
        var a = Histoire();

        var f = Assert.Single(Chercher("ete PLAGE").Fichiers);

        Assert.Equal(a, f.Cible);
        Assert.False(f.SurLePc);
        Assert.Equal([Lundi, Lundi.AddDays(-2)], f.Versions.Select(v => v.Remplacee!.Value));
        Assert.Equal(["version 2, plus longue", "version 1"], f.Versions.Select(v => File.ReadAllText(v.Chemin)));
    }

    [Fact]
    public void Sans_recherche_seulement_ce_qui_a_bouge_les_effaces_d_abord()
    {
        Histoire();
        Assert.Equal("Plage.txt", Assert.Single(Chercher("  ").Fichiers).Nom);

        Ecrire("autre.txt", "modifié depuis", Lundi.AddHours(1));
        Passer(Lundi.AddHours(2));

        var fichiers = Chercher("").Fichiers;
        Assert.Equal(["Plage.txt", "autre.txt"], fichiers.Select(f => f.Nom));
        // La copie courante d'abord, puis celle qu'elle a remplacée.
        Assert.Equal([null, Lundi.AddHours(2)], fichiers[1].Versions.Select(v => v.Remplacee));
    }

    [Fact]
    public void Efface_il_revient_a_sa_place_avec_sa_date()
    {
        var a = Histoire();
        Directory.Delete(Path.GetDirectoryName(a)!);
        var f = Chercher("plage").Fichiers[0];

        Assert.Equal(a, RetrouverSauvegarde.Rendre(f.Versions[0], f.Cible!));

        Assert.Equal("version 2, plus longue", File.ReadAllText(a));
        Assert.Equal(Lundi.AddDays(-3), File.GetLastWriteTime(a));
        Assert.True(File.Exists(f.Versions[0].Chemin));
        Assert.Single(Directory.GetFileSystemEntries(Path.GetDirectoryName(a)!));
    }

    [Fact]
    public void Encore_la_il_n_est_jamais_ecrase()
    {
        var a = Histoire();
        Ecrire(@"été\Plage.txt", "tout neuf", Lundi.AddHours(1));
        var f = Chercher("plage").Fichiers[0];
        Assert.True(f.SurLePc);

        var pose = RetrouverSauvegarde.Rendre(f.Versions[0], a);
        var encore = RetrouverSauvegarde.Rendre(f.Versions[0], a);

        Assert.Equal("Plage (version du 18-12-2026 10h00).txt", Path.GetFileName(pose));
        Assert.Equal("Plage (version du 18-12-2026 10h00, 2).txt", Path.GetFileName(encore));
        Assert.Equal("tout neuf", File.ReadAllText(a));
    }

    [Fact]
    public void Dossier_sorti_des_reglages_n_a_plus_de_place_d_origine()
    {
        Assert.Null(RetrouverSauvegarde.Cible(@"Images\a.txt", [@"C:\Moi\Documents"]));
        Assert.Equal(@"D:\Vieux\Images\b\a.txt", RetrouverSauvegarde.Cible(@"Images (2)\b\a.txt", [@"C:\Moi\Images", @"D:\Vieux\Images"]));
        Assert.Null(RetrouverSauvegarde.Cible("seul.txt", [@"C:\Moi\Images"]));
    }

    [Fact]
    public void Sauvegarde_absente_ne_trouve_rien()
    {
        Assert.Empty(RetrouverSauvegarde.Chercher(Path.Combine(_bac, "nulle part"), [Pc], "a", CancellationToken.None).Fichiers);
    }

    private BilanControle Relire(long octets = long.MaxValue) => ControleSauvegarde.Relire(Disque, [Pc], octets, new Random(1), null, CancellationToken.None);

    [Fact]
    public void Controle_d_une_bonne_sauvegarde()
    {
        Ecrire("a.txt", "aaa", Lundi);
        var b = Ecrire(@"b\b.txt", "bbb", Lundi);
        Passer(Lundi);
        File.WriteAllText(b, "modifié depuis la copie");

        var bilan = Relire();

        Assert.True(bilan.Bon);
        Assert.Equal((2, 1), (bilan.Lus, bilan.Compares));
        Assert.Contains("tout est bon", bilan.Texte);
    }

    [Fact]
    public void Controle_voit_une_copie_abimee_sans_changement_de_date()
    {
        Ecrire("a.txt", "le vrai contenu", Lundi);
        Passer(Lundi);
        var copie = Path.Combine(Disque, "Images", "a.txt");
        File.WriteAllText(copie, "le vrai c0ntenu");
        File.SetLastWriteTime(copie, Lundi);

        var bilan = Relire();

        Assert.Equal([@"Images\a.txt"], bilan.Differents);
        Assert.False(bilan.Bon);
    }

    [Fact]
    public void Controle_voit_une_copie_illisible()
    {
        Ecrire("a.txt", "a", Lundi);
        Passer(Lundi);
        using var prise = new FileStream(Path.Combine(Disque, "Images", "a.txt"), FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.Equal([@"Images\a.txt"], Relire().Illisibles);
    }

    [Fact]
    public void Controle_reste_dans_sa_limite_mais_relit_toujours_quelque_chose()
    {
        for (int i = 0; i < 10; i++)
            Ecrire($"{i}.txt", new string('x', 100), Lundi);
        Passer(Lundi);
        Assert.Equal(3, Relire(octets: 350).Lus);
        Assert.Equal(1, Relire(octets: 10).Lus);
        Assert.Contains("vide", ControleSauvegarde.Relire(Path.Combine(_bac, "rien"), [Pc], 100, new Random(1), null, CancellationToken.None).Texte);
    }

    [Fact]
    public void Controle_une_fois_par_mois_et_seulement_apres_une_copie()
    {
        var r = new ReglageSauvegarde { Dossiers = [Pc], Volume = "v" };
        Assert.False(r.ControleDu(Lundi));
        r.Derniere = Lundi;
        Assert.True(r.ControleDu(Lundi));
        r.DernierControle = Lundi.AddDays(-29);
        Assert.False(r.ControleDu(Lundi));
        r.ControleMauvais = true;
        Assert.Equal(Niveau.Alerte, CopieSauvegarde.Point(r, Lundi).Single().Niveau);
    }

    [Fact]
    public void Sauvegarde_reglee_mais_jamais_faite_se_rappelle_aussi()
    {
        var absent = new IssueSauvegarde(null, "le disque E: n'est pas branché.", Absent: true);
        var r = new ReglageSauvegarde { Dossiers = [Pc], Volume = "v", Choisie = Lundi.AddDays(-3) };
        Assert.Null(PassageSauvegarde.Annonce(r, absent, Lundi));
        r.Choisie = Lundi.AddDays(-8);
        Assert.Contains("Aucune sauvegarde", PassageSauvegarde.Annonce(r, absent, Lundi));
    }
}
