using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Registre;

namespace Hygie.Coeur.Securite;

/// <summary>Une protection de ce PC, et quoi faire si elle manque.</summary>
/// <param name="Lien">Page de Windows où agir ; vide s'il n'y en a pas.</param>
/// <param name="Reglage">Réglage réversible qui la remet, par son identifiant ; vide sinon.</param>
public sealed record PointSecurite(string Nom, Niveau Niveau, string Detail, string Lien = "", string Libelle = "", string Reglage = "");

/// <summary>Un antivirus, tel qu'il se déclare au Centre de sécurité de Windows.</summary>
internal sealed record Antivirus(string Nom, long Etat)
{
    // Deuxième octet de l'état : 0x10 quand la protection en temps réel tourne. Premier : 0x10 quand les signatures sont vieilles.
    public bool Veille => (Etat & 0xF000) == 0x1000;
    public bool AJour => (Etat & 0xF0) == 0;
    public bool EstDefender => Nom.Contains("Defender", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// L'état des protections de Windows. Hygie ne cherche pas de virus : c'est le travail de l'antivirus, quel qu'il soit, et
/// elle vérifie seulement qu'il y en a un qui veille.
/// </summary>
public static class ProtectionsWindows
{
    internal const string Restauration = "Points de restauration";
    private const string SecuriteWindows = "windowsdefender://", WindowsUpdate = "ms-settings:windowsupdate";

    public static IReadOnlyList<PointSecurite> Examiner(DateTime maintenant)
    {
        var points = Tous(SourcesRegistre.Systeme(), maintenant);
        return Systeme.Entreprise.Gere ? [.. points.Select(p => Systeme.Entreprise.Adapter(p, id => Systeme.Entreprise.Impose(id, CatalogueReglages.Tous.First(r => r.Id == id).Valeurs)))] : points;
    }

    private static IReadOnlyList<PointSecurite> Tous(SourcesRegistre sources, DateTime maintenant) =>
        [
            Lire("Antivirus", () => Juger(LireAntivirus())),
            .. DefenderVeille() ? [Lire(Falsifications, () => Inviolable(ReglagesDefender.EstInviolable()))] : Array.Empty<PointSecurite>(),
            Lire("Pare-feu", PareFeu),
            Lire("Mises à jour de Windows", () => Correctifs(DernierCorrectif(), PauseJusquau(sources), maintenant)),
            .. DuRegistre(sources),
            Lire("Isolation du noyau", IsolationDuNoyau),
            Lire("Chiffrement du disque", Chiffrement),
            .. Bios.Juger(Bios.Lire(sources.Machine), maintenant) is { } bios ? [bios] : Array.Empty<PointSecurite>(),
            Lire("Comptes d'origine", ComptesDOrigine),
            Lire("Protection de la mémoire (DEP)", () => GetSystemDEPPolicy() == 0
                ? new("Protection de la mémoire (DEP)", Niveau.Alerte, "Coupée : un programme piégé exécute ce qu'il veut. Dans un terminal administrateur : bcdedit /set nx OptIn, puis redémarre.")
                : new("Protection de la mémoire (DEP)", Niveau.Bon, "En place.")),
        ];

    /// <summary>Un service de Windows arrêté n'empêche pas de lire les autres points.</summary>
    private static PointSecurite Lire(string nom, Func<PointSecurite> lire)
    {
        try { return lire(); }
        catch (Exception e) when (e is ManagementException or COMException or UnauthorizedAccessException or IOException or InvalidOperationException
            or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            return new(nom, Niveau.Information, $"Windows ne le dit pas : {e.Message.Trim()}");
        }
    }

    // --- Antivirus ---

    internal static IReadOnlyList<Antivirus> LireAntivirus()
    {
        using var recherche = new ManagementObjectSearcher(@"root\SecurityCenter2", "SELECT displayName, productState FROM AntiVirusProduct");
        return recherche.Get().Cast<ManagementObject>().Select(p => new Antivirus(p["displayName"] as string ?? "", Convert.ToInt64(p["productState"], CultureInfo.InvariantCulture))).ToList();
    }

    internal static PointSecurite Juger(IReadOnlyList<Antivirus> tous)
    {
        const string Nom = "Antivirus";
        var actifs = tous.Where(a => a.Veille).ToList();
        if (actifs.Count == 0)
            return new(Nom, Niveau.Alerte, tous.Count == 0 ? "Aucun antivirus ne s'est déclaré à Windows." : $"{string.Join(" et ", tous.Select(a => a.Nom))} : protection en temps réel coupée.", SecuriteWindows, "Sécurité Windows");
        if (actifs.FirstOrDefault(a => !a.AJour) is { } vieux)
            return new(Nom, Niveau.Alerte, $"{vieux.Nom} veille, mais ses signatures sont trop vieilles : il ne connaît pas les derniers virus.", SecuriteWindows, "Sécurité Windows");
        if (actifs.Count(a => !a.EstDefender) > 1)
            return new(Nom, Niveau.Alerte, $"{string.Join(" et ", actifs.Where(a => !a.EstDefender).Select(a => a.Nom))} veillent ensemble : ils se gênent et ralentissent le PC. Gardes-en un seul.");
        var premier = actifs.FirstOrDefault(a => !a.EstDefender) ?? actifs[0];
        return new(Nom, Niveau.Bon, $"{premier.Nom} veille, signatures à jour." + (premier.EstDefender ? "" : " Microsoft Defender s'est mis en retrait, c'est normal."));
    }

    /// <summary>Vrai si Microsoft Defender est bien l'antivirus de ce PC : ses réglages ne servent à rien à côté d'un autre.</summary>
    public static bool DefenderVeille()
    {
        try { return DefenderVeille(LireAntivirus(), ReglagesDefender.EstActif); }
        catch (Exception e) when (e is ManagementException or COMException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// Dans les minutes qui suivent l'allumage, un autre antivirus est inscrit sans veiller encore, et Windows donne Defender
    /// pour actif alors qu'il se retire. Un antivirus désinstallé laisse la même trace, pour toujours : Defender tranche.
    /// </summary>
    internal static bool DefenderVeille(IReadOnlyList<Antivirus> tous, Func<bool> actif)
    {
        var actifs = tous.Where(a => a.Veille).ToList();
        return actifs.Count > 0 && actifs.All(a => a.EstDefender) && (tous.All(a => a.EstDefender) || actif());
    }

    private const string Falsifications = "Antivirus inviolable";

    internal static PointSecurite Inviolable(bool? oui) => oui switch
    {
        true => new(Falsifications, Niveau.Bon, "Aucun programme ne peut éteindre Microsoft Defender à ta place."),
        false => new(Falsifications, Niveau.Alerte, "La « Protection contre les falsifications » est coupée : un virus devenu administrateur éteint Microsoft Defender sans bruit.", "windowsdefender://threatsettings", "La rallumer"),
        _ => new(Falsifications, Niveau.Information, "Windows ne le dit pas."),
    };

    private static PointSecurite PareFeu()
    {
        const string Nom = "Pare-feu";
        dynamic politique = Hygie.Coeur.Systeme.ComposantsWindows.PareFeu();
        var coupes = new (int Numero, string Nom)[] { (1, "domaine"), (2, "réseau privé"), (4, "réseau public") }.Where(p => !(bool)politique.FirewallEnabled[p.Numero]).Select(p => p.Nom).ToList();
        if (coupes.Count == 0)
            return new(Nom, Niveau.Bon, "Celui de Windows est actif sur tous les réseaux.");
        using var recherche = new ManagementObjectSearcher(@"root\SecurityCenter2", "SELECT displayName, productState FROM FirewallProduct");
        var autres = recherche.Get().Cast<ManagementObject>().Where(p => (Convert.ToInt64(p["productState"], CultureInfo.InvariantCulture) & 0xF000) == 0x1000).Select(p => p["displayName"] as string).ToList();
        return autres.Count > 0 ? new(Nom, Niveau.Bon, $"{string.Join(" et ", autres)} a pris la place de celui de Windows.")
            : new(Nom, Niveau.Alerte, $"Coupé : {string.Join(", ", coupes)}.", "windowsdefender://network", "Le rallumer");
    }

    // --- Ce qui se lit dans le registre ---

    internal static IEnumerable<PointSecurite> DuRegistre(SourcesRegistre sources)
    {
        object? Valeur(string cle, string nom)
        {
            using var k = sources.Machine.OpenSubKey(cle);
            return k?.GetValue(nom);
        }
        var gestion = new GestionnaireReglages(sources);
        bool EnPlace(string id) => gestion.EstApplique(CatalogueReglages.Tous.First(r => r.Id == id));
        PointSecurite Selon(string id, string nom, string bon, string manque) =>
            EnPlace(id) ? new(nom, Niveau.Bon, bon) : new(nom, Niveau.Alerte, manque, Reglage: id);

        yield return Selon("sec-autorisation", "Contrôle de compte", "Windows demande avant tout geste d'administrateur.",
            "Affaibli : un programme peut devenir administrateur sans que tu le voies.");
        yield return Valeur(@"SOFTWARE\Policies\Microsoft\Windows\System", "EnableSmartScreen") is 0
                || Valeur(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer", "SmartScreenEnabled") is string s && s.Equals("Off", StringComparison.OrdinalIgnoreCase)
            ? new("SmartScreen", Niveau.Alerte, "Coupé : un programme téléchargé et inconnu s'ouvre sans avertissement.", "windowsdefender://appbrowser", "Le rallumer")
            : new("SmartScreen", Niveau.Bon, "Prévient avant d'ouvrir un programme inconnu.");
        yield return Valeur(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled") is 1
            ? DemarrageSecurise(Valeur(@"SYSTEM\CurrentControlSet\Control\SecureBoot\Servicing", "UEFICA2023Status") as string)
            : new("Démarrage sécurisé", Niveau.Information, "Coupé. Il se rallume dans le BIOS (Secure Boot) ; certains jeux en ligne l'exigent aussi.");
        yield return Selon("sec-lsa", "Identifiants en mémoire", "Le programme qui garde tes mots de passe ouverts est protégé (LSA).", "Un pirate entré sur ce PC pourrait lire tes mots de passe en mémoire.");
        yield return Selon("sec-pilotes", "Pilotes vulnérables", "Windows refuse ceux dont les failles sont connues.", "La liste de refus est coupée : un rançongiciel peut s'en servir pour éteindre l'antivirus.");

        // Ceux-là vont bien partout, sauf quand quelqu'un y a touché : ils ne se montrent que dans ce cas.
        if (!EnPlace("sec-wdigest"))
            yield return Selon("sec-wdigest", "Mots de passe en clair", "", "Windows garde ton mot de passe lisible en mémoire. Ce réglage ne s'allume pas tout seul : cherche quel programme l'a fait.");
        if (!EnPlace("sec-processeur"))
            yield return Selon("sec-processeur", "Protections du processeur", "", "Coupées, sans doute par un « accélérateur » (Spectre et Meltdown).");
        if (!EnPlace("sec-installations"))
            yield return Selon("sec-installations", "Installations en administrateur", "", "Tout fichier .msi s'installe avec tous les droits, sans demander.");
        if (Valeur(@"SYSTEM\CurrentControlSet\Control\Session Manager\kernel", "DisableExceptionChainValidation") is 1)
            yield return new("Protection contre l'exploitation (SEHOP)", Niveau.Alerte, "Coupée. Elle arrête une façon classique de détourner un vieux programme.", "windowsdefender://exploitprotection", "La rallumer");
        if (!EnPlace("sec-smb1"))
            yield return Selon("sec-smb1", "Partage réseau SMB 1", "", "Allumé : la porte d'entrée de WannaCry.");
        else if (Valeur(@"SYSTEM\CurrentControlSet\Services\mrxsmb10", "Start") is int debut && debut != 4)
            yield return new("Partage réseau SMB 1", Niveau.Alerte, "Installé : la porte d'entrée de WannaCry. Décoche « Support de partage de fichiers SMB 1.0/CIFS », sauf si un très vieux disque réseau en dépend.",
                Path.Combine(Environment.SystemDirectory, "OptionalFeatures.exe"), "Fonctionnalités de Windows");

        yield return Valeur(@"SYSTEM\CurrentControlSet\Control\Terminal Server", "fDenyTSConnections") is not 0
            ? new("Bureau à distance", Niveau.Bon, "Fermé : personne ne peut ouvrir de session sur ce PC depuis ailleurs.")
            : !EnPlace("sec-bureau") ? Selon("sec-bureau", "Bureau à distance", "", "Ouvert, et l'écran de connexion s'affiche avant le mot de passe.")
            : new("Bureau à distance", Niveau.Information, "Ouvert. Si tu ne t'en sers pas, ferme-le.", "ms-settings:remotedesktop", "Le fermer");

        if (PointsDeRestauration(Valeur(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore", "RPSessionInterval"),
                Valeur(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore", "DisableSR"),
                Valeur(@"SOFTWARE\Policies\Microsoft\Windows NT\SystemRestore", "DisableSR")) is { } restauration)
            yield return restauration;

        const string Ouverture = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon";
        if (Valeur(Ouverture, "AutoAdminLogon") is "1" or 1)
        {
            var outil = Path.Combine(Environment.SystemDirectory, "netplwiz.exe");
            yield return Valeur(Ouverture, "DefaultPassword") is string { Length: > 0 }
                ? new("Ouverture de session automatique", Niveau.Alerte, "Ton mot de passe Windows est écrit en clair dans le registre, lisible par n'importe quel programme.", outil, "Comptes d'utilisateurs")
                : new("Ouverture de session automatique", Niveau.Information, "Le PC s'ouvre sans mot de passe : quiconque l'allume est chez toi.", outil, "Comptes d'utilisateurs");
        }
    }

    /// <summary>
    /// La protection du système, d'où viennent les points de restauration : Windows en crée avant une mise à jour ou un
    /// pilote, Hygie aussi avant de toucher au système. RPSessionInterval vaut 0 quand elle est coupée sur tous les
    /// disques ; une stratégie peut aussi l'interdire. Rien d'écrit : Windows ne le dit pas, le point ne s'affiche pas.
    /// </summary>
    internal static PointSecurite? PointsDeRestauration(object? intervalle, object? coupee, object? interdite)
    {
        const string Nom = Restauration;
        var outil = Path.Combine(Environment.SystemDirectory, "SystemPropertiesProtection.exe");
        if (interdite is 1)
            return new(Nom, Niveau.Alerte, "Interdits par une stratégie : Windows ne peut plus revenir en arrière après une installation qui tourne mal. Une règle d'entreprise, ou un outil de « débridage ».");
        if (coupee is 1 || intervalle is 0)
            return new(Nom, Niveau.Alerte, "Coupés : ni Windows ni Hygie ne peuvent plus revenir en arrière après une mise à jour ou un pilote qui tourne mal. Allume la protection du disque système (quelques Go suffisent).", outil, "Protection du système");
        return intervalle is int ? new(Nom, Niveau.Bon, "Windows en crée avant les mises à jour et les pilotes ; Hygie aussi, avant de toucher au système.") : null;
    }

    /// <summary>
    /// Les certificats de 2011 ont expiré en 2026. Le PC démarre toujours, mais ne reçoit plus les corrections du démarrage
    /// tant que Windows n'a pas posé ceux de 2023. Rien d'écrit : un Windows trop ancien pour le dire.
    /// </summary>
    internal static PointSecurite DemarrageSecurise(string? renouvellement) => renouvellement is null or "Updated"
        ? new("Démarrage sécurisé", Niveau.Bon, "Le PC refuse de démarrer sur un système trafiqué.")
        : new("Démarrage sécurisé", Niveau.Information, "Allumé, mais avec les certificats de 2011, arrivés à expiration en 2026. Le PC démarre normalement ; il lui manquera les prochaines corrections du démarrage. "
            + "Windows Update pose les nouveaux de lui-même, parfois après une mise à jour du BIOS : regarde si le fabricant du PC en propose une.", WindowsUpdate, "Windows Update");

    private static PointSecurite IsolationDuNoyau()
    {
        using var recherche = new ManagementObjectSearcher(@"root\Microsoft\Windows\DeviceGuard", "SELECT SecurityServicesRunning FROM Win32_DeviceGuard");
        return recherche.Get().Cast<ManagementObject>().SelectMany(o => o["SecurityServicesRunning"] as uint[] ?? []).Contains(2u)
            ? new("Isolation du noyau", Niveau.Bon, "L'intégrité de la mémoire veille : un pilote piégé n'entre pas dans le cœur de Windows.")
            : new("Isolation du noyau", Niveau.Information, "Éteinte. Elle protège le cœur de Windows contre les pilotes piégés ; sur un PC ancien, elle coûte quelques images par seconde en jeu. Windows dit si un pilote l'empêche.",
                "windowsdefender://coreisolation", "L'allumer");
    }

    private static PointSecurite Chiffrement()
    {
        var lecteur = Path.GetPathRoot(Environment.SystemDirectory)!;
        return Sauvegarde.Volumes.EstChiffre(lecteur) == true
            ? new("Chiffrement du disque", Niveau.Bon, $"{lecteur[..2]} est chiffré. Sauvegarde, « Clé du disque », dit si sa clé de récupération est à l'abri.")
            : new("Chiffrement du disque", Niveau.Information, $"{lecteur[..2]} n'est pas chiffré : qui emporte le PC ou son disque lit tout. Utile d'abord sur un portable ; la clé de récupération se garde ailleurs.",
                "ms-settings:deviceencryption", "Voir dans Windows");
    }

    /// <summary>Administrateur (-500) et Invité (-501), que Windows éteint à l'installation.</summary>
    private static PointSecurite ComptesDOrigine()
    {
        using var recherche = new ManagementObjectSearcher("SELECT Name, SID, Disabled FROM Win32_UserAccount WHERE LocalAccount = TRUE");
        var actifs = recherche.Get().Cast<ManagementObject>()
            .Where(c => c["Disabled"] is false && c["SID"] is string sid && (sid.EndsWith("-500", StringComparison.Ordinal) || sid.EndsWith("-501", StringComparison.Ordinal)))
            .Select(c => c["Name"] as string).ToList();
        return actifs.Count == 0 ? new("Comptes d'origine", Niveau.Bon, "Administrateur et Invité, que tout le monde connaît, sont éteints.")
            : new("Comptes d'origine", Niveau.Alerte, $"Allumé : {string.Join(" et ", actifs)}. Connu de tous, il sert de cible. Dans un terminal administrateur : net user \"{actifs[0]}\" /active:no");
    }

    // --- Mises à jour ---

    private static DateTime? DernierCorrectif()
    {
        using var recherche = new ManagementObjectSearcher("SELECT InstalledOn FROM Win32_QuickFixEngineering");
        return recherche.Get().Cast<ManagementObject>().Select(q => Date(q["InstalledOn"] as string)).Max();
    }

    private static DateTime? PauseJusquau(SourcesRegistre sources)
    {
        using var cle = sources.Machine.OpenSubKey(@"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings");
        return Date(cle?.GetValue("PauseUpdatesExpiryTime") as string);
    }

    private static DateTime? Date(string? texte) => DateTime.TryParse(texte, CultureInfo.InvariantCulture, out var date) ? date : null;

    /// <summary>Microsoft corrige Windows le deuxième mardi du mois : au-delà de quarante-cinq jours, un mois a été manqué.</summary>
    internal static PointSecurite Correctifs(DateTime? dernier, DateTime? pause, DateTime maintenant)
    {
        const string Nom = "Mises à jour de Windows";
        var francais = CultureInfo.GetCultureInfo("fr-FR");
        if (pause > maintenant.AddDays(2))
            return new(Nom, Niveau.Alerte, $"En pause jusqu'au {pause.Value.ToString("d MMMM", francais)}. Les failles publiées d'ici là resteront ouvertes.", WindowsUpdate, "Les reprendre");
        return dernier is not { } date ? new(Nom, Niveau.Information, "Windows ne dit pas quand il a été corrigé.", WindowsUpdate, "Windows Update")
            : (maintenant - date).TotalDays > 45 ? new(Nom, Niveau.Alerte, $"Dernier correctif le {date.ToString("d MMMM yyyy", francais)} : il en manque au moins un.", WindowsUpdate, "Windows Update")
            : new(Nom, Niveau.Bon, $"Dernier correctif le {date.ToString("d MMMM", francais)}.");
    }

    [DllImport("kernel32.dll")]
    private static extern int GetSystemDEPPolicy();
}
