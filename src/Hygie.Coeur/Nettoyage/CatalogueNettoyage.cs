namespace Hygie.Coeur.Nettoyage;

/// <summary>
/// Liste des catégories proposées. Volontairement absents, parce qu'ils nuisent ou ne servent à
/// rien sur Windows 11 : le dossier Prefetch (Windows s'en sert pour lancer les programmes plus
/// vite) et le cache des polices. Le registre a sa propre page (NettoyageRegistre).
/// </summary>
public static class CatalogueNettoyage
{
    private static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static readonly string Itinerant = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    private static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private static readonly string Commun = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

    private static readonly TimeSpan UnJour = TimeSpan.FromDays(1);

    public static IReadOnlyList<ICategorieNettoyage> Toutes() =>
    [
        // --- Windows ---
        new CategorieDossiers("temp-utilisateur", "Fichiers temporaires de l'utilisateur",
            "Dossier %TEMP%. Les fichiers de moins de 24 heures sont gardés (installations en cours).",
            "Windows", () => Temporaires(Path.GetTempPath())),

        new CategorieDossiers("temp-windows", "Fichiers temporaires de Windows",
            "Dossier Windows\\Temp. Les fichiers de moins de 24 heures sont gardés.",
            "Windows", () => [new(Path.Combine(Windows, "Temp"), AgeMinimal: UnJour)],
            necessiteAdmin: true),

        new CategorieDossiers("windows-update", "Téléchargements de Windows Update",
            "Mises à jour déjà installées, que Windows retéléchargera s'il en a besoin. Fichiers de moins de 3 jours gardés.",
            "Windows", () => [new(Path.Combine(Windows, "SoftwareDistribution", "Download"), AgeMinimal: TimeSpan.FromDays(3))],
            necessiteAdmin: true),

        new CategorieDossiers("optimisation-distribution", "Cache d'optimisation de la distribution",
            "Morceaux de mises à jour partagés avec les autres PC du réseau.",
            "Windows", () => [new(Path.Combine(Windows, "ServiceProfiles", "NetworkService", "AppData", "Local",
                "Microsoft", "Windows", "DeliveryOptimization", "Cache"))],
            necessiteAdmin: true),

        new CategorieDossiers("installateurs-pilotes", "Fichiers d'installation des pilotes",
            "Dossiers C:\\AMD et C:\\NVIDIA, où les installateurs d'AMD et de NVIDIA décompressent leurs fichiers : les pilotes installés n'en ont plus besoin. "
            + "Fichiers de moins de 3 jours gardés (installation en cours).",
            "Windows", () =>
            [
                new(Path.Combine(Path.GetPathRoot(Windows) ?? @"C:\", "AMD"), AgeMinimal: TimeSpan.FromDays(3)),
                new(Path.Combine(Path.GetPathRoot(Windows) ?? @"C:\", "NVIDIA"), AgeMinimal: TimeSpan.FromDays(3)),
            ],
            cocheeParDefaut: false, necessiteAdmin: true),

        new CategorieDossiers("rapports-erreurs", "Rapports d'erreurs Windows",
            "Rapports de plantage déjà envoyés ou en attente d'envoi à Microsoft.",
            "Windows", () =>
            [
                new(Path.Combine(Local, "Microsoft", "Windows", "WER", "ReportArchive")),
                new(Path.Combine(Local, "Microsoft", "Windows", "WER", "ReportQueue")),
                new(Path.Combine(Commun, "Microsoft", "Windows", "WER", "ReportArchive")),
                new(Path.Combine(Commun, "Microsoft", "Windows", "WER", "ReportQueue")),
            ]),

        new CategorieDossiers("vidages-applications", "Vidages de plantage des applications",
            "Images mémoire laissées par les programmes qui ont planté (CrashDumps).",
            "Windows", () => [new(Path.Combine(Local, "CrashDumps"))]),

        new CategorieDossiers("vidages-systeme", "Vidages mémoire du système",
            "MEMORY.DMP et minidumps des écrans bleus. Utiles seulement pour diagnostiquer un plantage récent.",
            "Windows", () =>
            [
                new(Path.Combine(Windows, "Minidump")),
                new(Windows, "MEMORY.DMP", Recursif: false),
            ],
            necessiteAdmin: true),

        new CategorieDossiers("journaux-windows", "Journaux de Windows",
            "Fichiers .log de plus de 7 jours dans Windows\\Logs.",
            "Windows", () => [new(Path.Combine(Windows, "Logs"), "*.log", AgeMinimal: TimeSpan.FromDays(7))],
            cocheeParDefaut: false, necessiteAdmin: true),

        new CategorieDossiers("miniatures", "Cache des miniatures et des icônes",
            "Aperçus d'images de l'Explorateur, recréés à la demande. Utile si des miniatures s'affichent mal.",
            "Windows", () =>
            [
                new(Path.Combine(Local, "Microsoft", "Windows", "Explorer"), "thumbcache_*.db", Recursif: false),
                new(Path.Combine(Local, "Microsoft", "Windows", "Explorer"), "iconcache_*.db", Recursif: false),
            ],
            cocheeParDefaut: false, processusBloquants: ["explorer"]),

        new CategorieCorbeille(),

        // --- Navigateurs : caches seulement. Historique, cookies et mots de passe relèvent du module Confidentialité. ---
        Chromium("chrome", "Google Chrome", Path.Combine(Local, "Google", "Chrome", "User Data"), "chrome"),
        Chromium("edge", "Microsoft Edge", Path.Combine(Local, "Microsoft", "Edge", "User Data"), "msedge"),
        Chromium("brave", "Brave", Path.Combine(Local, "BraveSoftware", "Brave-Browser", "User Data"), "brave"),
        Chromium("vivaldi", "Vivaldi", Path.Combine(Local, "Vivaldi", "User Data"), "vivaldi"),
        Chromium("opera", "Opera", Path.Combine(Itinerant, "Opera Software", "Opera Stable"), "opera"),
        Chromium("opera-gx", "Opera GX", Path.Combine(Itinerant, "Opera Software", "Opera GX Stable"), "opera"),
        new CategorieDossiers("firefox", "Mozilla Firefox - cache",
            "Pages et images mises en cache. Ni l'historique, ni les cookies, ni les mots de passe.",
            "Navigateurs", () => SousDossiersDeProfils(Path.Combine(Local, "Mozilla", "Firefox", "Profiles"), ["cache2", "startupCache"]),
            processusBloquants: ["firefox"]),

        // --- Applications ---
        Application("discord", "Discord", Path.Combine(Itinerant, "discord"), ["Cache", "Code Cache", "GPUCache"], "Discord"),
        Application("vscode", "Visual Studio Code", Path.Combine(Itinerant, "Code"), ["Cache", "CachedData", "Code Cache", "GPUCache"], "Code"),
        Application("spotify", "Spotify", Path.Combine(Local, "Spotify"), ["Data"], "Spotify"),
        // Son dossier « htmlcache » est un profil entier de navigateur : cookies et connexions compris, qui restent.
        new CategorieDossiers("steam", "Steam (pages web)", "Fichiers de cache, recréés au prochain lancement. La connexion est gardée.", "Applications",
            () => CachesChromium(Path.Combine(Local, "Steam", "htmlcache")), processusBloquants: ["steam", "steamwebhelper"]),
        new CategorieDossiers("epic", "Epic Games (pages web)", "Fichiers de cache, recréés au prochain lancement. La connexion est gardée.", "Applications",
            () => SousCachesWeb(Path.Combine(Local, "EpicGamesLauncher", "Saved"), "webcache*"), processusBloquants: ["EpicGamesLauncher", "EpicWebHelper"]),
        Application("ea", "EA app (pages web)", Path.Combine(Local, "Electronic Arts", "EA Desktop", "CEF", "BrowserCache", "EADesktop"), CachesWeb, "EADesktop", "EACefSubProcess"),
        Application("ubisoft", "Ubisoft Connect (pages web)", Path.Combine(DossierUbisoft(), "cache", "http2"), CachesWeb, "upc", "UbisoftConnect", "UplayWebCore"),

        // --- Développement : décochés, car chaque paquet est ensuite à retélécharger. Les paquets NuGet dépliés
        // (.nuget\packages) et les programmes de winget ne sont pas des caches : ils servent sur place. ---
        Paquets("npm", "npm - paquets téléchargés", "npm", Path.Combine(Local, "npm-cache", "_cacache"), Path.Combine(Local, "npm-cache", "_logs")),
        Paquets("pip", "pip - paquets téléchargés", "pip", Path.Combine(Local, "pip", "Cache")),
        Paquets("nuget", "NuGet - réponses du serveur", "NuGet", Path.Combine(Local, "NuGet", "v3-cache"), Path.Combine(Local, "NuGet", "plugins-cache")),

        // --- Pilotes graphiques : décochés, car les jeux recompilent ensuite leurs shaders (saccades passagères). ---
        new CategorieDossiers("shaders-directx", "Cache de shaders DirectX",
            "Shaders compilés par Windows. Les jeux les recompilent au prochain lancement.",
            "Pilotes graphiques", () => [new(Path.Combine(Local, "D3DSCache"))], cocheeParDefaut: false),
        new CategorieDossiers("shaders-amd", "Cache de shaders AMD",
            "Shaders compilés par le pilote Radeon (DirectX, Vulkan, OpenGL).",
            "Pilotes graphiques", () => new[] { "DxCache", "DxcCache", "VkCache", "GLCache" }
                .Select(d => new CibleDossier(Path.Combine(Local, "AMD", d))), cocheeParDefaut: false),
        new CategorieDossiers("shaders-nvidia", "Cache de shaders NVIDIA",
            "Shaders compilés par le pilote GeForce.",
            "Pilotes graphiques", () =>
            [
                new(Path.Combine(Local, "NVIDIA", "DXCache")),
                new(Path.Combine(Local, "NVIDIA", "GLCache")),
                new(Path.Combine(Local, "NVIDIA Corporation", "NV_Cache")),
            ], cocheeParDefaut: false),
    ];

    /// <summary>
    /// Rien si %TEMP% vise une racine de lecteur, Windows ou un dossier personnel : sans variable TEMP,
    /// Windows rend le profil ou son propre dossier, et certains la pointent vers un disque entier.
    /// </summary>
    internal static IEnumerable<CibleDossier> Temporaires(string dossier) =>
        Systeme.Chemins.EmporteUnProtege(dossier) ? [] : [new(dossier, AgeMinimal: UnJour)];

    private static CategorieDossiers Chromium(string id, string nom, string dossierDonnees, string processus) =>
        new(id, $"{nom} - cache",
            "Pages, scripts et shaders mis en cache, tous profils. Ni l'historique, ni les cookies, ni les mots de passe.",
            "Navigateurs", () => CachesChromium(dossierDonnees), processusBloquants: [processus]);

    private static CategorieDossiers Application(string id, string nom, string dossier, string[] caches, params string[] processus) =>
        new(id, nom, "Fichiers de cache, recréés au prochain lancement.", "Applications",
            () => caches.Select(c => new CibleDossier(Path.Combine(dossier, c))), processusBloquants: processus);

    private static CategorieDossiers Paquets(string id, string nom, string outil, params string[] dossiers) =>
        new(id, nom, $"Copies gardées par {outil}, qui les retélécharge au besoin. Celles de moins de 24 heures restent.", "Développement",
            () => dossiers.Select(d => new CibleDossier(d, AgeMinimal: UnJour)), cocheeParDefaut: false);

    /// <summary>Dossiers jetables d'un navigateur embarqué ; cookies et stockage local restent, sinon il faudrait se reconnecter.</summary>
    private static readonly string[] CachesWeb = ["Cache", "Code Cache", "GPUCache", "DawnCache"];

    /// <summary>Le lanceur d'Epic change le nom de son dossier de cache (webcache_4430) à chaque version du navigateur.</summary>
    internal static IEnumerable<CibleDossier> SousCachesWeb(string parent, string motif) =>
        Directory.Exists(parent)
            ? Directory.EnumerateDirectories(parent, motif).SelectMany(d => CachesWeb.Select(c => new CibleDossier(Path.Combine(d, c))))
            : [];

    private static string DossierUbisoft()
    {
        using var cle = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Ubisoft\Launcher");
        return cle?.GetValue("InstallDir") as string is { Length: > 0 } dossier
            ? dossier
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Ubisoft", "Ubisoft Game Launcher");
    }

    /// <summary>
    /// Caches d'un navigateur Chromium. Un profil se reconnaît à son fichier Preferences
    /// (Default, Profile 1…) ; Opera range son profil unique directement à la racine.
    /// </summary>
    internal static IEnumerable<CibleDossier> CachesChromium(string dossierDonnees)
    {
        if (!Directory.Exists(dossierDonnees))
            return [];

        string[] globaux = ["ShaderCache", "GrShaderCache", "GraphiteDawnCache"];
        string[] parProfil = ["Cache", "Code Cache", "GPUCache", "DawnGraphiteCache", "DawnWebGPUCache"];

        var profils = new List<string> { dossierDonnees };
        try { profils.AddRange(Directory.GetDirectories(dossierDonnees)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }

        return globaux.Select(g => new CibleDossier(Path.Combine(dossierDonnees, g)))
            .Concat(profils
                .Where(p => File.Exists(Path.Combine(p, "Preferences")))
                .SelectMany(p => parProfil.Select(c => new CibleDossier(Path.Combine(p, c)))));
    }

    internal static IEnumerable<CibleDossier> SousDossiersDeProfils(string dossierProfils, string[] sousDossiers)
    {
        if (!Directory.Exists(dossierProfils))
            return [];
        try
        {
            return Directory.GetDirectories(dossierProfils)
                .SelectMany(p => sousDossiers.Select(s => new CibleDossier(Path.Combine(p, s))))
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
