using System.Globalization;
using System.Text.Json;
using Microsoft.Win32;
using Hygie.Coeur.Registre;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Optimisation;

/// <summary>
/// Une valeur de registre d'un réglage. <paramref name="Origine"/> : ce que Windows fait quand la valeur
/// est absente, pour savoir si le réglage est déjà en place sans elle. <paramref name="Accepte"/> :
/// autres valeurs qui conviennent aussi.
/// </summary>
public sealed record ValeurReglage(bool Machine, string Cle, string Nom, object Voulue, object? Origine, Func<object, bool>? Accepte = null)
{
    public RegistryValueKind Genre => Voulue is string ? RegistryValueKind.String : RegistryValueKind.DWord;

    public bool Convient(object? actuelle)
    {
        var v = actuelle ?? Origine;
        return v is not null && (Equals(v, Voulue) || Accepte?.Invoke(v) == true);
    }
}

public sealed record Reglage(string Id, string Groupe, string Nom, string Description, IReadOnlyList<ValeurReglage> Valeurs,
    string Effet = "", bool ExigeAdmin = false)
{
    public bool NecessiteAdmin => ExigeAdmin || Valeurs.Any(v => v.Machine);
}

/// <summary>Valeur d'avant, telle qu'elle était ; <paramref name="Texte"/> nul si elle n'existait pas.</summary>
public sealed record ValeurAvant(bool Machine, string Cle, string Nom, string? Texte, bool EstNombre);

/// <summary>
/// Réglages de Windows, tous réversibles : avant d'en appliquer un, ses valeurs d'avant sont gardées
/// dans reglages.json ; l'annuler les remet telles quelles, absentes comprises. Un réglage déjà en
/// place avant Hygie, annulé, rend la main à Windows (valeurs retirées).
/// </summary>
public sealed class GestionnaireReglages(SourcesRegistre sources, string? fichier = null)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private readonly string _fichier = fichier ?? Path.Combine(Produit.Donnees, "reglages.json");

    public bool EstApplique(Reglage reglage) => reglage.Valeurs.All(v => v.Convient(Lire(v.Machine, v.Cle, v.Nom)));

    /// <summary>Vrai si Hygie a gardé l'état d'avant.</summary>
    public bool EstMemorise(Reglage reglage) => LireMemoire().ContainsKey(reglage.Id);

    public void Appliquer(Reglage reglage)
    {
        var memoire = LireMemoire();
        if (!memoire.ContainsKey(reglage.Id))
        {
            memoire[reglage.Id] = reglage.Valeurs.Select(v =>
            {
                var actuelle = Lire(v.Machine, v.Cle, v.Nom);
                return new ValeurAvant(v.Machine, v.Cle, v.Nom, actuelle is null ? null : Convert.ToString(actuelle, CultureInfo.InvariantCulture), actuelle is int);
            }).ToList();
            // Écrit avant de toucher au registre : une coupure entre les deux laisse un retour possible.
            EcrireMemoire(memoire);
        }
        foreach (var v in reglage.Valeurs.Where(v => !v.Convient(Lire(v.Machine, v.Cle, v.Nom))))
        {
            using var cle = Racine(v.Machine).CreateSubKey(v.Cle);
            Systeme.Suivi.Noter("réglage de Windows", $"{reglage.Id} : {v.Cle}\\{v.Nom} = {cle.GetValue(v.Nom) ?? "absente"} -> {v.Voulue}");
            cle.SetValue(v.Nom, v.Voulue, v.Genre);
        }
    }

    public void Annuler(Reglage reglage)
    {
        Systeme.Suivi.Noter("réglage de Windows", $"{reglage.Id} : retour à l'état d'avant");
        var memoire = LireMemoire();
        var avant = memoire.GetValueOrDefault(reglage.Id)
            ?? reglage.Valeurs.Select(v => new ValeurAvant(v.Machine, v.Cle, v.Nom, null, false)).ToList();
        // Le fichier est dans le profil : il ne peut faire écrire que là où ce réglage écrit, et seulement un nombre ou un texte.
        foreach (var v in avant.Where(v => reglage.Valeurs.Any(r => r.Machine == v.Machine && r.Cle == v.Cle && r.Nom == v.Nom)))
        {
            if (v.Texte is null || v.EstNombre && !int.TryParse(v.Texte, CultureInfo.InvariantCulture, out _))
            {
                using var cle = Racine(v.Machine).OpenSubKey(v.Cle, writable: true);
                cle?.DeleteValue(v.Nom, throwOnMissingValue: false);
                continue;
            }
            using var existante = Racine(v.Machine).CreateSubKey(v.Cle);
            if (v.EstNombre)
                existante.SetValue(v.Nom, int.Parse(v.Texte, CultureInfo.InvariantCulture), RegistryValueKind.DWord);
            else
                existante.SetValue(v.Nom, v.Texte, RegistryValueKind.String);
        }
        if (memoire.Remove(reglage.Id))
            EcrireMemoire(memoire);
    }

    private RegistryKey Racine(bool machine) => machine ? sources.Machine : sources.Utilisateur;

    private object? Lire(bool machine, string cle, string nom)
    {
        using var k = Racine(machine).OpenSubKey(cle);
        return k?.GetValue(nom);
    }

    /// <summary>Un fichier abîmé est mis de côté : annuler un réglage rend alors la main à Windows, au lieu de planter.</summary>
    private Dictionary<string, List<ValeurAvant>> LireMemoire()
    {
        if (!File.Exists(_fichier))
            return [];
        try { return JsonSerializer.Deserialize<Dictionary<string, List<ValeurAvant>>>(File.ReadAllText(_fichier)) ?? []; }
        catch (JsonException)
        {
            File.Move(_fichier, _fichier + ".abime", overwrite: true);
            return [];
        }
    }

    private void EcrireMemoire(Dictionary<string, List<ValeurAvant>> memoire)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_fichier)!);
        var temporaire = _fichier + ".tmp";
        Hygie.Coeur.Systeme.DossierDonnees.Ecrire(temporaire, JsonSerializer.Serialize(memoire, Options));
        File.Move(temporaire, _fichier, overwrite: true);
    }
}

