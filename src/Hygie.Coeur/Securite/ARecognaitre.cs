using System.Diagnostics;
using System.Management;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using Hygie.Coeur.Demarrage;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Supervision;
using Hygie.Coeur.Systeme;
using Microsoft.CSharp.RuntimeBinder;
using Microsoft.Win32;

namespace Hygie.Coeur.Securite;

/// <summary>Quelque chose qui agit sans qu'on le lance, et que seul l'utilisateur peut reconnaître.</summary>
/// <param name="Cle">Ce à quoi répond « Je connais » : un autre chemin, une autre commande ou une autre adresse repose la question.</param>
/// <param name="Niveau">Alerte seulement si un logiciel honnête ne fait pas cela.</param>
public sealed record Inconnu(string Cle, string Titre, string Detail, string Conseil, Niveau Niveau = Niveau.Information, string? Chemin = null, string Lien = "");

/// <param name="NonLus">Ce que Windows n'a pas laissé lire : ne rien y trouver ne veut alors rien dire.</param>
public sealed record Reconnaissance(IReadOnlyList<Inconnu> Inconnus, IReadOnlyList<string> NonLus);

/// <summary>Un programme que Windows lance de lui-même.</summary>
/// <param name="Par">« le service X », « la tâche Y », « le démarrage (Z) ».</param>
internal sealed record LanceSeul(string Par, string? Programme, string Commande, bool TousDroits);

/// <summary>
/// La supervision dit ce qui change ; ceci dit ce qui était déjà là. Programmes lancés tout seuls sans signature, accroches
/// de Windows, autorités de confiance, adresses détournées, exclusions de l'antivirus. Rien n'est jugé malveillant : c'est
/// le travail de l'antivirus. Hygie montre ce que Windows ne sait pas attribuer.
/// </summary>
public static partial class ARecognaitre
{
    private const string Cherche = "Si le nom ne te dit rien, cherche-le sur Internet avant de le garder.";

    /// <summary>Une partie illisible n'empêche pas de montrer les autres, et se dit.</summary>
    public static Reconnaissance Examiner() => EnCours.LireAsync().GetAwaiter().GetResult();

    private static readonly LecturePartagee<Reconnaissance> EnCours = new(() => Task.FromResult(ToutLire()));

    private static Reconnaissance ToutLire()
    {
        var lectures = new Lectures("à reconnaître");
        var vus = new List<Inconnu>();
        Chercher("les signatures des programmes", () => Programmes(Lances(lectures), Signatures.LireRecente));
        Chercher("les accroches de Windows", () => Accroches(Releves.Accroches(), AppInitActif()));
        Chercher("le programme de la carte mère", () => CarteMere(Path.Combine(Environment.SystemDirectory, "wpbbin.exe"), Registry.LocalMachine, Signatures.Lire));
        Chercher("les commandes lancées sur un événement (WMI)", AbonnementsWmi);
        Chercher("le fichier hosts", () => Hosts(LireHosts()));
        Chercher("le proxy", () => Proxys(Registry.CurrentUser));
        Chercher("les serveurs DNS", () => ServeursDns(Registry.LocalMachine));
        Chercher("les autorités de confiance", () => Racines(Releves.Racines().Where(r => !NeVautQueIci(r.Key)).ToDictionary(), Connues(), new Provenance().De));
        Chercher("les exclusions de Microsoft Defender", () => Exclusions(LireExclusions()));
        return new([.. vus.OrderByDescending(i => i.Niveau == Niveau.Alerte)], lectures.Manquees);

        void Chercher(string quoi, Func<IEnumerable<Inconnu>> partie) => vus.AddRange(lectures.Essayer(quoi, () => partie().ToList(), []));
    }

    // --- Programmes lancés tout seuls ---

    private static List<LanceSeul> Lances(Lectures lectures) =>
    [
        .. lectures.Essayer("les services", () => DesServices(Registry.LocalMachine).ToList(), []),
        .. lectures.Essayer("les tâches planifiées", DesTaches, []),
        .. lectures.Essayer("le démarrage", () => new GestionnaireDemarrage(SourcesDemarrage.Systeme()).Lister().Where(e => e.EstActif)
            .Select(e => new LanceSeul($"le démarrage ({e.Nom})", e.Executable, e.Commande, false)).ToList(), []),
    ];

