using Hygie.Coeur.Espace;
using Hygie.Coeur.Sauvegarde;

namespace Hygie.Tests;

[Collection("Sauvegardes")]
public sealed class SansRienJeterTests : IDisposable
{
    private readonly string _racine = Directory.CreateTempSubdirectory("hygie-place-").FullName;
    private readonly string _carnet = MisDeCote.Carnet;

    private readonly Func<string, bool> _desProgrammes = MisDeCote.DesProgrammes;

    public SansRienJeterTests()
    {
        MisDeCote.Carnet = Path.Combine(_racine, "carnet.json");
        // Le dossier temporaire est dans AppData, d'où rien ne se met de côté.
        MisDeCote.DesProgrammes = d => !Hygie.Coeur.Systeme.Chemins.EstDans(d, _racine) && _desProgrammes(d);
    }

    public void Dispose()
    {
        (MisDeCote.Carnet, MisDeCote.DesProgrammes) = (_carnet, _desProgrammes);
        Directory.Delete(_racine, recursive: true);
    }

    private string Dossier(string nom) => Directory.CreateDirectory(Path.Combine(_racine, nom)).FullName;

    private static byte[] Texte(int taille) => Enumerable.Range(0, taille).Select(i => (byte)("Hygie compresse. "[i % 17] + i / 5000 % 3)).ToArray();

    private static byte[] Hasard(int taille) { var o = new byte[taille]; new Random(7).NextBytes(o); return o; }

    // --- Compression ---

    [Fact]
    public void Compresser_rend_de_la_place_sans_changer_un_octet_et_se_defait()
    {
        var d = Dossier("jeu");
        var (texte, hasard) = (Texte(3_000_000), Hasard(1_000_000));
        File.WriteAllBytes(Path.Combine(d, "donnees.pak"), texte);
        File.WriteAllBytes(Path.Combine(d, "hasard.bin"), hasard);
        File.WriteAllBytes(Path.Combine(d, "film.mp4"), texte);
        var date = File.GetLastWriteTimeUtc(Path.Combine(d, "donnees.pak"));
        var avant = Compression.Mesurer("jeu", d, default);
        Assert.False(avant.EstCompresse);
        Assert.InRange(Compression.Peser("jeu", d, default).Gain!.Value, 1_500_000, 3_000_000);

        var bilan = Compression.Compresser(d, null, default);
        Assert.Equal((1, 0), (bilan.Faits, bilan.Laisses));
        var apres = Compression.Mesurer("jeu", d, default);
        Assert.Equal(avant.Taille, apres.Taille);
        Assert.InRange(bilan.Gagne, 2_000_000, 3_000_000);
        Assert.Equal(bilan.Gagne, avant.SurDisque - apres.SurDisque, 8192.0);
        Assert.Equal(texte, File.ReadAllBytes(Path.Combine(d, "donnees.pak")));
        Assert.Equal(hasard, File.ReadAllBytes(Path.Combine(d, "hasard.bin")));
        Assert.Equal(date, File.GetLastWriteTimeUtc(Path.Combine(d, "donnees.pak")));
        // Un second passage n'a plus rien à faire, et l'estimation le sait.
        Assert.Equal(0, Compression.Compresser(d, null, default).Faits);
        Assert.InRange(Compression.Peser("jeu", d, default).Gain!.Value, 0, 100_000);

        Assert.Equal((1, 0), (Compression.Defaire(d, null, default) is var b ? b.Faits : 0, b.Laisses));
        Assert.Equal(avant.SurDisque, Compression.Mesurer("jeu", d, default).SurDisque);
        Assert.Equal(texte, File.ReadAllBytes(Path.Combine(d, "donnees.pak")));
    }

