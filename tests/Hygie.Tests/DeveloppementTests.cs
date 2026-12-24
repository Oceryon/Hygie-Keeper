using System.Diagnostics;
using System.Runtime.InteropServices;
using Hygie.Coeur.Developpement;
using Hygie.Coeur.Espace;
using Microsoft.Win32.SafeHandles;

namespace Hygie.Tests;

public sealed class DeveloppementTests : IDisposable
{
    private readonly string _racine = Directory.CreateTempSubdirectory("hygie-dev-").FullName;

    public void Dispose()
    {
        // Git écrit ses objets en lecture seule.
        foreach (var f in Directory.EnumerateFiles(_racine, "*", SearchOption.AllDirectories))
            File.SetAttributes(f, FileAttributes.Normal);
        Directory.Delete(_racine, recursive: true);
    }

    private string Poser(string chemin, string texte = "x")
    {
        var complet = Path.Combine(_racine, chemin);
        Directory.CreateDirectory(Path.GetDirectoryName(complet)!);
        File.WriteAllText(complet, texte);
        return complet;
    }

    private IReadOnlyList<Projet> Chercher(string profil = "ailleurs") =>
        Projets.Chercher(_racine, new PerimetrePersonnel(_racine, [], []), Path.Combine(_racine, profil), null, default);

    private static bool Dedans(string f) => true;

    // --- Ce qui se refait ---

    [Theory]
    [InlineData("node_modules", "package.json", true, GenreRefait.Node)]
    [InlineData("node_modules", "package.json|yarn.lock", false, GenreRefait.Node)]
    [InlineData("bin", "Appli.csproj", false, GenreRefait.DotNet)]
    [InlineData("OBJ", "Appli.fsproj", false, GenreRefait.DotNet)]
    [InlineData(".venv", "requirements.txt", false, GenreRefait.Python)]
    [InlineData("target", "Cargo.toml", false, GenreRefait.Rust)]
    [InlineData("target", "pom.xml", false, GenreRefait.Maven)]
    [InlineData("build", "build.gradle.kts", false, GenreRefait.Gradle)]
    [InlineData(".next", "package.json", false, GenreRefait.Web)]
    public void Un_dossier_qui_se_refait_se_reconnait(string dossier, string voisins, bool versionne, GenreRefait attendu) =>
        Assert.Equal(attendu, Projets.Reconnaitre(dossier, voisins.Split('|'), versionne, Dedans));

    [Theory]
    [InlineData("node_modules", "lisezmoi.txt", true)]
    // Une application installée livre package.json et ses modules, sans la liste de ce qu'il faut retélécharger.
    [InlineData("node_modules", "package.json", false)]
    [InlineData("node_modules", "package.json|package-lock.json|Appli.exe", false)]
    [InlineData("bin", "outil.py", true)]
    [InlineData("build", "package.json", true)]
    [InlineData("target", "photos.txt", true)]
    [InlineData("env", "notes.txt", true)]
    [InlineData("src", "Appli.csproj", true)]
    public void Sans_de_quoi_le_refaire_un_dossier_n_est_pas_propose(string dossier, string voisins, bool versionne) =>
        Assert.Null(Projets.Reconnaitre(dossier, voisins.Split('|'), versionne, Dedans));

    [Fact]
    public void Un_dossier_env_ordinaire_n_est_pas_un_environnement_Python() =>
        Assert.Null(Projets.Reconnaitre("env", ["requirements.txt"], true, _ => false));

    // --- Recherche ---

    [Fact]
    public void Un_projet_rend_ses_dossiers_mesures_sans_compter_ses_sources()
    {
        Poser(@"site\package.json"); Poser(@"site\package-lock.json");
        Poser(@"site\node_modules\a\index.js", new string('a', 5000));
        Poser(@"site\src\page.js", new string('b', 300));
        var p = Assert.Single(Chercher());
        Assert.Equal("site", p.Nom);
        Assert.Equal(5000, p.Taille);
        Assert.Equal(302, p.Autre);
        Assert.False(p.AGit);
    }

    [Fact]
    public void Une_base_de_donnees_dans_la_sortie_la_fait_laisser()
    {
        Poser(@"appli\Appli.csproj"); Poser(@"appli\bin\Debug\clients.sqlite"); Poser(@"appli\obj\x.dll");
        var p = Assert.Single(Chercher());
        Assert.Equal("clients.sqlite", p.Refaits.Single(r => r.Chemin.EndsWith("bin", StringComparison.Ordinal)).Donnees);
        Assert.Null(p.Refaits.Single(r => r.Chemin.EndsWith("obj", StringComparison.Ordinal)).Donnees);
    }