    internal static IEnumerable<LanceSeul> DesServices(RegistryKey machine)
    {
        using var services = machine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
        foreach (var nom in services?.GetSubKeyNames() ?? [])
        {
            using var cle = PointsFaibles.Ouvrir(services!, nom);
            if (cle?.GetValue("ImagePath") is not string image || cle.GetValue("Type") is not int type || cle.GetValue("Start") is not int debut || debut > 3)
                continue;
            bool pilote = (type & 0x30) == 0;
            var commande = LigneCommande.DeService(image, pilote);
            var affiche = cle.GetValue("DisplayName") as string is { } d ? ServicesTiers.Texte(d) ?? nom : nom;
            var par = $"{(pilote ? "le pilote" : "le service")} {affiche}";
            yield return new(par, pilote ? commande : LigneCommande.Resoudre(LigneCommande.Executable(commande)), commande, true);
            // svchost.exe, signé Microsoft, ne fait que charger la bibliothèque nommée là.
            using var parametres = PointsFaibles.Ouvrir(cle, "Parameters");
            if (!pilote && parametres?.GetValue("ServiceDll") is string { Length: > 0 } dll)
                yield return new(par, Environment.ExpandEnvironmentVariables(dll), dll, true);
        }
    }

    private static List<LanceSeul> DesTaches()
    {
        var vues = new List<LanceSeul>();
        TachesPlanifiees.Parcourir(tache =>
        {
            if (!(bool)tache.Enabled)
                return;
            string nom = ((string)tache.Path).TrimStart('\\');
            dynamic definition = tache.Definition;
            bool droits = (int)definition.Principal.RunLevel == 1 || (string?)definition.Principal.UserId is "S-1-5-18" or "SYSTEM" or "SYSTÈME";
            foreach (dynamic action in definition.Actions)
            {
                if ((int)action.Type != 0)
                    continue;
                string programme = Environment.ExpandEnvironmentVariables(((string?)action.Path ?? "").Trim('"'));
                string arguments = action.Arguments ?? "";
                vues.Add(new($"la tâche {nom}", LigneCommande.Resoudre(programme), $"\"{programme}\" {arguments}".Trim(), droits));
            }
        });
        return vues;
    }

    /// <summary>Signés Microsoft, ils font ce que leur ligne de commande leur dit : c'est elle qu'il faut regarder.</summary>
    private static readonly string[] Interpretes = ["cmd", "powershell", "pwsh", "wscript", "cscript", "mshta", "rundll32", "regsvr32", "python", "pythonw", "py", "node"];

    internal static bool EstInterprete(string programme) => Interpretes.Contains(Path.GetFileNameWithoutExtension(programme), StringComparer.OrdinalIgnoreCase);

