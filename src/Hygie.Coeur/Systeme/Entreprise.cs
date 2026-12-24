using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Securite;

namespace Hygie.Coeur.Systeme;

/// <summary>
/// Un PC géré par une entreprise ou une école. Ses réglages lui reviennent, et ce qu'Hygie changerait serait remis dans
/// l'heure : elle le dit au lieu de le proposer, et se tait sur ce qui n'est pas du ressort de l'utilisateur.
/// </summary>
public static class Entreprise
{
    public const string Mention = "Réglé par ton entreprise";

    private static readonly Lazy<string> Lue = new(() =>
    {
        try { return Lire(Registry.LocalMachine, Domaine); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException) { return ""; }
    });

    /// <summary>Pour les essais et la démonstration.</summary>
    public static string? NomImpose { get; set; }

    /// <summary>Le domaine de l'organisation, ou « une organisation » ; vide sur un PC personnel.</summary>
    public static string Nom => NomImpose ?? Lue.Value;

    public static bool Gere => Nom.Length > 0;

    internal static string Lire(RegistryKey machine, Func<string> domaine) => Organisation(machine) is { Length: > 0 } lien ? lien : domaine();

    /// <summary>
    /// Trois traces : le déploiement automatique (Autopilot), l'inscription à une gestion à distance, le compte de
    /// l'organisation. Un compte de travail seulement ajouté à un PC personnel n'en laisse aucune.
    /// </summary>
    internal static string Organisation(RegistryKey machine)
    {
        using (var autopilot = machine.OpenSubKey(@"SOFTWARE\Microsoft\Provisioning\Diagnostics\Autopilot"))
            if (autopilot?.GetValue("CloudAssignedTenantDomain") is string { Length: > 0 } domaine)
                return domaine;
        using (var inscriptions = machine.OpenSubKey(@"SOFTWARE\Microsoft\Enrollments"))
            foreach (var nom in inscriptions?.GetSubKeyNames() ?? [])
            {
                using var i = inscriptions!.OpenSubKey(nom);
                if (i?.GetValue("ProviderID") is "MS DM Server" && i.GetValue("EnrollmentState") is 1)
                    return i.GetValue("UPN") is string { Length: > 0 } compte && compte.Contains('@') ? compte[(compte.IndexOf('@') + 1)..] : "une organisation";
            }
        using (var liens = machine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\CloudDomainJoin\JoinInfo"))
            foreach (var nom in liens?.GetSubKeyNames() ?? [])
            {
                using var l = liens!.OpenSubKey(nom);
                if (l?.GetValue("UserEmail") is string compte && compte.Contains('@'))
                    return compte[(compte.IndexOf('@') + 1)..];
            }
        return "";
    }

    /// <summary>Le réseau d'entreprise à l'ancienne (Active Directory) ; vide sans.</summary>
    internal static string Domaine()
    {
        const int DansUnDomaine = 3;
        if (NetGetJoinInformation(null, out var nom, out int etat) != 0)
            return "";
        try { return etat == DansUnDomaine ? Marshal.PtrToStringUni(nom) is { Length: > 0 } d ? d : "une organisation" : ""; }
        finally { _ = NetApiBufferFree(nom); }
    }

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetGetJoinInformation(string? serveur, out IntPtr nom, out int etat);

    [DllImport("netapi32.dll")]
    private static extern int NetApiBufferFree(IntPtr tampon);

    // --- Ce que l'organisation règle ---

    private const string Politiques = @"SOFTWARE\Policies\Microsoft\Windows\", Contenus = Politiques + "CloudContent", Gestion = @"SOFTWARE\Microsoft\PolicyManager\current\device\";
    private const string Defender = @"SOFTWARE\Policies\Microsoft\Windows Defender";

    /// <summary>
    /// Les stratégies qui l'emportent sur un réglage : une valeur posée par une stratégie de groupe, ou, sous
    /// « PolicyManager », par une gestion à distance, qui signe alors d'un « _ProviderSet ».
    /// </summary>
    private static readonly Dictionary<string, (string Cle, string Nom)[]> Strategies = new()
    {
        ["pub-menu"] = [(Politiques + "Explorer", "HideRecommendedSection"), (Contenus, "DisableWindowsConsumerFeatures")],
        ["pub-installations"] = [(Contenus, "DisableWindowsConsumerFeatures"), (Gestion + "Experience", "AllowWindowsConsumerFeatures")],
        ["pub-conseils"] = [(Contenus, "DisableSoftLanding"), (Contenus, "DisableWindowsConsumerFeatures"), (Gestion + "Experience", "AllowWindowsTips")],
        ["pub-verrouillage"] = [(Contenus, "DisableWindowsSpotlightFeatures"), (Contenus, "ConfigureWindowsSpotlight"), (Gestion + "Experience", "AllowWindowsSpotlight")],
        ["pub-parametres"] = [(Contenus, "DisableWindowsSpotlightOnSettings"), (Contenus, "DisableWindowsConsumerFeatures")],
        ["pub-recherche"] = [(Politiques + "Windows Search", "EnableDynamicContentInWSB"), (Gestion + "Search", "AllowSearchHighlights")],
        ["pub-identifiant"] = [(Politiques + "AdvertisingInfo", "DisabledByGroupPolicy")],
        ["tel-minimum"] = [(Gestion + "System", "AllowTelemetry")],
        ["tel-personnalisation"] = [(Contenus, "DisableTailoredExperiencesWithDiagnosticData")],
        ["tel-avis"] = [(Politiques + "DataCollection", "DoNotShowFeedbackNotifications")],
        ["stockage"] = [(Politiques + "StorageSense", "AllowStorageSenseGlobal"), (Gestion + "Storage", "AllowStorageSenseGlobal")],
        ["jeu-enregistrement"] = [(Politiques + "GameDVR", "AllowGameDVR"), (Gestion + "ApplicationManagement", "AllowGameDVR")],
        ["sec-lsa"] = [(Politiques + "System", "RunAsPPL")],
        ["sec-bureau"] = [(@"SOFTWARE\Policies\Microsoft\Windows NT\Terminal Services", "UserAuthentication")],
        ["pua"] = [(Defender, "PUAProtection"), (Gestion + "Defender", "PUAProtection")],
        ["reseau"] = [(Defender + @"\Windows Defender Exploit Guard\Network Protection", "EnableNetworkProtection"), (Gestion + "Defender", "EnableNetworkProtection")],
        ["regles"] = [(Defender + @"\Windows Defender Exploit Guard\ASR", "ExploitGuard_ASR_Rules"), (Gestion + "Defender", "AttackSurfaceReductionRules")],
    };

    /// <param name="lire">Valeur de registre : machine ou utilisateur, clé, nom.</param>
    internal static bool Impose(string id, IEnumerable<ValeurReglage> valeurs, Func<bool, string, string, object?> lire) =>
        // Le réglage est lui-même une stratégie : quelqu'un l'a posée. Windows en écrit quelques-unes d'origine, qui ne disent rien.
        valeurs.Any(v => v.Cle.Contains(@"\Policies\", StringComparison.OrdinalIgnoreCase) && lire(v.Machine, v.Cle, v.Nom) is { } posee && !Equals(posee, v.Origine))
        || Strategies.TryGetValue(id, out var strategies) && strategies.Any(s => s.Cle.StartsWith(Gestion, StringComparison.Ordinal)
            ? lire(true, s.Cle, s.Nom + "_ProviderSet") is 1
            : lire(true, s.Cle, s.Nom) is not null || lire(false, s.Cle, s.Nom) is not null);

    /// <summary>Ce réglage revient à l'organisation. Toujours faux sur un PC personnel : une stratégie y vient d'un outil, et peut se défaire.</summary>
    public static bool Impose(string id, IEnumerable<ValeurReglage> valeurs)
    {
        if (!Gere)
            return false;
        try
        {
            return Impose(id, valeurs, (machine, cle, nom) =>
            {
                using var ouverte = (machine ? Registry.LocalMachine : Registry.CurrentUser).OpenSubKey(cle);
                return ouverte?.GetValue(nom);
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException) { return false; }
    }

    /// <summary>Une protection qui manque sur un PC géré : celle que l'organisation a réglée n'est pas une alerte, l'autre se signale.</summary>
    internal static PointSecurite Adapter(PointSecurite point, Func<string, bool> impose)
    {
        if (point.Niveau != Niveau.Alerte)
            return point;
        bool reglee = point.Reglage.Length > 0 ? impose(point.Reglage) : point.Nom == ProtectionsWindows.Restauration && point.Lien.Length == 0;
        return reglee ? point with { Niveau = Niveau.Information, Detail = $"{Mention}. {point.Detail}", Libelle = "", Reglage = "" }
            : point with { Detail = $"{point.Detail} Ton entreprise gère ce PC : signale-le-lui." };
    }

    // --- Ce qu'elle rend inutile de conseiller ---

    /// <summary>Copier les documents de l'entreprise sur son propre disque, ou retoucher ce qu'elle distribue : ce n'est pas à Hygie de le conseiller.</summary>
    private static readonly string[] Jamais = ["sauvegarde", "partage-maj", "restauration"];

    /// <summary>Ceux-là demandent un administrateur, que l'utilisateur n'est pas.</summary>
    private static readonly string[] SansDroits = [Suggestions.Examen.ProgrammesOublies, Suggestions.Examen.AnciensPilotes];

    internal static bool HorsDePortee(string suggestion, bool gere, bool admin) => gere && (Jamais.Contains(suggestion) || !admin && SansDroits.Contains(suggestion));
}