    [Fact]
    public void Un_fichier_ouvert_en_ecriture_est_laisse()
    {
        var d = Dossier("ouvert");
        var f = Path.Combine(d, "base.dat");
        File.WriteAllBytes(f, Texte(200_000));
        using var tenu = new FileStream(f, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        var bilan = Compression.Compresser(d, null, default);
        Assert.Equal((0, 1, false), (bilan.Faits, bilan.Laisses, bilan.Refuse));
    }

    [Fact]
    public void Windows_les_dossiers_personnels_et_le_reseau_ne_se_compressent_pas()
    {
        Assert.NotNull(Compression.Refus(Environment.GetFolderPath(Environment.SpecialFolder.Windows)));
        Assert.NotNull(Compression.Refus(Environment.SystemDirectory));
        Assert.NotNull(Compression.Refus(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)));
        Assert.NotNull(Compression.Refus(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
        Assert.NotNull(Compression.Refus(@"C:\"));
        Assert.NotNull(Compression.Refus(AppContext.BaseDirectory));
        Assert.NotNull(Compression.Refus(Path.Combine(_racine, "absent")));
        Assert.Throws<IOException>(() => Compression.Compresser(Environment.SystemDirectory, null, default));
        Assert.Null(Compression.Refus(Dossier("ok")));
    }

    /// <summary>Le lieu ordinaire d'un jeu. Lancé en administrateur sur la machine jetable de GitHub.</summary>
    [EssaiReel("HYGIE_ESSAI_ADMIN")]
    public void Un_logiciel_de_Program_Files_se_compresse_et_se_defait()
    {
        var d = Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), $"Hygie-essai-{Guid.NewGuid():N}")).FullName;
        try
        {
            var texte = Texte(3_000_000);
            File.WriteAllBytes(Path.Combine(d, "donnees.pak"), texte);
            var bilan = Compression.Compresser(d, null, default);
            Assert.Equal((1, 0, false), (bilan.Faits, bilan.Laisses, bilan.Refuse));
            Assert.InRange(bilan.Gagne, 1_000_000, 3_000_000);
            Assert.Equal(texte, File.ReadAllBytes(Path.Combine(d, "donnees.pak")));
            Assert.Equal(1, Compression.Defaire(d, null, default).Faits);
            Assert.Equal(0, Compression.Mesurer("jeu", d, default).DejaGagne);
        }
        finally { Directory.Delete(d, recursive: true); }
    }

    // --- Mettre de côté ---

    /// <summary>Un autre disque de ce PC. Rien n'y reste : le dossier d'Hygie n'est retiré que s'il est vide.</summary>
    [EssaiReel("HYGIE_ESSAI_ADMIN")]
    public void Un_dossier_part_sur_un_vrai_second_disque_et_revient()
    {
        var source = Remplir();
        var ici = Volumes.Identifiant(Path.GetPathRoot(source)!);
        var disque = Volumes.Lister().First(l => l.Volume != ici && l.Libre > 2L << 30);
        var mis = MisDeCote.Copier(source, disque, DateTime.Now, null, default);
        var endroit = MisDeCote.Endroit(mis, Volumes.Retrouver(mis.Volume)!)!;
        try
        {
            Assert.True(MisDeCote.Identique(mis, disque.Racine, default));
            Directory.Delete(source, recursive: true);
            Assert.Equal(source, MisDeCote.Ramener(mis, disque.Racine, null, default));
            Assert.Equal(Hasard(5000), File.ReadAllBytes(Path.Combine(source, "a.jpg")));
        }
        finally
        {
            Directory.Delete(endroit, recursive: true);
            if (!Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(endroit)!).Any())
                Directory.Delete(Path.GetDirectoryName(endroit)!);
        }
    }

    private Lecteur Disque(string racine, long libre = 1L << 40, string volume = "disque-d-essai") => new(racine, "Archives", volume, libre, 1L << 41, true, 1);

    private string Remplir()
    {
        var d = Dossier(@"vacances");
        Directory.CreateDirectory(Path.Combine(d, "vide"));
        Directory.CreateDirectory(Path.Combine(d, @"plage\soir"));
        File.WriteAllBytes(Path.Combine(d, "a.jpg"), Hasard(5000));
        File.WriteAllText(Path.Combine(d, @"plage\soir\é.txt"), "salut");
        File.SetAttributes(Path.Combine(d, @"plage\soir\é.txt"), FileAttributes.Hidden);
        return d;
    }

    [Fact]
    public void Un_dossier_mis_de_cote_se_retrouve_entier_et_revient()
    {
        var (source, disque) = (Remplir(), Dossier("disque"));
        var mis = MisDeCote.Copier(source, Disque(disque), new(2026, 12, 24), null, default);
        Assert.Equal((source, 2, 5005L), (mis.Origine, mis.Fichiers, mis.Taille));
        Assert.Equal(Path.Combine(MisDeCote.SousDossier, "vacances"), mis.Relatif);
        Assert.True(Directory.Exists(Path.Combine(disque, mis.Relatif, "vide")));
        Assert.True(MisDeCote.Identique(mis, disque, default));
        Assert.Equal(mis, Assert.Single(MisDeCote.Lire()));
        Assert.True(File.Exists(Path.Combine(source, "a.jpg")));
        // Modifié pendant la copie : ce n'est plus la même chose, l'original ne doit pas partir.
        File.WriteAllText(Path.Combine(source, "nouveau.txt"), "x");
        Assert.False(MisDeCote.Identique(mis, disque, default));
        File.Delete(Path.Combine(source, "nouveau.txt"));
        Assert.True(MisDeCote.Identique(mis, disque, default));
        File.Delete(Path.Combine(source, "a.jpg"));
        Assert.False(MisDeCote.Identique(mis, disque, default));

        // Encore là : il se pose à côté.
        Assert.Equal(source + " (2)", MisDeCote.Ramener(mis, disque, null, default));
        Directory.Delete(source, true);
        Assert.Equal(source, MisDeCote.Ramener(mis, disque, null, default));
        Assert.Equal("salut", File.ReadAllText(Path.Combine(source, @"plage\soir\é.txt")));
        Assert.True(File.Exists(Path.Combine(disque, mis.Relatif, "a.jpg")));
        MisDeCote.Oublier(mis);
        Assert.Empty(MisDeCote.Lire());
    }