    private static readonly string[] Scripts = [".bat", ".cmd", ".ps1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".hta", ".py", ".pyw"];

    /// <summary>Quatre à la fois : l'attente vient du disque et de l'antivirus, pas du calcul.</summary>
    internal static IEnumerable<Inconnu> Programmes(IEnumerable<LanceSeul> lances, Func<string, Signature> signer)
    {
        var groupes = lances.Where(l => l.Programme is not null).GroupBy(l => l.Programme!, StringComparer.OrdinalIgnoreCase).Where(g => !EstHygie(g.Key)).ToList();
        var vus = new IEnumerable<Inconnu>[groupes.Count];
        try { Parallel.For(0, groupes.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4) }, i => vus[i] = Un(groupes[i])); }
        catch (AggregateException e) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(e.InnerException!); }
        return vus.SelectMany(v => v);

        List<Inconnu> Un(IGrouping<string, LanceSeul> groupe) => EstInterprete(groupe.Key)
            ? groupe.Select(l => Interpreter(l, signer)).OfType<Inconnu>().ToList()
            : Juger(groupe.Key, groupe.ToList(), signer(groupe.Key)) is { } inconnu ? [inconnu] : [];
    }

    private static Inconnu? Juger(string programme, IReadOnlyList<LanceSeul> lances, Signature signature)
    {
        if (signature.Etat is EtatSignature.Valide or EtatSignature.Inconnue)
            return null;
        var nom = Path.GetFileName(programme);
        var detail = $"{Par(lances)}{(Societe(programme) is { } s ? $" Il se dit de « {s} », sans preuve." : "")} {programme}";
        if (signature.Etat == EtatSignature.Rompue)
            return new($"rompue {programme}", $"Modifié après sa signature : {nom}", detail, "Un virus qui s'est glissé dans un programme laisse cette trace, un fichier abîmé aussi. Réinstalle ce logiciel depuis le site de son éditeur.", Niveau.Alerte, programme);
        if (CatalogueSupervision.Lancements.EstPassager(programme))
            return new($"passager {programme}", $"Lancé depuis un dossier de passage, sans signature : {nom}", detail, "Un logiciel installé normalement ne vit pas là. Fais analyser ce fichier par ton antivirus.", Niveau.Alerte, programme);
        return signature.Etat == EtatSignature.Refusee
            ? new($"refusé {programme}", $"Signature non reconnue : {nom}", $"{signature.Phrase} {detail}", $"Courant pour un outil fait maison, rare pour un logiciel du commerce. {Cherche}", Chemin: programme)
            : new($"sans signature {programme}", $"Sans signature : {nom}", detail, $"Beaucoup de petits logiciels honnêtes ne signent pas. {Cherche}", Chemin: programme);
    }

    /// <summary>Un script n'a pas de signature ; une bibliothèque, si. Une commande qui se cache, ou qui télécharge, est une alerte.</summary>
    private static Inconnu? Interpreter(LanceSeul l, Func<string, Signature> signer)
    {
        if (Cachee().IsMatch(l.Commande))
            return new($"commande {l.Commande}", $"Commande cachée ou prise sur Internet, par {l.Par}", $"{Droits(l.TousDroits)}{Couper(l.Commande)}",
                $"Les programmes malveillants s'installent ainsi. Si ce n'est pas toi, désactive-la dans {Ou(l)}, et fais analyser le PC par ton antivirus.", Niveau.Alerte, Lien: EstTache(l) ? Planificateur : "Démarrage");
        if (Fichiers(l.Commande).FirstOrDefault() is not { } cible)
            return null;
        if (!Scripts.Contains(Path.GetExtension(cible), StringComparer.OrdinalIgnoreCase))
            return Juger(cible, [l], signer(cible));
        return signer(cible).Etat == EtatSignature.Valide ? null
            : new($"script {l.Commande}", $"Script lancé tout seul : {Path.GetFileName(cible)}", $"{Droits(l.TousDroits)}Par {l.Par}. {cible}",
                $"Ouvre-le dans le Bloc-notes pour voir ce qu'il fait. S'il n'est pas de toi ni d'un logiciel que tu connais, désactive-le dans {Ou(l)}.",
                CatalogueSupervision.Lancements.EstPassager(cible) ? Niveau.Alerte : Niveau.Information, cible);
    }

    public const string Planificateur = "Planificateur";

    private static bool EstTache(LanceSeul l) => l.Par.StartsWith("la tâche ", StringComparison.Ordinal);

    /// <summary>La page Démarrage ne montre que les tâches lancées à l'ouverture.</summary>
    private static string Ou(LanceSeul l) => EstTache(l) ? "le Planificateur de tâches de Windows" : "l'onglet Démarrage de la page Programmes";

    [GeneratedRegex(@"(?<![\w-])[-/]e(nc|ncodedcommand|c)?\s+[""']?[A-Za-z0-9+/=]{20,}|DownloadString|DownloadFile|Invoke-Expression|\biex\b|FromBase64String|(mshta|regsvr32|rundll32)(\.exe)?""?\s.*(https?:|javascript:|vbscript:)", RegexOptions.IgnoreCase)]
    private static partial Regex Cachee();

    /// <summary>Scripts, programmes et bibliothèques que la ligne de commande nomme, même à l'intérieur d'une autre commande.</summary>
    internal static IEnumerable<string> Fichiers(string commande) => Nommes().Matches(Environment.ExpandEnvironmentVariables(commande)).Select(m => m.Value)
        .Where(f => !EstInterprete(f) && File.Exists(f));

    [GeneratedRegex(@"[a-z]:\\[^""<>|*?:]*?\.(bat|cmd|ps1|vbs|vbe|jse?|wsf|hta|pyw?|exe|dll|ocx|cpl|scr)(?![\w.\\])", RegexOptions.IgnoreCase)]
    private static partial Regex Nommes();

    private static string Par(IReadOnlyList<LanceSeul> lances) =>
        $"{Droits(lances.Any(l => l.TousDroits))}Par {string.Join(", ", lances.Select(l => l.Par).Distinct().Take(3))}{(lances.Select(l => l.Par).Distinct().Count() > 3 ? "…" : "")}.";

    private static string Droits(bool tous) => tous ? "Se lance avec tous les droits. " : "";

    private static string Couper(string commande) => commande.Length > 220 ? $"{commande[..220]}…" : commande;

    private static string? Societe(string programme)
    {
        try { return FileVersionInfo.GetVersionInfo(programme).CompanyName?.Trim() is { Length: > 0 } s ? s : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    /// <summary>Hygie n'a pas de certificat payant. Posée là où seul un administrateur écrit, elle n'a pas à se signaler elle-même.</summary>
    private static bool EstHygie(string programme) =>
        Path.GetFileName(programme).ToUpperInvariant() is "HYGIE.EXE" or "HYGIE.LANCEUR.EXE" && OuvertureAdministrateur.DossierSur(programme);

    // --- Accroches de Windows ---

    private static bool AppInitActif()
    {
        using var cle = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Windows");
        return cle?.GetValue("LoadAppInit_DLLs") is 1;
    }

    private static readonly string[] ModulesDOrigine = ["\"\"", "kerberos", "msv1_0", "schannel", "wdigest", "tspkg", "pku2u", "cloudap", "negoexts", "livessp"];

    /// <summary>Ce que Windows y met lui-même est connu : tout le reste est dit.</summary>
    internal static IEnumerable<Inconnu> Accroches(IReadOnlyDictionary<string, string> accroches, bool appInitActif)
    {
        var userinit = Path.Combine(Environment.SystemDirectory, "userinit.exe");
        foreach (var (nom, valeur) in accroches)
        {
            if (nom.StartsWith("PATH", StringComparison.Ordinal) || valeur.Trim().Length == 0)
                continue;
            bool normal = nom switch
            {
                _ when nom.StartsWith("Coquille", StringComparison.Ordinal) => valeur.Trim().Equals("explorer.exe", StringComparison.OrdinalIgnoreCase),
                _ when nom.StartsWith("Ouverture de session", StringComparison.Ordinal) => valeur.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                    .All(v => v.Equals(userinit, StringComparison.OrdinalIgnoreCase) || v.Equals("userinit.exe", StringComparison.OrdinalIgnoreCase)),
                _ when nom.StartsWith("Bibliothèques", StringComparison.Ordinal) => !appInitActif,
                _ when nom.StartsWith("Modules", StringComparison.Ordinal) => valeur.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).All(v => ModulesDOrigine.Contains(v, StringComparer.OrdinalIgnoreCase)),
                _ => false,
            };
            if (normal)
                continue;
            // Remplacer le Gestionnaire des tâches passe par là, et des outils connus le font à la demande de l'utilisateur.
            bool detour = nom.StartsWith("Lancement détourné", StringComparison.Ordinal);
            yield return new($"accroche {nom} {valeur}", nom, $"Réglé sur : {Couper(valeur)}",
                detour ? "Un outil qui remplace le Gestionnaire des tâches ou le Bloc-notes fait cela, un virus aussi. Si tu n'en as pas installé, fais analyser le PC par ton antivirus."
                    : "Windows n'y met rien de tel. Quelques outils de personnalisation s'en servent ; sinon, fais analyser le PC par ton antivirus.", detour ? Niveau.Information : Niveau.Alerte);
        }
    }

    /// <summary>Le programme que le BIOS fait lancer à Windows. Signé par le fabricant, il échappait à la recherche des signatures.</summary>
    internal static IEnumerable<Inconnu> CarteMere(string programme, RegistryKey machine, Func<string, Signature> lire)
    {
        using var cle = machine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager");
        if (!File.Exists(programme) || cle?.GetValue("DisableWpbtExecution") is int and not 0)
            yield break;
        var signature = lire(programme);
        yield return new($"carte mère {signature.Signataire}", "La carte mère lance un programme à chaque démarrage", $"Windows l'exécute avec tous les droits, sans demander. {signature.Phrase} {programme}".Replace("  ", " ", StringComparison.Ordinal),
            "Le fabricant s'en sert pour proposer ses outils, ou un antivol sur un portable. Les pilotes n'en ont pas besoin : « La carte mère n'installe rien dans Windows », dans Renforcer, l'en empêche.",
            signature.Etat is EtatSignature.Valide ? Niveau.Information : Niveau.Alerte, programme);
    }

    /// <summary>Un abonnement WMI lance une commande sur un événement, sans paraître ni au démarrage ni dans les tâches.</summary>
    private static IEnumerable<Inconnu> AbonnementsWmi()
    {
        var vus = new List<(string, string, string)>();
        try
        {
            using var recherche = new ManagementObjectSearcher(@"root\subscription", "SELECT * FROM __EventConsumer");
            foreach (ManagementObject c in recherche.Get())
                using (c)
                    vus.Add((c.ClassPath.ClassName, c["Name"] as string ?? "", Propriete(c, "CommandLineTemplate") ?? Propriete(c, "ExecutablePath") ?? Propriete(c, "ScriptText") ?? Propriete(c, "ScriptFileName") ?? ""));
        }
        // Réservés à l'administrateur, comme les exclusions de l'antivirus : sans ces droits, ce n'est pas une panne.
        catch (Exception e) when (e is UnauthorizedAccessException or ManagementException { ErrorCode: ManagementStatus.AccessDenied } && !Privileges.EstAdministrateur()) { }
        return Abonnements(vus);

        static string? Propriete(ManagementObject c, string nom) => c.Properties.Cast<PropertyData>().FirstOrDefault(p => p.Name == nom)?.Value as string;
    }

    internal static IEnumerable<Inconnu> Abonnements(IEnumerable<(string Classe, string Nom, string Commande)> abonnes) =>
        // Les autres classes n'écrivent que dans un journal.
        abonnes.Where(a => a.Classe is "CommandLineEventConsumer" or "ActiveScriptEventConsumer")
            .Select(a => new Inconnu($"wmi {a.Nom} {a.Commande}", $"Commande lancée sur un événement (WMI) : {a.Nom}", Couper(a.Commande),
                "Rare, et presque invisible : des virus s'y cachent, quelques outils de fabricants de PC aussi. Fais analyser le PC par ton antivirus si tu ne la reconnais pas.", Niveau.Alerte));

    // --- Réseau ---

    private static string FichierHosts => Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hosts");

    private static string[] LireHosts() => File.Exists(FichierHosts) ? File.ReadAllLines(FichierHosts) : [];

    /// <summary>Envoyer un nom vers soi-même le bloque ; l'envoyer ailleurs détourne le site.</summary>
    internal static IEnumerable<Inconnu> Hosts(IEnumerable<string> lignes)
    {
        var detours = new List<string>();
        var bloques = new List<string>();
        foreach (var mots in lignes.Select(l => l.Split('#')[0].Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries)).Where(m => m.Length > 1))
            if (IPAddress.TryParse(mots[0], out var adresse))
                foreach (var nom in mots.Skip(1).Where(n => !EstLocal(n)))
                    if (IPAddress.IsLoopback(adresse) || adresse.Equals(IPAddress.Any) || adresse.Equals(IPAddress.IPv6Any))
                        bloques.Add(nom);
                    else
                        detours.Add($"{nom} vers {adresse}");
        if (detours.Count > 0)
            yield return new($"hosts {string.Join(' ', detours)}", $"{Mots.Nombre(detours.Count, "adresse détournée", "adresses détournées")} par le fichier hosts", $"{Citer(detours)}.",
                "Normal pour un serveur à toi ou un outil de développement. Un site connu dans cette liste mène à une copie piégée.", Chemin: FichierHosts);
        // Un site de banque n'a rien à faire là, un mur anti-publicité en a des milliers : il n'y a que les protections à surveiller.
        var protections = bloques.Where(n => Protecteurs().IsMatch(n)).ToList();
        if (protections.Count > 0)
            yield return new($"hosts bloqués {string.Join(' ', protections)}", $"{Mots.Nombre(protections.Count, "site de protection bloqué", "sites de protection bloqués")} par le fichier hosts", $"{Citer(protections)}.",
                "Un virus coupe ainsi l'antivirus et Windows de leurs mises à jour ; quelques outils contre la télémétrie aussi. Retire ces lignes du fichier.", Niveau.Alerte, FichierHosts);
    }

    private static bool EstLocal(string nom) => nom.Equals("localhost", StringComparison.OrdinalIgnoreCase) || nom.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
        || nom.EndsWith(".docker.internal", StringComparison.OrdinalIgnoreCase) || nom.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"(^|\.)(windowsupdate\.com|update\.microsoft\.com|wdcp\.microsoft\.com|wdcpalt\.microsoft\.com|definitionupdates\.microsoft\.com|smartscreen\.microsoft\.com|malwarebytes\.com|kaspersky\.com|bitdefender\.(com|net)|eset\.com|avast\.com|avg\.com|avira\.com|norton\.com|mcafee\.com|virustotal\.com)$", RegexOptions.IgnoreCase)]
    private static partial Regex Protecteurs();

    internal static IEnumerable<Inconnu> Proxys(RegistryKey utilisateur)
    {
        using var cle = utilisateur.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings");
        const string Conseil = "Tout ce qui passe par là peut être lu ou modifié. Normal pour un filtre de publicité, un antivirus ou le réseau d'une entreprise.", Page = "ms-settings:network-proxy";
        if (cle?.GetValue("ProxyEnable") is 1 && cle.GetValue("ProxyServer") is string { Length: > 0 } serveur)
            yield return new($"proxy {serveur}", "Connexions envoyées par un relais (proxy)", $"{serveur}.", Conseil, Lien: Page);
        if (cle?.GetValue("AutoConfigURL") is string { Length: > 0 } script)
            yield return new($"script proxy {script}", "Connexions réglées par un script (proxy)", $"{script}.", Conseil, Lien: Page);
    }

    /// <summary>Grands serveurs publics, et ceux qu'on se choisit volontiers.</summary>
    private static readonly string[] DnsConnus = ["1.1.1.", "1.0.0.", "8.8.8.8", "8.8.4.4", "9.9.9.", "149.112.112.", "208.67.22", "94.140.14.", "94.140.15.", "45.90.28.", "45.90.30.", "80.67.169.12", "80.67.169.40", "194.242.2.", "193.110.81.", "185.253.5.", "86.54.11.",
        "2606:4700:4700:", "2001:4860:4860:", "2620:fe::", "2a10:50c0:", "2620:119:", "2a07:a8c", "2001:910:800:", "2a07:e340:", "2a13:1001:"];

    /// <summary>Seuls ceux réglés à la main comptent : ceux que donne la box viennent du fournisseur d'accès.</summary>
    internal static IEnumerable<Inconnu> ServeursDns(RegistryKey machine)
    {
        var inconnus = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var pile in new[] { "Tcpip", "Tcpip6" })
        {
            using var cartes = machine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{pile}\Parameters\Interfaces");
            foreach (var carte in cartes?.GetSubKeyNames() ?? [])
            {
                using var cle = PointsFaibles.Ouvrir(cartes!, carte);
                foreach (var serveur in (cle?.GetValue("NameServer") as string ?? "").Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries))
                    if (IPAddress.TryParse(serveur, out var adresse) && TableConnexions.SurInternet(adresse) && !DnsConnus.Any(c => serveur.StartsWith(c, StringComparison.OrdinalIgnoreCase)))
                        inconnus.Add(serveur);
            }
        }
        if (inconnus.Count > 0)
            yield return new($"dns {string.Join(' ', inconnus)}", "Serveur DNS réglé à la main, et peu connu", $"{string.Join(", ", inconnus)}.",
                "Il décide où mène chaque adresse que tu tapes. Normal avec un VPN ou le réseau d'une entreprise ; sinon, remets « Automatique » dans les propriétés de ta connexion.", Lien: "ms-settings:network-status");
    }

    // --- Autorités de confiance ---

    /// <summary>Posées par Windows à l'installation, mais absentes de la liste publique de Microsoft.</summary>
    private static readonly string[] RacinesDOrigine = ["7F88CD7223F3C813818C994614A89C99FA3B5247", "245C97DF7514E7CF2DF8BE72AE957B9E04741E85", "F8DB7E1C16F1FFD4AAAD4AAD8DFF0F2445184AEB", "6CA22E5501CC80885FF281DD8B3338E89398EE18",
        // Celles de la liste publique, pour un PC qui ne l'a pas encore reçue.
        "CDD4EEAE6000AC7F40C3802C171E30148030C072", "BE36A4562FB2EE05DBB3D32323ADF445084ED656", "A43489159A520F0D93D032CCAF37E7FE20A8B419", "92B46C76E13054E104F230517E6E504D43AB10B5", "8F43288AD272F3103B6FB1428485EA3014C0BCFE",
        "3B1EFD3A66EA28B16697394703A72CA340A05BD5", "31F9FC8BA3805986B721EA7295C65B3A44534274", "18F7C1FCC3090203FD5BAA2F861A754976C8DD25", "06F1AA330B927B753A40E68CDF22E34BCBEF3352", "0119E81BE9A14CD8E22F40AC118C687ECBA3F4D8"];

    /// <summary>La liste des autorités que Microsoft reconnaît, telle que Windows la garde : les empreintes y figurent en clair.</summary>
    private static Func<string, bool> Connues()
    {
        using var cle = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\SystemCertificates\AuthRoot\AutoUpdate");
        var liste = cle?.GetValue("EncodedCtl") as byte[] ?? [];
        return empreinte => RacinesDOrigine.Contains(empreinte, StringComparer.OrdinalIgnoreCase) || liste.AsSpan().IndexOf(Convert.FromHexString(empreinte)) >= 0;
    }

    internal static IEnumerable<Inconnu> Racines(IReadOnlyDictionary<string, string> posees, Func<string, bool> connue, Func<string, string>? origine = null) =>
        posees.Where(p => !connue(p.Key)).Select(p =>
        {
            bool cleIci = CleSurCePc(p.Key);
            return new Inconnu($"racine {p.Key}", $"Autorité de confiance ajoutée : {p.Value}", $"{(cleIci ? "Sa clé secrète est sur ce PC : un programme peut s'en servir pour imiter n'importe quel site. " : "")}{origine?.Invoke(p.Key)}Empreinte {p.Key}.",
                "Qui tient ce certificat peut lire tes connexions chiffrées. Un antivirus, un filtre de publicité ou un outil de développement en ajoute parfois un ; sinon, retire-le : Windows + R, « certmgr.msc » ou « certlm.msc », Autorités de certification racines.",
                cleIci ? Niveau.Alerte : Niveau.Information);
        });

    /// <summary>
    /// Le certificat de développement que posent .NET, Visual Studio ou IIS Express : il ne vaut que pour « localhost »,
    /// c'est-à-dire ce PC, et n'a pas le droit d'en signer d'autres. Personne ne peut s'en servir pour imiter un site.
    /// </summary>
    private static bool NeVautQueIci(string empreinte) => DansLesRacines(empreinte, NeVautQueIci, false);

    internal static bool NeVautQueIci(X509Certificate2 c)
    {
        if (c.Subject != c.Issuer || c.GetNameInfo(X509NameType.SimpleName, false) != "localhost")
            return false;
        // Le droit d'en signer d'autres se refuse noir sur blanc : sans un mot là-dessus, Windows pourrait l'accorder.
        bool refuse = c.Extensions.OfType<X509BasicConstraintsExtension>().FirstOrDefault() is { } contrainte ? !contrainte.CertificateAuthority
            : c.Extensions.OfType<X509KeyUsageExtension>().FirstOrDefault() is { } usage && !usage.KeyUsages.HasFlag(X509KeyUsageFlags.KeyCertSign);
        return refuse && c.Extensions.OfType<X509SubjectAlternativeNameExtension>().SelectMany(n => n.EnumerateDnsNames())
            .All(n => EstLocal(n) || n.StartsWith("*.dev.", StringComparison.OrdinalIgnoreCase) && EstLocal(n[2..]));
    }

    private static T DansLesRacines<T>(string empreinte, Func<X509Certificate2, T> lire, T absente)
    {
        foreach (var lieu in new[] { StoreLocation.LocalMachine, StoreLocation.CurrentUser })
        {
            using var magasin = new X509Store(StoreName.Root, lieu);
            try { magasin.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly); }
            catch (System.Security.Cryptography.CryptographicException) { continue; }
            foreach (var c in magasin.Certificates)
                using (c)
                    if (c.Thumbprint.Equals(empreinte, StringComparison.OrdinalIgnoreCase))
                        return lire(c);
        }
        return absente;
    }

    /// <summary>
    /// Le programme qui a sans doute posé une autorité : il en garde une copie, ou s'est installé dans la même heure qu'elle.
    /// Les dossiers ne se fouillent qu'une fois : à cinq secondes par certificat, une demi-minute y passait (24/12/2026).
    /// </summary>
    private sealed class Provenance
    {
        private readonly Lazy<List<(string Nom, string Dossier)>> _programmes = new(() => new InventaireProgrammes(SourcesProgrammes.Systeme()).ListerTout()
            .SelectMany(p => DossiersDe(p).Select(d => (p.Nom, d))).ToList());
        private Dictionary<string, string>? _copies;

        public string De(string empreinte) => DansLesRacines(empreinte, c => PoseePar(_programmes.Value, empreinte, c.NotBefore, _copies ??= Copies(_programmes.Value)), "");
    }

    private static IEnumerable<string> DossiersDe(ProgrammeInstalle p)
    {
        var communs = new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.UserProfile,
            Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData }.Select(Environment.GetFolderPath).ToList();
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        return new[] { p.DossierInstallation, Path.GetDirectoryName(InventaireProgrammes.Decouper(p.CommandeDesinstallation).Executable), Path.GetDirectoryName(p.Icone) }
            .OfType<string>().Where(d => Path.IsPathFullyQualified(d) && Path.GetDirectoryName(d) is not null && !Chemins.EstDans(d, windows) && !communs.Any(c => Chemins.Egaux(c, d)))
            .Distinct(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Les certificats que des programmes gardent dans leur dossier : empreinte, puis nom du premier qui l'a.</summary>
    internal static Dictionary<string, string> Copies(IEnumerable<(string Nom, string Dossier)> programmes)
    {
        var chercheur = Stopwatch.StartNew();
        var copies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var options = new System.IO.EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, MaxRecursionDepth = 3 };
        foreach (var (nom, dossier) in programmes.Where(p => Directory.Exists(p.Dossier)))
        {
            foreach (var f in Directory.EnumerateFiles(dossier, "*.crt", options).Concat(Directory.EnumerateFiles(dossier, "*.cer", options)))
                if (Empreinte(f) is { } empreinte)
                    copies.TryAdd(empreinte, nom);
            // Des centaines de programmes sur un disque lent : la date de leur dossier suffit alors.
            if (chercheur.Elapsed > TimeSpan.FromSeconds(5))
                break;
        }
        return copies;
    }

    internal static string PoseePar(IReadOnlyList<(string Nom, string Dossier)> programmes, string empreinte, DateTime creee, IReadOnlyDictionary<string, string> copies)
    {
        if (copies.TryGetValue(empreinte, out var proprietaire))
            return $"Posée par {proprietaire}, qui en garde une copie dans son dossier. ";
        var proches = new List<string>();
        foreach (var (nom, dossier) in programmes.Where(p => Directory.Exists(p.Dossier)))
        {
            if ((Directory.GetCreationTime(dossier) - creee).Duration() <= TimeSpan.FromHours(1) && !proches.Contains(nom))
                proches.Add(nom);
        }
        return proches.Count is 1 or 2 ? $"Sans doute posée par {string.Join(" ou ", proches)}, installé dans la même heure, le {creee:dd/MM/yyyy}. " : "";
    }

    private static string? Empreinte(string fichier)
    {
        try
        {
            if (new FileInfo(fichier).Length > 64 << 10)
                return null;
            using var c = X509CertificateLoader.LoadCertificateFromFile(fichier);
            return c.Thumbprint;
        }
        catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or IOException or UnauthorizedAccessException) { return null; }
    }

    private static bool CleSurCePc(string empreinte)
    {
        foreach (var lieu in new[] { StoreLocation.LocalMachine, StoreLocation.CurrentUser })
            foreach (var nom in new[] { StoreName.Root, StoreName.My })
            {
                using var magasin = new X509Store(nom, lieu);
                try { magasin.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly); }
                catch (System.Security.Cryptography.CryptographicException) { continue; }
                foreach (var c in magasin.Certificates)
                    using (c)
                        if (c.HasPrivateKey && c.Thumbprint.Equals(empreinte, StringComparison.OrdinalIgnoreCase))
                            return true;
            }
        return false;
    }

    // --- Exclusions de l'antivirus ---

    /// <summary>Vide sans droits d'administrateur, car Windows les cache, ou si un autre antivirus veille.</summary>
    private static string[] LireExclusions() => !Privileges.EstAdministrateur() || !ProtectionsWindows.DefenderVeille() ? [] : [.. ReglagesDefender.Exclusions()];

    internal static IEnumerable<Inconnu> Exclusions(IEnumerable<string> exclusions)
    {
        foreach (var e in exclusions.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            bool large = EstLarge(e);
            yield return new($"exclusion {e}", $"L'antivirus ne regarde pas : {e}", large ? "C'est large : un virus arrive souvent par là." : "Une exclusion de Microsoft Defender.",
                "Un virus en ajoute une pour lui-même. Les outils de développement et les jeux en demandent parfois ; si tu ne l'as pas posée, retire-la dans Sécurité Windows, Exclusions.",
                large ? Niveau.Alerte : Niveau.Information, Lien: "windowsdefender://threatsettings");
        }
    }

    /// <summary>Un disque entier, un dossier où tout arrive, ou tous les programmes par leur extension.</summary>
    internal static bool EstLarge(string exclusion)
    {
        var propre = Environment.ExpandEnvironmentVariables(exclusion.Trim().TrimEnd('*')).TrimEnd('\\');
        if (propre.TrimStart('.').ToUpperInvariant() is "EXE" or "DLL" or "SYS" or "PS1" or "BAT" or "CMD" or "VBS" or "JS" or "SCR" or "MSI" || propre.Length <= 2)
            return true;
        return new[]
        {
            Path.GetTempPath(), Suggestions.Examen.DossierTelechargements(), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.Windows), Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        }.Any(d => Chemins.Egaux(d.TrimEnd('\\'), propre));
    }

    private static string Citer(List<string> liste) => string.Join(", ", liste.Take(5)) + (liste.Count > 5 ? $" et {Mots.Nombre(liste.Count - 5, "autre")}" : "");
}
