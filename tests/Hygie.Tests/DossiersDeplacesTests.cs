using System.Security.Principal;
using Hygie.Coeur.Espace;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

/// <summary>Toujours sur des dossiers fabriqués : jamais les vrais Documents de qui lance les essais.</summary>
[Collection("Sauvegardes")]
public sealed class DossiersDeplacesTests : IDisposable
{
    private static readonly Guid Docs = DossiersConnus.Documents, Imgs = DossiersConnus.Images;
    private readonly string _bac = Directory.CreateTempSubdirectory("hygie-deplaces-").FullName, _preferences = Preferences.Fichier;
    private readonly Dictionary<Guid, string> _windows = [];
    private readonly (Func<Guid, string?>, Func<Guid, string?>, Action<Guid, string>, Func<IReadOnlyList<string>>) _avant = (DossiersDeplaces.Lieu, DossiersDeplaces.LieuDOrigine, DossiersDeplaces.Definir, DossiersDeplaces.EnNuage);

    public DossiersDeplacesTests()
    {
        Preferences.Fichier = Path.Combine(_bac, "preferences.json");
        Directory.CreateDirectory(Autre);
        Poser(@"Documents\lettre.txt", "bonjour");
        Poser(@"Documents\Travail\bilan.txt", "42");
        _windows[Docs] = Profil("Documents");
        _windows[Imgs] = Profil("Pictures");
        Directory.CreateDirectory(Profil("Pictures"));
        DossiersDeplaces.Lieu = g => _windows.GetValueOrDefault(g);
        DossiersDeplaces.LieuDOrigine = g => g == Docs ? Profil("Documents") : g == Imgs ? Profil("Pictures") : null;
        DossiersDeplaces.Definir = (g, chemin) => _windows[g] = chemin;
        DossiersDeplaces.EnNuage = () => [];
    }

    public void Dispose()
    {
        (DossiersDeplaces.Lieu, DossiersDeplaces.LieuDOrigine, DossiersDeplaces.Definir, DossiersDeplaces.EnNuage) = _avant;
        Preferences.Fichier = _preferences;
        Chemins.Relire();
        foreach (var f in Directory.EnumerateFileSystemEntries(_bac, "*", SearchOption.AllDirectories))
            File.SetAttributes(f, FileAttributes.Normal);
        Directory.Delete(_bac, recursive: true);
    }