/// <summary>
/// Réglages proposés. Chacun correspond à une option documentée de Windows ; aucun ne désactive un
/// service ni ne promet un gain qu'il n'a pas.
/// </summary>
public static class CatalogueReglages
{
    private const string Publicites = "Publicités et suggestions";
    private const string Donnees = "Données envoyées à Microsoft";
    private const string Effets = "Effets visuels";
    private const string Stockage = "Assistant de stockage";
    public const string Jeux = "Jeux";

    /// <summary>Ceux-là se trouvent dans la page Sécurité. Ils remettent une protection ou en ajoutent une ; aucun n'en retire.</summary>
    public const string Securite = "Sécurité";

    private const string Contenus = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
    private const string Avance = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private const string Assistant = @"Software\Microsoft\Windows\CurrentVersion\StorageSense\Parameters\StoragePolicy";
    private const string Enregistreur = @"Software\Microsoft\Windows\CurrentVersion\GameDVR";

    private const string Autorisations = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";

    private static ValeurReglage M(string cle, string nom, object voulue, object? origine = null, Func<object, bool>? accepte = null) => new(true, cle, nom, voulue, origine, accepte);

    private static ValeurReglage U(string cle, string nom, object voulue, object? origine = null) => new(false, cle, nom, voulue, origine);

