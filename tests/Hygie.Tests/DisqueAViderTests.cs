using Hygie.Coeur.Espace;

namespace Hygie.Tests;

public sealed class DisqueAViderTests : IDisposable
{
    private readonly string _racine = Directory.CreateTempSubdirectory("hygie-vider-").FullName;

    public void Dispose() => Directory.Delete(_racine, recursive: true);

    private string Dossier(string nom) => Directory.CreateDirectory(Path.Combine(_racine, nom)).FullName;

    private string Poser(string chemin, byte[] octets)
    {
        var complet = Path.Combine(_racine, chemin);
        Directory.CreateDirectory(Path.GetDirectoryName(complet)!);
        File.WriteAllBytes(complet, octets);
        return complet;
    }

    private static byte[] Hasard(int taille, int graine) { var o = new byte[taille]; new Random(graine).NextBytes(o); return o; }

    private BilanDisque Comparer(bool entier = false) => DisqueAVider.Comparer(Dossier("disque"), [Dossier("pc")], [Dossier("sauvegarde")], entier, null, default);

    [Fact]
    public void Un_fichier_renomme_et_range_ailleurs_est_retrouve_par_son_contenu()
    {
        Poser(@"disque\vieux nom.jpg", Hasard(5000, 1));
        Poser(@"pc\2014\Bretagne\port.jpg", Hasard(5000, 1));
        var b = Comparer();
        Assert.True(b.ToutEstAilleurs);
        Assert.Equal((1, 1), (b.Retrouves, b.UnSeulAilleurs));
        Poser(@"sauvegarde\Images\port.jpg", Hasard(5000, 1));
        Assert.Equal(0, Comparer().UnSeulAilleurs);
    }