    private string Profil(string nom) => Path.Combine(_bac, "profil", nom);
    private string Autre => Path.Combine(_bac, "autre");
    private Lecteur Disque(long libre = 1L << 40) => new(Autre + @"\", "Données", @"\\?\Volume{autre}\", libre, 1L << 41, false, 2);
    private DossierPersonnel Documents => DossiersDeplaces.Lister().Single(d => d.Nom == "Documents");
    private BilanDeplacement Partir(IProgress<double>? avance = null) => DossiersDeplaces.Deplacer(Documents, Disque(), avance, CancellationToken.None);

    private void Poser(string relatif, string contenu)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Profil(relatif))!);
        File.WriteAllText(Profil(relatif), contenu);
    }

    [Fact]
    public void Il_part_relu_et_Windows_suit_sans_que_l_original_bouge()
    {
        Poser(@"Documents\desktop.ini", "[.ShellClassInfo]");
        File.SetAttributes(Profil(@"Documents\desktop.ini"), FileAttributes.Hidden | FileAttributes.System);
        File.SetAttributes(Profil("Documents"), FileAttributes.ReadOnly | FileAttributes.Directory);

        var bilan = Partir();

        var ici = Path.Combine(Autre, "Documents");
        Assert.Equal((ici, 3), (bilan.Nouveau, bilan.Fichiers));
        Assert.Equal(ici, _windows[Docs]);
        Assert.Equal("42", File.ReadAllText(Path.Combine(ici, @"Travail\bilan.txt")));
        Assert.Equal("bonjour", File.ReadAllText(Profil(@"Documents\lettre.txt")));
        Assert.True(File.GetAttributes(Path.Combine(ici, "desktop.ini")).HasFlag(FileAttributes.Hidden));
        Assert.True(File.GetAttributes(ici).HasFlag(FileAttributes.ReadOnly));
        Assert.True(Documents.EstDeplace);
        Assert.True(DossiersDeplaces.Pareils(bilan.Nouveau, bilan.Ancien, CancellationToken.None));
    }

    [Fact]
    public void Les_autres_comptes_du_PC_n_y_entrent_pas()
    {
        var regles = new DirectoryInfo(Partir().Nouveau).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<System.Security.AccessControl.AuthorizationRule>().ToList();

        Assert.Equal(3, regles.Count);
        Assert.DoesNotContain(regles, r => r.IsInherited || r.IdentityReference is SecurityIdentifier s && (s.IsWellKnown(WellKnownSidType.BuiltinUsersSid) || s.IsWellKnown(WellKnownSidType.AuthenticatedUserSid) || s.IsWellKnown(WellKnownSidType.WorldSid)));
    }

    [Fact]
    public void Un_fichier_ecrit_pendant_la_copie_arrete_tout()
    {
        Assert.Throws<IOException>(() => Partir(new Aussitot(() => Poser(@"Documents\nouveau.txt", "écrit entre-temps"))));

        Assert.Equal(Profil("Documents"), _windows[Docs]);
        Assert.Empty(Directory.GetFileSystemEntries(Autre));
        Assert.True(File.Exists(Profil(@"Documents\nouveau.txt")));
    }

    [Fact]
    public void Windows_refuse_et_la_copie_est_retiree()
    {
        DossiersDeplaces.Definir = (_, _) => throw new IOException("non");

        Assert.Throws<IOException>(() => Partir());

        Assert.Empty(Directory.GetFileSystemEntries(Autre));
        Assert.True(File.Exists(Profil(@"Documents\lettre.txt")));
    }

    [Fact]
    public void OneDrive_le_reseau_et_un_dossier_dans_l_autre_sont_refuses()
    {
        Assert.Null(DossiersDeplaces.Refus(Documents));
        DossiersDeplaces.EnNuage = () => [Path.Combine(_bac, "profil")];
        Assert.Contains("OneDrive", DossiersDeplaces.Refus(Documents));
        Assert.Throws<IOException>(() => Partir());
        DossiersDeplaces.EnNuage = () => [];
        Assert.Contains("réseau", DossiersDeplaces.Refus(Documents with { Chemin = @"\\serveur\moi\Documents" }));
        _windows[Imgs] = Profil(@"Documents\Images");
        Assert.Contains("Images", DossiersDeplaces.Refus(Documents));
    }

    [Fact]
    public void Une_moitie_laissee_par_une_coupure_est_retiree_au_passage_suivant()
    {
        string Un(string nom, int jours)
        {
            var d = Directory.CreateDirectory(Path.Combine(Autre, nom)).FullName;
            File.WriteAllText(Path.Combine(d, "a"), "a");
            Directory.SetCreationTime(d, DateTime.Now.AddDays(-jours));
            return d;
        }
        var (vieille, neuve, autre) = (Un($".{Guid.NewGuid():N}.hygie-partiel", 2), Un($".{Guid.NewGuid():N}.hygie-partiel", 0), Un(".a moi.hygie-partiel", 9));

        Partir();

        Assert.False(Directory.Exists(vieille));
        Assert.True(Directory.Exists(neuve) && Directory.Exists(autre));
    }

    [Fact]
    public void Un_carton_perime_ne_deplace_rien()
    {
        var vieux = Documents;
        Partir();
        Assert.Throws<IOException>(() => DossiersDeplaces.Deplacer(vieux, Disque(), null, CancellationToken.None));
        Assert.Single(Directory.GetDirectories(Autre));
    }

    [Fact]
    public void Trop_peu_de_place_se_dit_avant() => Assert.Throws<IOException>(() => DossiersDeplaces.Deplacer(Documents, Disque(1000), null, CancellationToken.None));

    [Fact]
    public void L_ancien_encore_pareil_suffit_a_revenir()
    {
        Partir();

        var retour = DossiersDeplaces.Ramener(Documents, null, CancellationToken.None);

        Assert.Equal((0, Profil("Documents")), (retour.Fichiers, _windows[Docs]));
        Assert.False(Documents.EstDeplace);
        Assert.True(File.Exists(Path.Combine(Autre, @"Documents\lettre.txt")));
    }

    [Fact]
    public void Il_revient_avec_ce_qui_a_ete_ecrit_la_bas()
    {
        Partir();
        File.WriteAllText(Path.Combine(Autre, @"Documents\neuf.txt"), "neuf");

        // L'ancien est encore là, sans « neuf.txt » : le désigner de nouveau perdrait un fichier.
        Assert.Throws<IOException>(() => DossiersDeplaces.Ramener(Documents, null, CancellationToken.None));
        Directory.Move(Profil("Documents"), Profil("ancien"));
        DossiersDeplaces.Ramener(Documents, null, CancellationToken.None);

        Assert.Equal("neuf", File.ReadAllText(Profil(@"Documents\neuf.txt")));
        Assert.Equal(Profil("Documents"), _windows[Docs]);
    }

    [Theory]
    [InlineData(@"Documents", @">Documents")]
    [InlineData(@"Documents\Travail", @">Documents\Travail")]
    [InlineData(@"", @"|>Documents")] // Tout le profil : le dossier en est sorti, il s'ajoute.
    [InlineData(@"Pictures", @"Pictures")]
    public void La_sauvegarde_suit_puis_revient(string avant, string apres)
    {
        string Vrai(string court) => court.StartsWith('>') ? Path.Combine(Autre, court[1..]) : Path.TrimEndingDirectorySeparator(Profil(court));
        Preferences.Modifier(p => p.Sauvegarde = new() { Volume = "v", Dossiers = [Vrai(avant)] });

        Partir();
        Assert.Equal(apres.Split('|').Select(Vrai), Preferences.Lire().Sauvegarde!.Dossiers);

        DossiersDeplaces.Ramener(Documents, null, CancellationToken.None);
        Assert.Equal([Vrai(avant)], Preferences.Lire().Sauvegarde!.Dossiers);
    }

    [Fact]
    public void Sa_sauvegarde_ne_doit_pas_etre_sur_le_meme_disque()
    {
        var (disque, voisin, autre) = (Disque(), new Lecteur(@"F:\", "", "voisin", 1, 1, false, 2), new Lecteur(@"G:\", "", "autre", 1, 1, true, 3));
        bool Ensemble(string volume, string dossier) => DossiersDeplaces.AvecSaSauvegarde(Documents, disque, [new() { Volume = volume, Dossiers = [dossier] }], [disque, voisin, autre]);

        Assert.True(Ensemble(disque.Volume, Profil("Documents")));
        Assert.True(Ensemble("voisin", Profil("Documents"))); // Une autre partition du même disque.
        Assert.False(Ensemble("autre", Profil("Documents")));
        Assert.False(Ensemble(disque.Volume, Profil("Pictures")));
    }

    [Fact]
    public void Un_disque_externe_ou_en_FAT_n_est_pas_propose()
    {
        var avant = DossiersDeplaces.Format;
        try
        {
            DossiersDeplaces.Format = r => r == @"H:\" ? "exFAT" : "NTFS";
            Lecteur Un(string racine, bool externe) => new(racine, "", racine, 1, 1, externe, 1);
            Assert.Equal(@"D:\", Assert.Single(DossiersDeplaces.Disques([Un(@"D:\", false), Un(@"E:\", true), Un(@"H:\", false), Volumes.Reseau(@"\\nas\moi")])).Racine);
        }
        finally { DossiersDeplaces.Format = avant; }
    }

    [Fact]
    public void Windows_dit_ou_sont_les_dossiers()
    {
        foreach (var d in new[] { DossiersConnus.Documents, DossiersConnus.Images, DossiersConnus.Telechargements })
            Assert.True(Path.IsPathFullyQualified(DossiersConnus.Lire(d)!) && Path.IsPathFullyQualified(DossiersConnus.Origine(d)!));
        Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures, Environment.SpecialFolderOption.DoNotVerify), DossiersConnus.Lire(DossiersConnus.Images), ignoreCase: true);
        Assert.Contains(DossiersConnus.Lire(DossiersConnus.Telechargements)!, Chemins.Proteges, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Sur la machine de GitHub seulement : ici, ce serait la vraie Musique de quelqu'un.</summary>
    [EssaiReel("HYGIE_ESSAI_ADMIN")]
    public void Windows_accepte_le_nouvel_endroit()
    {
        var avant = DossiersConnus.Lire(DossiersConnus.Musique)!;
        var ailleurs = Directory.CreateDirectory(Path.Combine(_bac, "musique")).FullName;
        try
        {
            DossiersConnus.Definir(DossiersConnus.Musique, ailleurs);
            Assert.Equal(ailleurs, DossiersConnus.Lire(DossiersConnus.Musique), ignoreCase: true);
            Assert.NotEqual(ailleurs, DossiersConnus.Origine(DossiersConnus.Musique));
        }
        finally { DossiersConnus.Definir(DossiersConnus.Musique, avant); }
        Assert.Equal(avant, DossiersConnus.Lire(DossiersConnus.Musique));
    }

    private sealed class Aussitot(Action faire) : IProgress<double>
    {
        public void Report(double value) => faire();
    }
}