    /// <summary>Les modules des extensions de Visual Studio Code vivent dans le profil, avec tout l'air d'un projet.</summary>
    [Fact]
    public void Les_dossiers_des_outils_dans_le_profil_sont_laisses()
    {
        Poser(@"moi\.vscode\extensions\x\package.json"); Poser(@"moi\.vscode\extensions\x\yarn.lock"); Poser(@"moi\.vscode\extensions\x\node_modules\a.js");
        Assert.Empty(Chercher("moi"));
        Assert.Single(Chercher());
    }

    [Fact]
    public void Un_projet_touche_recemment_n_est_pas_propose()
    {
        var maintenant = new DateTime(2026, 12, 24);
        Projet P(string nom, DateTime le, long taille) => new($@"C:\{nom}", true, false, le, 0, [new($@"C:\{nom}\bin", GenreRefait.DotNet, taille)]);
        var dormants = Projets.Dormants([P("petit", maintenant.AddMonths(-9), 10 << 20), P("gros", maintenant.AddMonths(-4), 90 << 20), P("vivant", maintenant.AddDays(-80), 900 << 20), P("miettes", maintenant.AddYears(-2), 4 << 20)], maintenant, 3);
        Assert.Equal(["gros", "petit"], dormants.Select(p => p.Nom));
    }

