using Hygie.Coeur.Espace;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Developpement;

public enum GenreRefait { Node, Web, DotNet, Python, Rust, Maven, Gradle }

/// <summary>Un dossier qu'un outil refait tout seul.</summary>
/// <param name="Donnees">Une base de données ou un fichier de travail trouvé dedans : là, rien ne se refait.</param>
/// <param name="Partage">Ses fichiers servent aussi ailleurs (pnpm) : l'enlever rend moins que sa taille.</param>
public sealed record DossierRefait(string Chemin, GenreRefait Genre, long Taille = 0, string? Donnees = null, bool Partage = false)
{
    public string Refaire => Genre switch
    {
        GenreRefait.Node => "« npm install » le refait",
        GenreRefait.Web => "refait au prochain lancement",
        GenreRefait.Python => "« pip install » le refait",
        _ => "refait à la prochaine compilation",
    };
}

/// <param name="Travail">Dernière fois qu'un fichier du projet a changé.</param>
/// <param name="EstArbre">Un arbre de travail secondaire (worktree) d'un dépôt.</param>
/// <param name="Autre">Octets du projet hors de ce qui se refait et du dossier de git.</param>
public sealed record Projet(string Dossier, bool AGit, bool EstArbre, DateTime Travail, long Autre, IReadOnlyList<DossierRefait> Refaits)
{
    public string Nom => Path.GetFileName(Dossier) is { Length: > 0 } n ? n : Dossier;
    public long Taille => Refaits.Sum(r => r.Taille);
    public EtatGit? Git { get; init; }
}

/// <summary>
/// Les projets de code du PC et ce qui s'y refait tout seul : modules téléchargés, sorties de compilation, environnements
/// Python. Un dossier n'est reconnu qu'avec, à côté de lui, le fichier qui permet de le refaire.
/// </summary>
public static class Projets
{
    private const int Profondeur = 12;

    private static readonly HashSet<string> Web = new(StringComparer.OrdinalIgnoreCase) { ".next", ".nuxt", ".svelte-kit", ".angular", ".parcel-cache", ".turbo" };
    private static readonly string[] Verrous = ["package-lock.json", "yarn.lock", "pnpm-lock.yaml", "bun.lockb", "bun.lock", "npm-shrinkwrap.json"];
    private static readonly string[] Pythons = ["requirements.txt", "pyproject.toml", "pipfile", "setup.py", "environment.yml", "uv.lock", "poetry.lock"];

    /// <summary>Un programme écrit parfois ses données à côté de lui : là, « ça se refait » serait faux.</summary>
    private static readonly HashSet<string> Donnees = new(StringComparer.OrdinalIgnoreCase)
        { ".db", ".db3", ".sqlite", ".sqlite3", ".mdf", ".ldf", ".accdb", ".mdb", ".bak", ".kdbx", ".pst", ".docx", ".xlsx", ".pfx", ".pem", ".key" };

    /// <param name="voisins">Noms des fichiers à côté du dossier.</param>
    /// <param name="versionne">Le projet est dans un dépôt git.</param>
    /// <param name="dedans">Ce fichier existe-t-il dans le dossier ?</param>
    internal static GenreRefait? Reconnaitre(string dossier, IReadOnlyCollection<string> voisins, bool versionne, Func<string, bool> dedans)
    {
        bool A(params string[] noms) => voisins.Any(v => noms.Contains(v, StringComparer.OrdinalIgnoreCase));
        bool Finit(params string[] fins) => voisins.Any(v => fins.Any(f => v.EndsWith(f, StringComparison.OrdinalIgnoreCase)));
        switch (dossier.ToLowerInvariant())
        {
            // Une application installée livre aussi package.json et node_modules, sans de quoi les refaire.
            case "node_modules": return A("package.json") && (versionne || A(Verrous)) && !Finit(".exe") ? GenreRefait.Node : null;
            case "bin" or "obj": return Finit(".csproj", ".fsproj", ".vbproj") ? GenreRefait.DotNet : null;
            case ".venv" or "venv" or "env": return A(Pythons) && dedans("pyvenv.cfg") ? GenreRefait.Python : null;
            case "target": return A("cargo.toml") ? GenreRefait.Rust : A("pom.xml") ? GenreRefait.Maven : null;
            case "build" or ".gradle": return A("build.gradle", "build.gradle.kts") ? GenreRefait.Gradle : null;
            case var nom: return Web.Contains(nom) && A("package.json") ? GenreRefait.Web : null;
        }
    }

    /// <summary>Les lecteurs fixes ; Windows, les programmes installés et leurs données sont laissés de côté.</summary>
    public static IReadOnlyList<Projet> Chercher(IProgress<int>? avance, CancellationToken jeton)
    {
        var profil = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return DriveInfo.GetDrives().Where(d => d is { DriveType: DriveType.Fixed, IsReady: true })
            .SelectMany(d => Chercher(d.RootDirectory.FullName, PerimetrePersonnel.DuPc(d.RootDirectory.FullName), profil, avance, jeton)).ToList();
    }

