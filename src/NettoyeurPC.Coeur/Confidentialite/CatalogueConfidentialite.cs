using Microsoft.Win32;
using NettoyeurPC.Coeur.Nettoyage;

namespace NettoyeurPC.Coeur.Confidentialite;

/// <summary>
/// Traces d'utilisation. Choix délibérés :
/// - les mots de passe enregistrés ne sont jamais proposés ;
/// - les données de formulaire des navigateurs Chromium non plus : elles sont dans le même fichier
///   (Web Data) que les adresses, les cartes et les moteurs de recherche, qu'on ne veut pas perdre ;
/// - l'historique de Firefox non plus : il partage places.sqlite avec les favoris ;
/// - les cookies sont décochés par défaut : les effacer déconnecte de tous les sites ;
/// - tout ce qui touche aux bases d'un navigateur exige qu'il soit fermé.
/// </summary>
public static class CatalogueConfidentialite
{
    private static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static readonly string Itinerant = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    private static readonly string[] FichiersHistorique =
    [
        "History", "History-journal", "Visited Links", "Top Sites", "Top Sites-journal",
        "Shortcuts", "Shortcuts-journal", "Network Action Predictor", "Network Action Predictor-journal",
    ];

    private static readonly string[] FichiersCookies = [@"Network\Cookies", @"Network\Cookies-journal", "Cookies", "Cookies-journal"];

    public static IReadOnlyList<ICategorieNettoyage> Toutes(RegistryKey? utilisateur = null)
    {
        utilisateur ??= Registry.CurrentUser;
        const string Explorer = @"Software\Microsoft\Windows\CurrentVersion\Explorer";
        var recent = Path.Combine(Itinerant, "Microsoft", "Windows", "Recent");

        var categories = new List<ICategorieNettoyage>
        {
            new CategorieDossiers("documents-recents", "Documents récents",
                "Raccourcis vers les derniers fichiers ouverts (Accès rapide, menu Démarrer). Les fichiers eux-mêmes ne sont pas touchés.",
                "Windows", () => [new(recent, "*.lnk", Recursif: false)]),
            new CategorieDossiers("listes-raccourcis", "Listes de raccourcis",
                "Fichiers récents affichés au clic droit sur les icônes de la barre des tâches.",
                "Windows", () => [new(Path.Combine(recent, "AutomaticDestinations")), new(Path.Combine(recent, "CustomDestinations"))]),
            new CategorieValeursRegistre("historique-executer", "Historique de la boîte Exécuter",
                "Commandes tapées dans Windows + R.", utilisateur, Explorer + @"\RunMRU"),
            new CategorieValeursRegistre("chemins-tapes", "Chemins tapés dans l'Explorateur",
                "Adresses saisies dans la barre de l'Explorateur.", utilisateur, Explorer + @"\TypedPaths"),
            new CategorieValeursRegistre("recherches-explorateur", "Recherches de l'Explorateur",
                "Termes cherchés dans l'Explorateur de fichiers.", utilisateur, Explorer + @"\WordWheelQuery"),
            new CategorieValeursRegistre("dialogues-ouvrir", "Fichiers récents des fenêtres Ouvrir et Enregistrer",
                "Dossiers et fichiers proposés par les boîtes de dialogue des programmes.", utilisateur,
                Explorer + @"\ComDlg32", sousCles: true, cocheeParDefaut: false),
        };

        foreach (var (id, nom, dossier, processus) in Navigateurs())
        {
            categories.Add(new CategorieDossiers($"{id}-historique", $"{nom} - historique",
                "Pages visitées, téléchargements listés, suggestions de la barre d'adresse. Navigateur fermé obligatoire.",
                "Navigateurs", () => FichiersDeProfils(dossier, FichiersHistorique), processusBloquants: [processus], exigeFermeture: true));
            categories.Add(new CategorieDossiers($"{id}-cookies", $"{nom} - cookies",
                "Te déconnecte de tous les sites. Navigateur fermé obligatoire.",
                "Navigateurs", () => FichiersDeProfils(dossier, FichiersCookies), cocheeParDefaut: false,
                processusBloquants: [processus], exigeFermeture: true));
        }

        var firefox = Path.Combine(Itinerant, "Mozilla", "Firefox", "Profiles");
        categories.Add(new CategorieDossiers("firefox-cookies", "Mozilla Firefox - cookies",
            "Te déconnecte de tous les sites. Navigateur fermé obligatoire.", "Navigateurs",
            () => FichiersDeProfilsFirefox(firefox, ["cookies.sqlite", "cookies.sqlite-wal", "cookies.sqlite-shm"]),
            cocheeParDefaut: false, processusBloquants: ["firefox"], exigeFermeture: true));
        categories.Add(new CategorieDossiers("firefox-formulaires", "Mozilla Firefox - données de formulaire",
            "Saisies mémorisées des champs de formulaire. Navigateur fermé obligatoire.", "Navigateurs",
            () => FichiersDeProfilsFirefox(firefox, ["formhistory.sqlite", "formhistory.sqlite-wal", "formhistory.sqlite-shm"]),
            processusBloquants: ["firefox"], exigeFermeture: true));
        return categories;
    }

    private static IEnumerable<(string Id, string Nom, string Dossier, string Processus)> Navigateurs() =>
    [
        ("chrome", "Google Chrome", Path.Combine(Local, "Google", "Chrome", "User Data"), "chrome"),
        ("edge", "Microsoft Edge", Path.Combine(Local, "Microsoft", "Edge", "User Data"), "msedge"),
        ("brave", "Brave", Path.Combine(Local, "BraveSoftware", "Brave-Browser", "User Data"), "brave"),
        ("vivaldi", "Vivaldi", Path.Combine(Local, "Vivaldi", "User Data"), "vivaldi"),
        ("opera", "Opera", Path.Combine(Itinerant, "Opera Software", "Opera Stable"), "opera"),
        ("opera-gx", "Opera GX", Path.Combine(Itinerant, "Opera Software", "Opera GX Stable"), "opera"),
    ];

    /// <summary>Fichiers donnés de chaque profil Chromium (un profil a un fichier Preferences).</summary>
    internal static IEnumerable<CibleDossier> FichiersDeProfils(string dossierDonnees, IEnumerable<string> fichiers)
    {
        if (!Directory.Exists(dossierDonnees))
            return [];
        var profils = new List<string> { dossierDonnees };
        try { profils.AddRange(Directory.GetDirectories(dossierDonnees)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return profils
            .Where(p => File.Exists(Path.Combine(p, "Preferences")))
            .SelectMany(p => fichiers.Select(f =>
                new CibleDossier(Path.GetDirectoryName(Path.Combine(p, f))!, Path.GetFileName(f), Recursif: false)))
            .ToList();
    }

    private static IEnumerable<CibleDossier> FichiersDeProfilsFirefox(string dossierProfils, IEnumerable<string> fichiers)
    {
        if (!Directory.Exists(dossierProfils))
            return [];
        try
        {
            return Directory.GetDirectories(dossierProfils)
                .SelectMany(p => fichiers.Select(f => new CibleDossier(p, f, Recursif: false)))
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