    public static IReadOnlyList<Reglage> Tous { get; } =
    [
        new("pub-menu", Publicites, "Pas de suggestions dans le menu Démarrer",
            "Retire les applications et sites proposés dans la partie « Nos recommandations ». Tes fichiers récents restent.",
            [U(Avance, "Start_IrisRecommendations", 0, 1), U(Contenus, "SystemPaneSuggestionsEnabled", 0, 1), U(Contenus, "SubscribedContent-338388Enabled", 0, 1)]),
        new("pub-installations", Publicites, "Pas d'application installée toute seule",
            "Windows n'ajoute plus de lui-même des applications sponsorisées du Store.",
            [U(Contenus, "SilentInstalledAppsEnabled", 0, 1)]),
        new("pub-conseils", Publicites, "Pas de conseils ni de « terminer la configuration »",
            "Retire les astuces en notification et l'écran qui propose OneDrive ou Microsoft 365 après une mise à jour.",
            [U(Contenus, "SoftLandingEnabled", 0, 1), U(Contenus, "SubscribedContent-338389Enabled", 0, 1), U(Contenus, "SubscribedContent-310093Enabled", 0, 1),
             U(@"Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement", "ScoobeSystemSettingEnabled", 0, 1)]),
        new("pub-verrouillage", Publicites, "Pas d'anecdotes sur l'écran de verrouillage",
            "Garde l'image, retire les textes et les liens posés dessus.",
            [U(Contenus, "RotatingLockScreenOverlayEnabled", 0, 1), U(Contenus, "SubscribedContent-338387Enabled", 0, 1)]),
        new("pub-parametres", Publicites, "Pas de suggestions dans les Paramètres", "",
            [U(Contenus, "SubscribedContent-338393Enabled", 0, 1), U(Contenus, "SubscribedContent-353694Enabled", 0, 1), U(Contenus, "SubscribedContent-353696Enabled", 0, 1)]),
        new("pub-explorateur", Publicites, "Pas de publicité dans l'Explorateur",
            "Retire les annonces OneDrive et Microsoft 365. Les alertes de synchronisation de OneDrive passent par là aussi et disparaissent.",
            [U(Avance, "ShowSyncProviderNotifications", 0, 1)]),
        new("pub-recherche", Publicites, "Pas d'images du jour dans la recherche", "Retire les « temps forts » de la zone de recherche.",
            [U(@"Software\Microsoft\Windows\CurrentVersion\SearchSettings", "IsDynamicSearchBoxEnabled", 0, 1)]),
        new("pub-bing", Publicites, "Pas de résultats web dans la recherche du menu Démarrer",
            "La recherche ne porte plus que sur le PC ; ce qui est tapé n'est plus envoyé à Bing.",
            [U(@"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1, 0)], "Prend effet à la prochaine ouverture de session.", ExigeAdmin: true),
        new("pub-identifiant", Publicites, "Pas d'identifiant publicitaire", "Les applications ne peuvent plus relier ton activité à un même profil.",
            [U(@"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0, 1)]),

        new("tel-minimum", Donnees, "Données de diagnostic au minimum autorisé",
            "Niveau « requis », le plus bas qu'accepte Windows 11 Professionnel. Windows Update continue de marcher.",
            [new(true, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 1, 3, v => v is 0)]),
        new("tel-personnalisation", Donnees, "Pas d'expériences personnalisées", "Les données de diagnostic ne servent plus à choisir conseils et publicités.",
            [U(@"Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0, 1)]),
        new("tel-avis", Donnees, "Pas de demande d'avis", "Windows ne demande plus de noter ses fonctions.",
            [U(@"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0)]),

        new("fx-transparence", Effets, "Sans transparence", "Barre des tâches et menus opaques : un peu moins de travail pour la carte graphique, sensible sur un PC modeste.",
            [U(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 0, 1)]),
        new("fx-barre", Effets, "Sans animations de la barre des tâches", "", [U(Avance, "TaskbarAnimations", 0, 1)], "Prend effet à la prochaine ouverture de session."),
        new("fx-fenetres", Effets, "Sans animation des fenêtres réduites et agrandies", "Le PC ne va pas plus vite, il paraît plus vif.",
            [U(@"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0", "1")], "Prend effet à la prochaine ouverture de session."),

        new("stockage", Stockage, "Ménage mensuel par Windows",
            "Chaque mois, Windows vide les fichiers temporaires et ce qui dort depuis plus de 30 jours dans la Corbeille. Le dossier Téléchargements n'est jamais touché.",
            [U(Assistant, "01", 1, 0), U(Assistant, "2048", 30, 0), U(Assistant, "04", 1, 1), U(Assistant, "08", 1, 1), U(Assistant, "256", 30, 30), U(Assistant, "32", 0, 0)]),

        new("jeu-mode", Jeux, "Mode Jeu de Windows", "Windows donne la priorité au jeu et repousse l'installation des pilotes et les redémarrages.",
            [U(@"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1, 1)]),
        new("jeu-hags", Jeux, "Planification graphique accélérée par le matériel",
            "La carte gère elle-même sa file d'attente. Nécessaire à la génération d'images de certains jeux ; gain variable ailleurs, et quelques jeux y perdent en stabilité. Sans effet si la carte ou le pilote ne la gère pas.",
            [new(true, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2, null)], "Prend effet après un redémarrage."),
        new("jeu-enregistrement", Jeux, "Pas d'enregistrement vidéo par la Game Bar",
            "Coupe l'enregistrement en arrière-plan, qui coûte des images par seconde. La Game Bar ne filme plus du tout ; AMD ou NVIDIA le font encore par leur propre logiciel.",
            [U(Enregistreur, "HistoricalCaptureEnabled", 0, 0), U(Enregistreur, "AppCaptureEnabled", 0, 1), U(@"System\GameConfigStore", "GameDVR_Enabled", 0, 1)]),

        new("sec-autorisation", Securite, "Windows demande avant tout geste d'administrateur",
            "Le contrôle de compte, avec sa question posée sur un écran à part, qu'aucun programme ne peut cliquer à ta place.",
            [M(Autorisations, "EnableLUA", 1, 1), M(Autorisations, "PromptOnSecureDesktop", 1, 1), M(Autorisations, "ConsentPromptBehaviorAdmin", 5, 5, v => v is 1 or 2 or 3 or 4)],
            "S'il était entièrement coupé, il revient après un redémarrage."),
        new("sec-lsa", Securite, "Mots de passe de Windows hors de portée",
            "Le programme qui tient tes identifiants ouverts (LSA) refuse d'être lu par les autres, administrateurs compris : les lire est le premier geste d'un pirate entré sur un PC.",
            [M(@"SYSTEM\CurrentControlSet\Control\Lsa", "RunAsPPL", 2, null, v => v is 1)], "Prend effet après un redémarrage."),
        new("sec-wdigest", Securite, "Pas de mot de passe en clair en mémoire",
            "Un vieux mode de connexion (WDigest) garde le mot de passe lisible. Éteint dans Windows depuis longtemps, les outils de piratage le rallument.",
            [M(@"SYSTEM\CurrentControlSet\Control\SecurityProviders\WDigest", "UseLogonCredential", 0, 0)]),
        new("sec-pilotes", Securite, "Pilotes vulnérables refusés",
            "Windows refuse les pilotes connus pour leurs failles, que les rançongiciels installent pour éteindre l'antivirus. Un vieil utilitaire de carte mère peut cesser de marcher.",
            [M(@"SYSTEM\CurrentControlSet\Control\CI\Config", "VulnerableDriverBlocklistEnable", 1, 1)], "Prend effet après un redémarrage."),
        new("sec-processeur", Securite, "Protections du processeur (Spectre, Meltdown)",
            "Des « accélérateurs » les coupent pour gagner quelques images par seconde ; une page web peut alors tenter de lire la mémoire.",
            [M(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "FeatureSettingsOverride", 0, 0, v => v is int n && (n & 3) == 0)], "Prend effet après un redémarrage."),
        new("sec-installations", Securite, "Pas d'installation en administrateur sans le demander",
            "Un réglage d'entreprise (AlwaysInstallElevated) laisse n'importe quel fichier .msi s'installer avec tous les droits.",
            [M(@"SOFTWARE\Policies\Microsoft\Windows\Installer", "AlwaysInstallElevated", 0, 0)]),
        new("sec-smb1", Securite, "Pas de partage réseau à l'ancienne (SMB 1)",
            "La porte d'entrée de WannaCry en 2017. Seuls de très vieux disques réseau et copieurs en ont encore besoin.",
            [M(@"SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters", "SMB1", 0, 0)], "Prend effet après un redémarrage."),
        new("sec-bureau", Securite, "Bureau à distance : mot de passe avant tout écran",
            "Sans cela, l'écran de connexion de ce PC s'affiche chez n'importe qui, et ses failles avec lui.",
            [M(@"SYSTEM\CurrentControlSet\Control\Terminal Server\WinStations\RDP-Tcp", "UserAuthentication", 1, 1)]),
        new("sec-carte-mere", Securite, "La carte mère n'installe rien dans Windows",
            "Certaines cartes mères et certains portables font lancer par Windows, à chaque démarrage et avec tous les droits, un programme rangé dans leur BIOS (WPBT). Les pilotes n'en ont pas besoin ; un antivol de portable, si.",
            [M(@"SYSTEM\CurrentControlSet\Control\Session Manager", "DisableWpbtExecution", 1, 0)], "Prend effet au prochain démarrage."),
        new("sec-llmnr", Securite, "Ne pas demander les noms à tout le réseau",
            "Quand un nom est introuvable, Windows le demande à tous les appareils du réseau (LLMNR) : sur un Wi-Fi public, un inconnu répond et récolte de quoi deviner ton mot de passe. Chez toi, un vieil appareil peut ne plus se trouver par son nom.",
            [M(@"SOFTWARE\Policies\Microsoft\Windows NT\DNSClient", "EnableMulticast", 0, 1)], "Prend effet après un redémarrage."),
        new("sec-autorun", Securite, "Rien ne s'ouvre tout seul en branchant une clé",
            "Plus de lecture automatique, quel que soit l'appareil : la clé s'ouvre dans l'Explorateur quand tu le décides.",
            [M(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoDriveTypeAutoRun", 255, 145)], "Prend effet à la prochaine ouverture de session."),
        new("sec-macros", Securite, "Macros refusées dans les documents venus d'Internet",
            "Word, Excel et PowerPoint (2016 et suivants) n'exécutent plus les macros d'un fichier reçu ou téléchargé, sans proposer de passer outre. Tes propres macros marchent toujours.",
            [.. new[] { "word", "excel", "powerpoint" }.Select(a => U($@"Software\Policies\Microsoft\Office\16.0\{a}\Security", "blockcontentexecutionfrominternet", 1))], ExigeAdmin: true),
    ];
}
