using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Hygie.Coeur.Demarrage;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Registre;
using Hygie.Coeur.Surveillance;

namespace Hygie.Coeur.Supervision;

/// <summary>
/// Ce que Windows déclare de lui-même, sous forme d'états comparables : une clé stable, une valeur qui change quand
/// la chose change. Lecture seule, sans droits d'administrateur.
/// </summary>
internal static partial class Releves
{
    private const string DuStore = " (Microsoft Store)";
    internal const string Separateur = " | ";

    private static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static readonly string Itinerant = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    private static RegistryKey Machine() => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);

    /// <summary>Nul aussi quand Windows réserve la clé : les autres restent bonnes à lire.</summary>
    private static RegistryKey? Ouvrir(RegistryKey parent, string nom)
    {
        try { return parent.OpenSubKey(nom); }
        catch (System.Security.SecurityException) { return null; }
    }

    private static string Texte(RegistryKey racine, string cle, string nom)
    {
        using var k = racine.OpenSubKey(cle);
        return k?.GetValue(nom) switch
        {
            null => "",
            string[] liste => string.Join(", ", liste),
            var v => Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "",
        };
    }

    /// <summary>Retire numéros de version et identifiants uniques : « Outil 1.2.3 » mis à jour en « Outil 1.2.4 » reste le même outil.</summary>
    internal static string SansVersion(string texte) => Version().Replace(texte, "").Trim(' ', '-');

    [GeneratedRegex(@"\d+(\.\d+)+|\{?[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}\}?|S-1-5-21(-\d+)+", RegexOptions.IgnoreCase)]
    private static partial Regex Version();

    internal static bool AVersionPres(string avant, string apres) => SansVersion(avant).Equals(SansVersion(apres), StringComparison.OrdinalIgnoreCase);

    // --- Programmes et démarrage ---

    public static Dictionary<string, string> Demarrage() => new GestionnaireDemarrage(SourcesDemarrage.Systeme()).Lister()
        .GroupBy(e => $"{e.Origine}{Separateur}{SansVersion(e.Nom)}")
        .ToDictionary(g => g.Key, g => $"{(g.First().EstActif ? "activé" : "désactivé")}{Separateur}{g.First().Commande}");

    /// <summary>Toutes les tâches, pas seulement celles du démarrage. Celles de Windows, trop remuantes, sont laissées.</summary>
    public static Dictionary<string, string> Taches() => TachesPlanifiees.Actions()
        .GroupBy(t => SansVersion(t.Key), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Value);

    public static Dictionary<string, string> Programmes()
    {
        var liste = new InventaireProgrammes(SourcesProgrammes.Systeme()).Lister()
            .GroupBy(p => p.Nom, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Version ?? "");
        // Applications du Store : Nom_version_architecture_ressource_éditeur. Les bibliothèques communes ne disent rien à personne.
        using var paquets = Registry.CurrentUser.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages");
        foreach (var paquet in paquets?.GetSubKeyNames() ?? [])
        {
            var champs = paquet.Split('_');
            if (champs.Length == 5 && champs[3].Length == 0 && !Bibliotheque().IsMatch(champs[0]))
                liste[$"{champs[0]}{DuStore}"] = "";  // ses mises à jour sont déjà dans le journal de Windows Update
        }
        return liste;
    }

    [GeneratedRegex(@"VCLibs|NET\.Native|UI\.Xaml|WindowsAppRuntime|WinAppRuntime|LanguageExperience|DirectXRuntime|Services\.Store\.Engagement|\.CBS|Handwriting|\.\d+$", RegexOptions.IgnoreCase)]
    private static partial Regex Bibliotheque();

    /// <summary>Services et pilotes. Les services « par utilisateur » portent un suffixe tiré au sort à chaque session : ignorés.</summary>
    public static Dictionary<string, string> Services()
    {
        var liste = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var machine = Machine();
        using var racine = machine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
        foreach (var nom in racine?.GetSubKeyNames() ?? [])
        {
            if (ParUtilisateur().IsMatch(nom))
                continue;
            using var cle = Ouvrir(racine!, nom);
            if (cle?.GetValue("ImagePath") is string image && cle.GetValue("Type") is int type)
                liste[nom] = $"{((type & 0x0F) != 0 ? "pilote" : "service")}{Separateur}{image}";
        }
        return liste;
    }

    [GeneratedRegex("_[0-9a-f]{4,}$")]
    private static partial Regex ParUtilisateur();

    /// <summary>Endroits d'où un programme peut s'imposer partout sans paraître au démarrage.</summary>
    public static Dictionary<string, string> Accroches()
    {
        const string Winlogon = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon";
        using var machine = Machine();
        var liste = new Dictionary<string, string>
        {
            ["Coquille de Windows (Shell)"] = Texte(machine, Winlogon, "Shell"),
            ["Ouverture de session (Userinit)"] = Texte(machine, Winlogon, "Userinit"),
            ["Coquille de ce compte"] = Texte(Registry.CurrentUser, Winlogon, "Shell"),
            ["Bibliothèques chargées partout (AppInit_DLLs)"] = Texte(machine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Windows", "AppInit_DLLs"),
            ["Modules d'authentification (LSA)"] = Texte(machine, @"SYSTEM\CurrentControlSet\Control\Lsa", "Security Packages"),
        };
        foreach (var dossier in (Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.Machine) ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            liste[$"PATH de la machine : {dossier.TrimEnd('\\')}"] = "présent";
        foreach (var dossier in (Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User) ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            liste[$"PATH de ce compte : {dossier.TrimEnd('\\')}"] = "présent";
        using var options = machine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options");
        foreach (var nom in options?.GetSubKeyNames() ?? [])
        {
            using var cle = Ouvrir(options!, nom);
            if (cle?.GetValue("Debugger") is string detour)
                liste[$"Lancement détourné de {nom}"] = detour;
        }
        return liste;
    }

    internal static string ProfilsFirefox => Path.Combine(Itinerant, "Mozilla", "Firefox", "Profiles");

    internal static IEnumerable<(string Navigateur, string Profils)> Chromium() =>
    [
        ("Chrome", Path.Combine(Local, "Google", "Chrome", "User Data")),
        ("Edge", Path.Combine(Local, "Microsoft", "Edge", "User Data")),
        ("Brave", Path.Combine(Local, "BraveSoftware", "Brave-Browser", "User Data")),
        ("Vivaldi", Path.Combine(Local, "Vivaldi", "User Data")),
        ("Thorium", Path.Combine(Local, "Thorium", "User Data")),
        ("Opera", Path.Combine(Itinerant, "Opera Software")),
    ];

    /// <summary>Extensions installées dans chaque navigateur : leur nom, jamais ce qu'elles font ni les sites visités.</summary>
    public static Dictionary<string, string> Extensions()
    {
        var liste = new Dictionary<string, string>();
        foreach (var (navigateur, racine) in Chromium().Where(c => Directory.Exists(c.Profils)))
            foreach (var profil in Directory.GetDirectories(racine))
            {
                var dossier = Path.Combine(profil, "Extensions");
                if (!Directory.Exists(dossier))
                    continue;
                foreach (var extension in Directory.GetDirectories(dossier).Where(d => Path.GetFileName(d).Length == 32))
                    if (Directory.GetDirectories(extension).Order().LastOrDefault() is { } version)
                        liste[$"{navigateur}{Separateur}{Path.GetFileName(profil)}{Separateur}{Path.GetFileName(extension)}"] = NomExtension(version) ?? Path.GetFileName(extension);
            }
        var firefox = ProfilsFirefox;
        foreach (var profil in Directory.Exists(firefox) ? Directory.GetDirectories(firefox) : [])
        {
            var fichier = Path.Combine(profil, "extensions.json");
            if (!File.Exists(fichier))
                continue;
            using var json = JsonDocument.Parse(Partage(fichier));
            foreach (var a in json.RootElement.GetProperty("addons").EnumerateArray())
                if (a.TryGetProperty("location", out var lieu) && lieu.GetString() == "app-profile" && a.TryGetProperty("id", out var id))
                    liste[$"Firefox{Separateur}{Path.GetFileName(profil)}{Separateur}{id.GetString()}"] =
                        a.TryGetProperty("defaultLocale", out var langue) && langue.TryGetProperty("name", out var nom) ? nom.GetString() ?? "" : "";
        }
        return liste;
    }

    /// <param name="preferee">Langue à essayer d'abord. Le veilleur ne la demande pas : un nom qui change de langue passerait pour une extension renommée.</param>
    internal static string? NomExtension(string dossier, string? preferee = null)
    {
        try
        {
            using var manifeste = JsonDocument.Parse(Partage(Path.Combine(dossier, "manifest.json")), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var nom = manifeste.RootElement.GetProperty("name").GetString();
            if (nom?.StartsWith("__MSG_", StringComparison.Ordinal) != true)
                return nom;
            var cle = nom[6..^2];
            var langue = manifeste.RootElement.TryGetProperty("default_locale", out var l) ? l.GetString()! : "en";
            if (preferee is not null && File.Exists(Path.Combine(dossier, "_locales", preferee, "messages.json")))
                langue = preferee;
            using var messages = JsonDocument.Parse(Partage(Path.Combine(dossier, "_locales", langue, "messages.json")), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            return messages.RootElement.EnumerateObject().FirstOrDefault(m => m.Name.Equals(cle, StringComparison.OrdinalIgnoreCase)) is { Value.ValueKind: JsonValueKind.Object } trouve
                ? trouve.Value.GetProperty("message").GetString() : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException) { return null; }
    }

    internal static string Partage(string fichier)
    {
        using var flux = new FileStream(fichier, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return new StreamReader(flux).ReadToEnd();
    }

    // --- Réglages de Windows ---

    public static Dictionary<string, string> Associations() => new[] { ("Navigateur", @"UrlAssociations\https"), ("Courrier", @"UrlAssociations\mailto"), ("Fichiers PDF", @"..\..\CurrentVersion\Explorer\FileExts\.pdf"),
        ("Images JPEG", @"..\..\CurrentVersion\Explorer\FileExts\.jpg"), ("Vidéos MP4", @"..\..\CurrentVersion\Explorer\FileExts\.mp4") }
        .Select(a => (a.Item1, Valeur: Choix(a.Item2))).Where(a => a.Valeur.Length > 0).ToDictionary(a => a.Item1, a => a.Valeur);

    private static string Choix(string chemin)
    {
        var racine = chemin.StartsWith("..", StringComparison.Ordinal)
            ? @"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\" + Path.GetExtension(chemin)
            : @"Software\Microsoft\Windows\Shell\Associations\" + chemin;
        var id = Texte(Registry.CurrentUser, racine + @"\UserChoice", "ProgId");
        if (id.Length == 0)
            return "";
        using var classes = Registry.ClassesRoot.OpenSubKey(id + @"\Application");
        return classes?.GetValue("ApplicationName") switch
        {
            // Une application du Store renvoie à une ressource de son paquet : « @{Microsoft.Windows.Photos_2026…} ».
            string nom when nom.StartsWith("@{", StringComparison.Ordinal) => nom[2..].Split('_')[0],
            string nom when !nom.StartsWith('@') => nom,
            _ => id,
        };
    }

    /// <summary>Réglages qu'Hygie a appliqués et que Windows a pu défaire, par exemple à une mise à jour.</summary>
    public static Dictionary<string, string> ReglagesAppliques()
    {
        var gestion = new GestionnaireReglages(SourcesRegistre.Systeme());
        return CatalogueReglages.Tous.Where(gestion.EstMemorise).ToDictionary(r => r.Nom, r => gestion.EstApplique(r) ? "en place" : "défait");
    }

    public static Dictionary<string, string> Versions()
    {
        const string Windows = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", Bios = @"HARDWARE\DESCRIPTION\System\BIOS";
        using var machine = Machine();
        var liste = new Dictionary<string, string>
        {
            ["Windows"] = $"{Texte(machine, Windows, "DisplayVersion")}, version {Texte(machine, Windows, "CurrentBuild")}.{Texte(machine, Windows, "UBR")}",
            ["BIOS"] = $"{Texte(machine, Bios, "BIOSVersion")} du {Texte(machine, Bios, "BIOSReleaseDate")}",
            ["Mémoire installée"] = Systeme.FormatTaille.Texte(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes),
        };
        // Cartes graphiques, réseau et son : les pilotes dont un changement se remarque.
        foreach (var classe in new[] { "{4d36e968-e325-11ce-bfc1-08002be10318}", "{4d36e972-e325-11ce-bfc1-08002be10318}", "{4d36e96c-e325-11ce-bfc1-08002be10318}" })
        {
            using var racine = machine.OpenSubKey($@"SYSTEM\CurrentControlSet\Control\Class\{classe}");
            foreach (var nom in racine?.GetSubKeyNames().Where(n => n.Length == 4 && n.All(char.IsAsciiDigit)) ?? [])
            {
                using var cle = Ouvrir(racine!, nom);
                // Microsoft fournit des dizaines de pilotes virtuels qui suivent la version de Windows.
                if (cle?.GetValue("DriverDesc") is string pilote && cle.GetValue("DriverVersion") is string version
                    && cle.GetValue("ProviderName") is string editeur && !editeur.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase))
                    liste[$"Pilote {pilote}"] = version;
            }
        }
        return liste;
    }

    public static Dictionary<string, string> ModeAlimentation()
    {
        var actif = Alimentation.Actif();
        return new() { ["Mode"] = Alimentation.Lister().FirstOrDefault(m => m.Id == actif)?.Nom ?? actif.ToString() };
    }

    public static Dictionary<string, string> Redemarrage() => new() { ["Redémarrage"] = Suggestions.Examen.RedemarrageAttendu() ? "attendu" : "non" };

    // --- Sécurité ---

    internal const string Actif = "actif", Coupe = "coupé";

    public static Dictionary<string, string> Securite()
    {
        using var machine = Machine();
        var liste = new Dictionary<string, string>
        {
            ["Contrôle de compte (UAC)"] = Texte(machine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA") == "0" ? Coupe : Actif,
            ["SmartScreen"] = Texte(machine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer", "SmartScreenEnabled").Equals("Off", StringComparison.OrdinalIgnoreCase) ? Coupe : Actif,
            ["Démarrage sécurisé (Secure Boot)"] = Texte(machine, @"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled") == "1" ? Actif : Coupe,
        };
        bool antivirus = false;
        var noms = new List<string>();
        using (var recherche = new ManagementObjectSearcher(@"root\SecurityCenter2", "SELECT displayName, productState FROM AntiVirusProduct"))
            foreach (ManagementObject produit in recherche.Get())
                using (produit)
                {
                    noms.Add(produit["displayName"] as string ?? "");
                    // Deuxième octet de l'état : 0x10 quand la protection en temps réel tourne.
                    antivirus |= (Convert.ToInt64(produit["productState"]) & 0xF000) == 0x1000;
                }
        if (noms.Count > 0)
            liste["Antivirus"] = antivirus ? Actif : Coupe;
        dynamic pareFeu = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2")!)!;
        foreach (var (profil, nom) in new[] { (1, "domaine"), (2, "réseau privé"), (4, "réseau public") })
            liste[$"Pare-feu, {nom}"] = (bool)pareFeu.FirewallEnabled[profil] ? Actif : Coupe;
        return liste;
    }

    /// <summary>Dit que la base a été prise : sans elle, l'absence de faille ne veut rien dire.</summary>
    internal const string BasePresente = "base de failles";

    /// <summary>Par logiciel touché : les failles que des attaquants utilisent, puis si l'une est grave.</summary>
    public static Dictionary<string, string> Failles()
    {
        var source = new Hygie.Coeur.Securite.BaseFailles();
        if (source.Etat() is null)
            return [];
        var liste = ParLogiciel(Hygie.Coeur.Securite.ExamenFailles.Examiner(source).Touches);
        liste[BasePresente] = "prise";
        return liste;
    }

    /// <summary>Deux copies d'un même logiciel, l'une par compte ou de deux versions, portent le même nom : une seule ligne, et le pire des deux.</summary>
    internal static Dictionary<string, string> ParLogiciel(IEnumerable<Hygie.Coeur.Securite.LogicielTouche> touches) => touches.GroupBy(t => t.Nom).ToDictionary(g => g.Key,
        g => $"{string.Join(' ', g.SelectMany(t => t.Failles).Where(f => f.Exploitee).Select(f => f.Id).Distinct().Order(StringComparer.Ordinal))}{Separateur}{(g.Any(t => t.Pire >= 7) ? "grave" : "")}");

    /// <summary>Autorités auxquelles ce PC fait confiance : une de plus peut lire les connexions chiffrées.</summary>
    public static Dictionary<string, string> Racines()
    {
        var liste = new Dictionary<string, string>();
        // Windows complète lui-même sa liste, à la demande, dans ce magasin-là.
        using var machine = Machine();
        using var automatiques = machine.OpenSubKey(@"SOFTWARE\Microsoft\SystemCertificates\AuthRoot\Certificates");
        var deWindows = (automatiques?.GetSubKeyNames() ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var lieu in new[] { StoreLocation.LocalMachine, StoreLocation.CurrentUser })
        {
            using var magasin = new X509Store(StoreName.Root, lieu);
            magasin.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
            foreach (var c in magasin.Certificates)
                using (c)
                    if (!deWindows.Contains(c.Thumbprint))
                        liste[c.Thumbprint] = c.GetNameInfo(X509NameType.SimpleName, false);
        }
        return liste;
    }

    public static Dictionary<string, string> Comptes()
    {
        var liste = new Dictionary<string, string>();
        using (var comptes = new ManagementObjectSearcher("SELECT Name, Disabled FROM Win32_UserAccount WHERE LocalAccount = TRUE"))
            foreach (ManagementObject c in comptes.Get())
                using (c)
                    liste[$"Compte {c["Name"]}"] = c["Disabled"] is true ? "désactivé" : "actif";
        using (var partages = new ManagementObjectSearcher("SELECT Name, Path FROM Win32_Share"))
            foreach (ManagementObject p in partages.Get())
                using (p)
                    liste[$"Partage réseau {p["Name"]}"] = p["Path"] as string ?? "";
        foreach (var membre in Administrateurs())
            liste[$"Administrateur {membre}"] = "présent";
        return liste;
    }

    private static List<string> Administrateurs()
    {
        // Le groupe change de nom avec la langue de Windows, pas d'identifiant.
        var groupe = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null).Translate(typeof(NTAccount)).Value.Split('\\')[^1];
        var membres = new List<string>();
        // Une liste vide annoncerait le départ de tous les administrateurs, puis leur arrivée au relevé suivant.
        if (NetLocalGroupGetMembers(null, groupe, 3, out var tampon, -1, out int lus, out _, IntPtr.Zero) is not 0 and var code)
            throw new System.ComponentModel.Win32Exception(code);
        try
        {
            for (int i = 0; i < lus; i++)
                if (Marshal.PtrToStringUni(Marshal.ReadIntPtr(tampon, i * IntPtr.Size)) is { } nom)
                    membres.Add(nom);
        }
        finally { _ = NetApiBufferFree(tampon); }
        return membres;
    }

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetLocalGroupGetMembers(string? serveur, string groupe, int niveau, out IntPtr tampon, int taille, out int lus, out int total, IntPtr reprise);

    [DllImport("netapi32.dll")]
    private static extern int NetApiBufferFree(IntPtr tampon);

    /// <summary>Verrouillée ou ouverte, pour la session où tourne l'application.</summary>
    public static Dictionary<string, string> Session()
    {
        const int EnDetail = 25, Verrouillee = 0;  // WTSSessionInfoEx, WTS_SESSIONSTATE_LOCK
        if (!WTSQuerySessionInformation(IntPtr.Zero, -1, EnDetail, out var tampon, out _))
            return [];
        try { return new() { ["Session"] = Marshal.ReadInt32(tampon, 16) == Verrouillee ? "verrouillée" : "ouverte" }; }
        finally { WTSFreeMemory(tampon); }
    }

    [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "WTSQuerySessionInformationW")]
    private static extern bool WTSQuerySessionInformation(IntPtr serveur, int session, int classe, out IntPtr tampon, out int taille);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr tampon);

    public static Dictionary<string, string> Reseau()
    {
        const string Internet = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
        var hosts = Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hosts");
        var utiles = File.Exists(hosts) ? File.ReadAllLines(hosts).Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#').ToList() : [];
        var liste = new Dictionary<string, string>
        {
            // Ce texte est comparé à celui du relevé précédent : le retoucher annoncerait à tort un fichier modifié.
            ["Fichier hosts"] = $"{utiles.Count} ligne(s) active(s), empreinte {Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join('\n', utiles))))[..8]}",
            ["Proxy"] = Texte(Registry.CurrentUser, Internet, "ProxyEnable") == "1" ? Texte(Registry.CurrentUser, Internet, "ProxyServer") : "aucun",
            ["Script de proxy"] = Texte(Registry.CurrentUser, Internet, "AutoConfigURL") is { Length: > 0 } script ? script : "aucun",
        };
        foreach (var carte in NetworkInterface.GetAllNetworkInterfaces().Where(c => c.OperationalStatus == OperationalStatus.Up && c.NetworkInterfaceType != NetworkInterfaceType.Loopback))
        {
            var ip = carte.GetIPProperties();
            if (ip.GatewayAddresses.Count > 0)
                liste[$"Serveurs DNS de {carte.Name}"] = string.Join(", ", ip.DnsAddresses.Select(d => d.ToString()).Distinct().Order());
        }
        return liste;
    }

    internal static readonly (string Cle, string Nom)[] Capteurs =
        [("webcam", "la caméra"), ("microphone", "le micro"), ("location", "ta position"), ("graphicsCaptureProgrammatic", "l'image de l'écran"), ("userNotificationListener", "tes notifications"), ("contacts", "tes contacts")];

    /// <summary>Qui se sert de la caméra, du micro… : Windows le note lui-même, avec l'heure de début et de fin (0 tant que cela dure).</summary>
    public static Dictionary<string, string> UsagesDesCapteurs()
    {
        var liste = new Dictionary<string, string>();
        foreach (var (cle, nom) in Capteurs)
        {
            using var racine = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\{cle}");
            foreach (var application in racine?.GetSubKeyNames().Where(n => n != "NonPackaged") ?? [])
                Ajouter(racine!, application, $"{nom}{Separateur}{application.Split('_')[0]}");
            using var bureau = racine?.OpenSubKey("NonPackaged");
            foreach (var programme in bureau?.GetSubKeyNames() ?? [])
                Ajouter(bureau!, programme, $"{nom}{Separateur}{programme.Replace('#', '\\')}");
        }
        return liste;

        void Ajouter(RegistryKey parent, string sousCle, string identifiant)
        {
            using var k = parent.OpenSubKey(sousCle);
            if (k?.GetValue("LastUsedTimeStart") is not long debut || debut <= 0)
                return;
            // Windows garde une entrée par version du programme : seule compte la dernière à s'en être servie.
            var cle = SansVersion(identifiant);
            if (!liste.TryGetValue(cle, out var connu) || long.Parse(Parties(connu)[0], System.Globalization.CultureInfo.InvariantCulture) < debut)
                liste[cle] = $"{debut}{Separateur}{k.GetValue("LastUsedTimeStop") as long? ?? 0}{Separateur}{Parties(identifiant)[^1]}";
        }
    }

    // --- Matériel ---

    public static Dictionary<string, string> Sante() => ParModele(SanteDisques.Lire());

    /// <summary>Deux disques du même modèle portent le même nom : celui qui va mal ne doit pas se cacher derrière l'autre.</summary>
    internal static Dictionary<string, string> ParModele(IEnumerable<SanteDisque> disques) =>
        disques.GroupBy(d => d.Nom).ToDictionary(g => g.Key, g => (g.FirstOrDefault(d => d.Alerte) ?? g.First()).Sante);

    /// <summary>De deux disques du même modèle, le plus chaud.</summary>
    public static Dictionary<string, TemperatureDisque> Temperatures() => SanteDisques.Lire().Where(d => d.Temperature is not null).GroupBy(d => d.Nom)
        .ToDictionary(g => g.Key, g => g.MaxBy(d => d.Temperature) is var chaud ? new TemperatureDisque(chaud!.Temperature!.Value, chaud.Limite) : null!);

    /// <summary>Appareils branchés en ce moment : USB, Bluetooth, écrans. Un appareil à plusieurs fonctions ne compte qu'une fois.</summary>
    public static Dictionary<string, string> Appareils()
    {
        const uint Presents = 0x100;  // CM_GETIDLIST_FILTER_PRESENT
        char[] tampon;
        uint code;
        do
        {
            if (CM_Get_Device_ID_List_Size(out int taille, null, Presents) != 0)
                throw new InvalidOperationException("Windows ne donne pas la liste des appareils.");
            tampon = new char[taille];
            code = CM_Get_Device_ID_List(null, tampon, taille, Presents);
        }
        while (code == 0x1A);  // CR_BUFFER_SMALL : un appareil vient d'arriver
        var liste = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in new string(tampon).Split('\0', StringSplitOptions.RemoveEmptyEntries).Where(Interessant))
            liste[id] = NomsAppareils.GetOrAdd(id, NomAppareil);
        return liste;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> NomsAppareils = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Le nom que l'appareil se donne, plutôt que celui du pilote : « USB Composite Device » ne désigne rien.</summary>
    private static string NomAppareil(string id)
    {
        var propriete = new ClePropriete { Famille = new Guid("540b947e-8b40-45bc-a8a2-6a0b894cbda2"), Numero = 4 };  // DEVPKEY_Device_BusReportedDeviceDesc
        var tampon = new byte[512];
        int taille = tampon.Length;
        if (id.StartsWith("USB", StringComparison.OrdinalIgnoreCase) && CM_Locate_DevNode(out uint noeud, id, 0) == 0
            && CM_Get_DevNode_Property(noeud, ref propriete, out _, tampon, ref taille, 0) == 0
            && System.Text.Encoding.Unicode.GetString(tampon, 0, taille).Trim('\0', ' ') is { Length: > 0 } annonce)
            return annonce;
        using var machine = Machine();
        using var cle = machine.OpenSubKey($@"SYSTEM\CurrentControlSet\Enum\{id}");
        var nom = cle?.GetValue("FriendlyName") as string ?? cle?.GetValue("DeviceDesc") as string;
        // « @usb.inf,%texte%;Périphérique USB composite »
        return nom?.Split(';')[^1] is { Length: > 0 } lisible ? lisible : id;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ClePropriete { public Guid Famille; public uint Numero; }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Locate_DevNodeW")]
    private static extern uint CM_Locate_DevNode(out uint noeud, string id, uint options);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_DevNode_PropertyW")]
    private static extern uint CM_Get_DevNode_Property(uint noeud, ref ClePropriete propriete, out uint type, [Out] byte[] tampon, ref int taille, uint options);

    internal static bool Interessant(string id) => !id.Contains("&MI_", StringComparison.OrdinalIgnoreCase) && !id.StartsWith(@"USB\ROOT_HUB", StringComparison.OrdinalIgnoreCase)
        && new[] { @"USB\", @"USBSTOR\", @"BTHENUM\DEV_", @"BTHLE\DEV_", @"DISPLAY\" }.Any(p => id.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    /// <summary>L'avis de Windows sur la connexion, celui de son icône : aucun envoi de notre part.</summary>
    public static bool Connecte()
    {
        dynamic reseau = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"))!)!;
        return (bool)reseau.IsConnectedToInternet;
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_ID_List_SizeW")]
    private static extern uint CM_Get_Device_ID_List_Size(out int taille, string? filtre, uint options);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_ID_ListW")]
    private static extern uint CM_Get_Device_ID_List(string? filtre, [Out] char[] tampon, int taille, uint options);

    /// <summary>Découpe une clé ou une valeur composée.</summary>
    public static string[] Parties(string compose) => compose.Split(Separateur);
}