    [Fact]
    public void Le_meme_nom_et_la_meme_taille_ne_suffisent_pas()
    {
        var seul = Poser(@"disque\memoire.docx", Hasard(5000, 1));
        Poser(@"pc\memoire.docx", Hasard(5000, 2));
        var b = Comparer();
        Assert.Equal(seul, Assert.Single(b.Seuls).Chemin);
        Assert.False(b.ToutEstAilleurs);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5_999_999)]
    public void Un_gros_fichier_qui_differe_au_debut_ou_a_la_fin_est_vu_sans_tout_lire(int position)
    {
        var octets = Hasard(6_000_000, 3);
        Poser(@"disque\film.mp4", octets);
        octets[position] ^= 1;
        Poser(@"pc\film.mp4", octets);
        Assert.Single(Comparer().Seuls);
    }

    /// <summary>Une base de courriels qui a vécu garde sa taille et change au milieu : sa vieille copie n'en est pas une autre.</summary>
    [Fact]
    public void Une_date_differente_fait_tout_lire()
    {
        var octets = Hasard(6_000_000, 3);
        var (vieux, pc, jour) = (Poser(@"disque\courriels.db", octets), Path.Combine(_racine, "pc", "courriels.db"), new DateTime(2020, 5, 1, 0, 0, 0, DateTimeKind.Utc));
        octets[500_000] ^= 1;
        Poser(@"pc\courriels.db", octets);
        File.SetLastWriteTimeUtc(vieux, jour);
        File.SetLastWriteTimeUtc(pc, jour.AddHours(3));
        Assert.Single(Comparer().Seuls);
        // La même date et la même taille : les morceaux suffisent, sauf demande contraire.
        File.SetLastWriteTimeUtc(pc, jour.AddSeconds(1));
        Assert.Empty(Comparer().Seuls);
        Assert.Single(Comparer(entier: true).Seuls);
        // Pareils pour de bon, dates différentes : retrouvé.
        octets[500_000] ^= 1;
        File.WriteAllBytes(pc, octets);
        Assert.Empty(Comparer().Seuls);
    }

    /// <summary>Un dossier du PC déplacé sur ce disque par une jonction serait compté comme une copie, puis effacé avec lui.</summary>
    [Fact]
    public void Un_dossier_du_PC_qui_habite_ce_disque_n_est_pas_un_autre_exemplaire()
    {
        Poser(@"disque\moi\Documents\these.docx", Hasard(5000, 1));
        var lien = Path.Combine(_racine, "profil");
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{lien}\" \"{Path.Combine(_racine, "disque", "moi")}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!)
            p.WaitForExit();
        try { Assert.Single(DisqueAVider.Comparer(Dossier("disque"), [Path.Combine(lien, "Documents")], [], false, null, default).Seuls); }
        finally { Directory.Delete(lien); }
    }

    [Fact]
    public void Une_ancienne_version_ne_compte_pas_pour_une_copie()
    {
        Poser(@"disque\a.txt", Hasard(100, 1));
        Poser(@"sauvegarde\Anciennes versions\2026-12-01 10-00\Documents\a.txt", Hasard(100, 1));
        Assert.Single(Comparer().Seuls);
    }

    [Fact]
    public void Windows_et_les_programmes_sont_laisses_et_nommes()
    {
        Poser(@"disque\Windows\notepad.exe", Hasard(100, 1));
        Poser(@"disque\Users\moi\AppData\Local\x.dat", Hasard(100, 2));
        Poser(@"disque\Users\moi\Documents\Windows\notes.txt", Hasard(100, 3));
        Poser(@"disque\pagefile.sys", Hasard(100, 4));
        Poser(@"disque\vide.txt", []);
        var b = Comparer();
        Assert.Equal("notes.txt", Path.GetFileName(Assert.Single(b.Seuls).Chemin));
        Assert.Equal(["AppData", "Windows"], b.Laisses.Select(l => Path.GetFileName(l)).Order());
    }

    [Fact]
    public void Un_fichier_que_le_disque_ne_rend_pas_empeche_de_dire_que_tout_va_bien()
    {
        var f = Poser(@"disque\a.txt", Hasard(100, 1));
        Poser(@"pc\a.txt", Hasard(100, 1));
        using (File.Open(f, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var b = Comparer();
            Assert.Equal(f, Assert.Single(b.Illisibles));
            Assert.False(b.ToutEstAilleurs);
        }
        // Et un exemplaire du PC qui ne se lit pas n'en est pas un.
        using (File.Open(Path.Combine(_racine, "pc", "a.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Single(Comparer().Seuls);
    }

    [Fact]
    public void Ce_qui_est_recupere_est_range_pareil_et_le_disque_ne_change_pas()
    {
        Poser(@"disque\Photos\été.jpg", Hasard(9000, 1));
        Poser(@"disque\Photos\2014\port.jpg", Hasard(7000, 2));
        var (b, arrivee) = (Comparer(), Path.Combine(_racine, "arrivee"));
        var fait = DisqueAVider.Recuperer(b.Racine, b.Seuls, arrivee, null, default);
        Assert.Equal((2, 16_000), (fait.Copies, fait.Octets));
        Assert.Empty(fait.Refuses);
        Assert.Equal(Hasard(7000, 2), File.ReadAllBytes(Path.Combine(arrivee, "Photos", "2014", "port.jpg")));
        Assert.Equal(2, Directory.GetFiles(arrivee, "*", SearchOption.AllDirectories).Length);
        Assert.Equal(2, Directory.GetFiles(b.Racine, "*", SearchOption.AllDirectories).Length);
        // Une seconde fois : rien n'est écrasé, et c'est dit.
        File.WriteAllText(Path.Combine(arrivee, "Photos", "été.jpg"), "retouchée");
        Assert.Equal((0, 2), (DisqueAVider.Recuperer(b.Racine, b.Seuls, arrivee, null, default) is var r ? r.Copies : -1, r.Refuses.Count));
        Assert.Equal("retouchée", File.ReadAllText(Path.Combine(arrivee, "Photos", "été.jpg")));
    }

    [Fact]
    public void Un_disque_debranche_ne_passe_pas_pour_un_disque_vide() =>
        Assert.Throws<IOException>(() => DisqueAVider.Comparer(Path.Combine(_racine, "absent"), [], [], false, null, default));

    /// <summary>Pour de vrai : le dossier regardé est l'un de ceux du PC. Il ne doit pas se retrouver lui-même.</summary>
    [Fact]
    public void Un_dossier_du_PC_ne_se_prend_pas_pour_sa_propre_copie()
    {
        var pc = Dossier("pc");
        var f = Poser(@"pc\Vieux\a.txt", Hasard(100, 1));
        Assert.Equal(f, Assert.Single(DisqueAVider.Comparer(Path.Combine(pc, "Vieux"), [pc], [], false, null, default).Seuls).Chemin);
    }
}