    internal static IReadOnlyList<Projet> Chercher(string racine, PerimetrePersonnel perimetre, string profil, IProgress<int>? avance, CancellationToken jeton)
    {
        var trouves = new List<Chantier>();
        int vus = 0;
        Visiter(new DirectoryInfo(racine), null, 0);
        var gardes = trouves.Where(c => c.EstArbre || c.Refaits.Count > 0).ToList();
        // Un disque rapide y gagne ; au-delà de quatre, un disque à plateaux ne ferait que chercher.
        Parallel.ForEach(gardes.SelectMany(c => Enumerable.Range(0, c.Refaits.Count).Select(i => (c, i))),
            new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = jeton }, x => x.c.Refaits[x.i] = Mesurer(x.c.Refaits[x.i], jeton));
        return gardes.Select(c => new Projet(c.Dossier, c.AGit, c.EstArbre, c.Travail, c.Autre, c.Refaits.OrderByDescending(r => r.Taille).ToArray())).ToList();

        void Visiter(DirectoryInfo dossier, Chantier? chantier, int profondeur)
        {
            jeton.ThrowIfCancellationRequested();
            FileSystemInfo[] contenu;
            try { contenu = dossier.GetFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true }); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
            if (++vus % 200 == 0)
                avance?.Report(vus);
            var fichiers = contenu.OfType<FileInfo>().ToList();
            var noms = fichiers.Select(f => f.Name).ToList();
            var dossiers = contenu.OfType<DirectoryInfo>().ToList();
            bool depot = noms.Contains(".git", StringComparer.OrdinalIgnoreCase) || dossiers.Any(d => d.Name.Equals(".git", StringComparison.OrdinalIgnoreCase));
            if (depot)
                trouves.Add(chantier = new(dossier.FullName, true, LecteurGit.EstUnArbre(dossier.FullName)));
            var descendre = new List<DirectoryInfo>();
            foreach (var d in dossiers)
            {
                if (perimetre.EcarteRacine(d.FullName) || Exclusions.Contient(d.FullName))
                    continue;
                if (Reconnaitre(d.Name, noms, chantier?.AGit == true, f => File.Exists(Path.Combine(d.FullName, f))) is { } genre)
                {
                    if (chantier is null)
                        trouves.Add(chantier = new(dossier.FullName, false, false));
                    chantier.Refaits.Add(new(d.FullName, genre));
                    chantier.Noter(d.LastWriteTime);
                }
                // Dans le profil, « .vscode » ou « .cargo » sont les affaires d'un outil : ses modules ne sont pas les tiens.
                else if (!perimetre.Ecarte(d) && !(d.Name.StartsWith('.') && Chemins.Egaux(dossier.FullName, profil)))
                    descendre.Add(d);
            }
            if (chantier is not null)
                foreach (var f in fichiers)
                {
                    chantier.Autre += f.Length;
                    chantier.Noter(f.LastWriteTime);
                }
            if (profondeur < Profondeur)
                foreach (var d in descendre)
                    Visiter(d, chantier, profondeur + 1);
        }
    }

    internal static DossierRefait Mesurer(DossierRefait dossier, CancellationToken jeton)
    {
        long taille = 0;
        string? donnees = null;
        // Un module téléchargé peut livrer un exemple de base ou une clé d'essai : cela revient avec lui.
        bool regarder = dossier.Genre is not (GenreRefait.Node or GenreRefait.Python);
        foreach (var f in ExplorateurFichiers.Fichiers(new DirectoryInfo(dossier.Chemin), "*", recursif: true, jeton))
        {
            taille += f.Length;
            if (regarder && donnees is null && Donnees.Contains(f.Extension))
                donnees = f.Name;
        }
        return dossier with { Taille = taille, Donnees = donnees, Partage = dossier.Genre == GenreRefait.Node && Directory.Exists(Path.Combine(dossier.Chemin, ".pnpm")) };
    }

    /// <summary>En dessous, un projet n'encombre pas : cent lignes de quelques Ko cacheraient celle qui compte.</summary>
    public const long Minimum = 5 << 20;

    /// <summary>Les projets que l'on n'a pas touchés depuis ce délai, avec quelque chose à rendre ; les plus gros d'abord.</summary>
    public static IReadOnlyList<Projet> Dormants(IEnumerable<Projet> projets, DateTime maintenant, int mois) =>
        projets.Where(p => p.Taille >= Minimum && p.Travail < maintenant.AddMonths(-mois)).OrderByDescending(p => p.Taille).ToList();

    /// <summary>Complète avec ce que git en dit : l'état du projet, et les dossiers qu'il suit, qui ne se refont donc pas.</summary>
    public static async Task<Projet> InterrogerAsync(Projet projet, CancellationToken jeton)
    {
        if (!projet.AGit)
            return projet;
        var suivis = new List<DossierRefait>();
        foreach (var r in projet.Refaits)
            suivis.Add(await LecteurGit.SuitAsync(projet.Dossier, r.Chemin, jeton) == true ? r with { Donnees = r.Donnees ?? "des fichiers suivis par git" } : r);
        return projet with { Refaits = suivis, Git = await LecteurGit.LireAsync(projet.Dossier, jeton) };
    }

    private sealed class Chantier(string dossier, bool aGit, bool estArbre)
    {
        public string Dossier => dossier;
        public bool AGit => aGit;
        public bool EstArbre => estArbre;
        public DateTime Travail { get; private set; }
        public long Autre { get; set; }
        public List<DossierRefait> Refaits { get; } = [];

        public void Noter(DateTime date) => Travail = date > Travail ? date : Travail;
    }
}