    /// <summary>Sur ce PC, en lecture seule : la recherche finit, et ne propose rien d'un programme installé.</summary>
    [EssaiReel]
    public async Task La_recherche_sur_ce_PC_aboutit()
    {
        long depart = Stopwatch.GetTimestamp();
        using var limite = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var projets = Projets.Chercher(null, limite.Token);
        var duree = Stopwatch.GetElapsedTime(depart);
        var dormants = Projets.Dormants(projets, DateTime.Now, 1).Take(5).ToList();
        var etats = new List<Projet>();
        foreach (var p in dormants.Concat(projets.Where(p => p.EstArbre).Take(5)))
            etats.Add(await Projets.InterrogerAsync(p, limite.Token));
        File.WriteAllLines(Path.Combine(Path.GetTempPath(), "dev-reel.txt"), projets.OrderByDescending(p => p.Taille).Select(p => $"{p.Taille >> 20} Mo {p.Autre >> 20} Mo {p.Travail:yyyy-MM-dd} {(p.EstArbre ? "arbre" : "")} {p.Dossier} : {string.Join(", ", p.Refaits.Select(r => $"{r.Genre} {r.Donnees}").Distinct())}")
            .Prepend($"{duree}").Concat(etats.Select(e => $"{e.Dossier} {e.Git?.Phrase()}")).Concat(DisquesVirtuels.Lister().Select(d => d.ToString())));
        Assert.DoesNotContain(projets, p => p.Dossier.Contains(@"\Program Files", StringComparison.OrdinalIgnoreCase) || p.Dossier.Contains(@"\AppData\", StringComparison.OrdinalIgnoreCase));
    }

    // --- Git ---

    [Fact]
    public void L_etat_d_un_depot_se_comprend()
    {
        var e = LecteurGit.Comprendre("# branch.oid abc\n# branch.head essai\n# stash 2\n1 .M N... 100644 100644 100644 a a fichier.cs\nu UU x\n? nouveau.txt\n", "origin\n", "3\n");
        Assert.Equal(new EtatGit("essai", 2, 1, 3, 2, false), e);
        Assert.Equal("Seulement sur ce PC : 2 fichiers modifiés, 1 fichier nouveau, 3 commits non envoyés, 2 mis de côté (stash).", e.Phrase());
    }

    [Fact]
    public void Un_depot_sans_distant_le_dit()
    {
        var e = LecteurGit.Comprendre("# branch.head main\n", "", "12\n");
        Assert.False(e.ToutEstAilleurs);
        Assert.Equal("Ce dépôt n'existe que sur ce PC.", e.Phrase());
        Assert.True(LecteurGit.Comprendre("# branch.head main\n", "origin\n", "0\n").ToutEstAilleurs);
        // Git n'a pas répondu sur les distants : on ne l'invente pas.
        Assert.False(LecteurGit.Comprendre("# branch.head main\n", null, "0\n").SansDistant);
    }

    [Theory]
    [InlineData("[core]\n\tbare = false\n[remote \"origin\"]\n\turl = https://exemple.fr/x.git\n", true)]
    [InlineData("[core]\n\tfsmonitor = calc.exe\n", false)]
    [InlineData("[core] FSMonitor = calc.exe\n", false)]
    [InlineData("[filter \"x\"]\n\tclean = calc.exe\n", false)]
    [InlineData("[Filter.x]\n\tclean = calc.exe\n", false)]
    [InlineData("[include]\n\tpath = ailleurs\n", false)]
    [InlineData("[includeIf \"gitdir:x\"]\n\tpath = ailleurs\n", false)]
    [InlineData("[extensions]\n\tworktreeConfig = true\n", false)]
    [InlineData("[core]\n\texcludesFile = //serveur/partage/x\n", false)]
    [InlineData("[core]\n\texcludesFile = \"\\\\\\\\serveur\\\\partage\\\\x\"\n", false)]
    [InlineData("[diff]\n\torderFile = \"\"//serveur/partage/x\n", false)]
    [InlineData("[core]\n\tworktree = \\\n//serveur/partage\n", false)]
    [InlineData("[core]\n\tworktree = ../../../module\n", true)]
    [InlineData("[remote \"origin\"]\n\turl = //serveur/partage/x.git\n", true)]
    [InlineData("[remote \"origin\"]\n\tpromisor = true\n", false)]
    [InlineData("[extensions]\n\tpartialClone = origin\n", false)]
    public void Un_depot_qui_lancerait_un_programme_n_est_pas_interroge(string config, bool sur) => Assert.Equal(sur, LecteurGit.ConfigurationSure(config));

    [Fact]
    public async Task Git_repond_pour_de_vrai()
    {
        // En administrateur, git passe par le Bureau : une session de service, comme chez GitHub, n'en a pas.
        if (LecteurGit.Programme() is not { } git || Hygie.Coeur.Systeme.Privileges.EstAdministrateur())
            return;
        var depot = Path.Combine(_racine, "dépôt d'essai");
        Directory.CreateDirectory(depot);
        void Git(string arguments)
        {
            using var p = Process.Start(new ProcessStartInfo(git, $"-c user.name=essai -c user.email=essai@exemple.fr -c commit.gpgsign=false {arguments}") { WorkingDirectory = depot, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true })!;
            p.WaitForExit();
            Assert.Equal(0, p.ExitCode);
        }
        Git("init -b main");
        Poser(@"dépôt d'essai\Appli.csproj"); Poser(@"dépôt d'essai\.gitignore", "obj/\n"); Poser(@"dépôt d'essai\bin\suivi.dll"); Poser(@"dépôt d'essai\obj\x.dll");
        Git("add -A"); Git("commit -m un");
        Git($"worktree add \"{Path.Combine(_racine, "arbre")}\" -b essai");
        Poser(@"dépôt d'essai\Appli.csproj", "changé"); Poser(@"dépôt d'essai\neuf.cs");

        var projets = Chercher();
        var p = await Projets.InterrogerAsync(projets.Single(x => !x.EstArbre), default);
        Assert.Equal(new EtatGit("main", 1, 1, 1, 0, true), p.Git);
        // « bin » est dans le dépôt : il ne se refait pas, il se perd.
        Assert.Equal("des fichiers suivis par git", p.Refaits.Single(r => r.Chemin.EndsWith("bin", StringComparison.Ordinal)).Donnees);
        Assert.Null(p.Refaits.Single(r => r.Chemin.EndsWith("obj", StringComparison.Ordinal)).Donnees);

        var arbre = projets.Single(x => x.EstArbre);
        Assert.Equal("arbre", arbre.Nom);
        Assert.Equal($"git -C \"{depot}\" worktree remove \"{arbre.Dossier}\"", LecteurGit.CommandeRetrait(arbre.Dossier));

        Poser(@"dépôt d'essai\.git\objects\info\alternates", "//serveur/partage/objects\n");
        Assert.Null(await LecteurGit.LireAsync(depot, default));
        File.Delete(Path.Combine(depot, @".git\objects\info\alternates"));
        Assert.NotNull(await LecteurGit.LireAsync(depot, default));

        File.AppendAllText(Path.Combine(depot, ".git", "config"), "[filter \"x\"]\n\tclean = false\n");
        Assert.Null(await LecteurGit.LireAsync(depot, default));
        // La configuration du dépôt principal vaut aussi pour ses arbres.
        Assert.Null(await LecteurGit.LireAsync(arbre.Dossier, default));
    }

    /// <summary>La commande est faite pour être collée : un nom de dossier ne doit rien y lancer.</summary>
    [Theory]
    [InlineData("arbre", true)]
    [InlineData("$(calc)", false)]
    [InlineData("a`b", false)]
    [InlineData("%TEMP%", false)]
    public void La_commande_a_coller_refuse_un_nom_piege(string nom, bool attendue)
    {
        Poser(@"depot\.git\worktrees\x\commondir", "../..");
        Poser($@"{nom}\.git", $"gitdir: {Path.Combine(_racine, @"depot\.git\worktrees\x")}");
        Assert.Equal(attendue, LecteurGit.CommandeRetrait(Path.Combine(_racine, nom)) is not null);
    }

    [Fact]
    public void Un_depot_ne_mene_pas_sur_le_reseau()
    {
        Poser(@"piege\.git", @"gitdir: \\serveur\partage\.git\worktrees\x");
        Assert.Null(LecteurGit.DossierGit(Path.Combine(_racine, "piege")));
    }

    // --- Disques virtuels ---

    [Fact]
    public async Task Un_disque_virtuel_se_resserre_pour_de_vrai()
    {
        var fichier = Path.Combine(_racine, "essai.vhdx");
        Creer(fichier, 64 << 20);
        long avant = new FileInfo(fichier).Length;
        long gagne = await DisquesVirtuels.ResserrerAsync(fichier, null, default);
        Assert.InRange(gagne, 0, avant);
        Assert.True(File.Exists(fichier));
        using (new FileStream(fichier, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.True(DisquesVirtuels.Lire("essai", fichier)!.Sert);
            Assert.Contains("sert encore", (await Assert.ThrowsAsync<IOException>(() => DisquesVirtuels.ResserrerAsync(fichier, null, default))).Message);
        }
        Assert.False(DisquesVirtuels.Lire("essai", fichier)!.Sert);
    }

    [Fact]
    public void Les_distributions_se_lisent_dans_le_registre()
    {
        var chemin = $@"Software\Hygie-essais\{Guid.NewGuid():N}";
        using (var cle = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(chemin))
        {
            void Ajouter(string nom, string dossier, string? disque = null)
            {
                using var d = cle.CreateSubKey(nom);
                d.SetValue("DistributionName", nom); d.SetValue("BasePath", dossier);
                if (disque is not null) d.SetValue("VhdFileName", disque);
            }
            Ajouter("Ubuntu", @"\\?\C:\Linux\u"); Ajouter("docker-desktop-data", @"C:\Docker", "d.vhdx"); Ajouter("Piege", @"\\serveur\partage");
        }
        try
        {
            Assert.Equal([("Docker", @"C:\Docker\d.vhdx"), ("Ubuntu", @"C:\Linux\u\ext4.vhdx")], DisquesVirtuels.Distributions(Microsoft.Win32.Registry.CurrentUser, chemin).Order());
        }
        finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(chemin); }
    }

    private static void Creer(string fichier, ulong taille)
    {
        // CREATE_VIRTUAL_DISK_PARAMETERS, première version : seule la taille nous importe.
        var parametres = new byte[56];
        BitConverter.TryWriteBytes(parametres, 1);
        BitConverter.TryWriteBytes(parametres.AsSpan(24), taille);
        var genre = new byte[20];
        BitConverter.TryWriteBytes(genre, 3);
        new Guid("EC984AEC-A0F9-47e9-901F-71415A66345B").TryWriteBytes(genre.AsSpan(4));
        Assert.Equal(0, CreateVirtualDisk(genre, fichier, 0x003f0000, IntPtr.Zero, 0, 0, parametres, IntPtr.Zero, out var disque));
        disque.Dispose();
    }

    [DllImport("virtdisk.dll", CharSet = CharSet.Unicode)]
    private static extern int CreateVirtualDisk(byte[] genre, string chemin, uint acces, IntPtr securite, uint options, uint propres, byte[] parametres, IntPtr suivi, out SafeFileHandle disque);
}