    [Fact]
    public void Rien_ne_reste_d_une_copie_arretee_ou_impossible()
    {
        var (source, disque) = (Remplir(), Dossier("disque"));
        Assert.Contains("Il faudrait", Assert.Throws<IOException>(() => MisDeCote.Copier(source, Disque(disque, libre: 4000), DateTime.Now, null, default)).Message);
        using (new FileStream(Path.Combine(source, "a.jpg"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Throws<IOException>(() => MisDeCote.Copier(source, Disque(disque), DateTime.Now, null, default));
        using var arret = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => MisDeCote.Copier(source, Disque(disque), DateTime.Now, new Direct(_ => arret.Cancel()), arret.Token));
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(disque, MisDeCote.SousDossier)));
        Assert.Empty(MisDeCote.Lire());
    }

    private sealed class Direct(Action<double> agir) : IProgress<double> { public void Report(double v) => agir(v); }

    [Fact]
    public void Un_lien_dans_le_dossier_arrete_tout()
    {
        var source = Remplir();
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{source}\\lien\" \"{Dossier("ailleurs")}\"") { CreateNoWindow = true })!.WaitForExit();
        try { Assert.Contains("lien", Assert.Throws<IOException>(() => MisDeCote.Copier(source, Disque(Dossier("disque")), DateTime.Now, null, default)).Message); }
        finally { Directory.Delete(Path.Combine(source, "lien")); }
    }

    [Fact]
    public void Ce_qui_doit_rester_a_sa_place_y_reste()
    {
        Assert.NotNull(MisDeCote.Refus(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)));
        Assert.NotNull(MisDeCote.Refus(Environment.SystemDirectory));
        Assert.NotNull(MisDeCote.Refus(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft")));
        Assert.NotNull(MisDeCote.Refus(@"\\serveur\partage"));
        var source = Remplir();
        var ici = Volumes.Identifiant(Path.GetPathRoot(source)!)!;
        Assert.Contains("déjà", Assert.Throws<IOException>(() => MisDeCote.Copier(source, Disque(Dossier("d"), volume: ici), DateTime.Now, null, default)).Message);
    }

    [Fact]
    public void Le_carnet_ne_choisit_ni_quoi_lire_ni_ou_ecrire()
    {
        var disque = Dossier("disque");
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(disque, MisDeCote.SousDossier, "x")).FullName, "f"), "f");
        var bon = new DossierMisDeCote(Path.Combine(_racine, "retour"), "v", "le disque", Path.Combine(MisDeCote.SousDossier, "x"), default, 1, 1);
        foreach (var relatif in new[] { @"..\ailleurs", MisDeCote.SousDossier, @"Hygie-Mis-de-cote\..\..\secret", _racine })
            Assert.Throws<IOException>(() => MisDeCote.Ramener(bon with { Relatif = relatif }, disque, null, default));
        foreach (var origine in new[] { Path.Combine(Environment.SystemDirectory, "x"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Start Menu\Programs\Startup"), @"\\serveur\x\y", @"C:\" })
            Assert.Throws<IOException>(() => MisDeCote.Ramener(bon with { Origine = origine }, disque, null, default));
        Assert.Equal(bon.Origine, MisDeCote.Ramener(bon, disque, null, default));
        File.WriteAllText(MisDeCote.Carnet, """[null,{"Origine":"relatif","Volume":"v","Disque":"d","Relatif":"r"},{"Origine":"C:\\x"}]""");
        Assert.Empty(MisDeCote.Lire());
        File.WriteAllText(MisDeCote.Carnet, "abîmé");
        Assert.Empty(MisDeCote.Lire());
    }
}
