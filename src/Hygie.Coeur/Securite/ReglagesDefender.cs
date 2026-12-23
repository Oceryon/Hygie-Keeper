using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Securite;

/// <summary>Une protection de Microsoft Defender, éteinte d'origine, que Windows ne propose pas toujours dans ses pages.</summary>
public sealed record ReglageDefender(string Id, string Nom, string Description);

/// <summary>
/// Réglages documentés de Microsoft Defender, lus et écrits par sa propre interface. Sans effet, donc jamais proposés, quand
/// un autre antivirus protège le PC.
/// </summary>
public static class ReglagesDefender
{
    private const string Espace = @"root\Microsoft\Windows\Defender", Classe = "MSFT_MpPreference";

    /// <summary>
    /// Règles de réduction de la surface d'attaque, parmi celles qui gênent le moins : pilotes vulnérables, lecture des mots
    /// de passe en mémoire, programmes reçus par courrier, programmes lancés par Outlook ou Teams.
    /// </summary>
    internal static readonly string[] Regles =
    [
        "56a863a9-875e-4185-98a7-b882c64b5ce5", "9e6c4e1f-7d60-472f-ba1a-a39ef669e4b2",
        "be9ba2d9-53ea-4cdc-84e5-9b1eeee46550", "26190899-1602-49e8-8b27-eb1d0a1ce869",
    ];

    public static IReadOnlyList<ReglageDefender> Tous { get; } =
    [
        new("pua", "Logiciels indésirables bloqués",
            "Defender arrête aussi ce qui n'est pas un virus : barres d'outils, faux optimiseurs, mineurs de cryptomonnaie, installateurs qui en posent d'autres."),
        new("reseau", "Sites et serveurs dangereux bloqués, pour tous les programmes",
            "SmartScreen ne protège que le navigateur Edge. Ici, aucun programme ne peut joindre une adresse connue pour piéger, escroquer ou piloter un virus."),
        new("regles", "Techniques d'attaque bloquées",
            "Quatre règles de Defender : pas de pilote vulnérable déposé, pas de lecture des mots de passe en mémoire, pas de programme lancé depuis un courrier, rien de lancé par Outlook ou Teams."),
    ];

    /// <summary>Ce qui est en place, par identifiant.</summary>
    /// <exception cref="InvalidOperationException">Defender ne répond pas.</exception>
    public static IReadOnlyDictionary<string, bool> Lire()
    {
        try
        {
            using var recherche = new ManagementObjectSearcher(Espace, $"SELECT * FROM {Classe}");
            foreach (ManagementObject p in recherche.Get())
                using (p)
                    return Interpreter(Nombre(p["PUAProtection"]), Nombre(p["EnableNetworkProtection"]), p["AttackSurfaceReductionRules_Ids"] as string[], p["AttackSurfaceReductionRules_Actions"] as byte[]);
            throw new InvalidOperationException("Microsoft Defender ne donne pas ses réglages.");
        }
        catch (Exception e) when (e is ManagementException or COMException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"Microsoft Defender ne donne pas ses réglages : {e.Message.Trim()}", e);
        }

        static int Nombre(object? valeur) => Convert.ToInt32(valeur, CultureInfo.InvariantCulture);
    }

    /// <summary>Dossiers, fichiers, programmes et extensions que Defender ne regarde pas. Windows ne les dit qu'à un administrateur.</summary>
    internal static IEnumerable<string> Exclusions()
    {
        using var recherche = new ManagementObjectSearcher(Espace, $"SELECT * FROM {Classe}");
        foreach (ManagementObject p in recherche.Get())
            using (p)
                foreach (var nom in new[] { "ExclusionPath", "ExclusionProcess", "ExclusionExtension" })
                    foreach (var valeur in p[nom] as string[] ?? [])
                        yield return valeur;
    }

    /// <summary>Vrai si Windows empêche un programme, même administrateur, d'éteindre Defender ; nul s'il ne le dit pas.</summary>
    internal static bool? EstInviolable()
    {
        using var recherche = new ManagementObjectSearcher(Espace, "SELECT IsTamperProtected FROM MSFT_MpComputerStatus");
        foreach (ManagementObject p in recherche.Get())
            using (p)
                return p["IsTamperProtected"] as bool?;
        return null;
    }

    /// <summary>Defender protège lui-même ce PC. Faux aussi quand il ne répond pas : son service est alors arrêté.</summary>
    internal static bool EstActif()
    {
        using var recherche = new ManagementObjectSearcher(Espace, "SELECT AMRunningMode, AntivirusEnabled FROM MSFT_MpComputerStatus");
        foreach (ManagementObject p in recherche.Get())
            using (p)
                return p["AntivirusEnabled"] is true && "Normal".Equals(p["AMRunningMode"] as string, StringComparison.OrdinalIgnoreCase);
        return false;
    }

    /// <summary>1 bloque ; 2 ne fait qu'écrire dans un journal, et ne protège donc de rien.</summary>
    internal static Dictionary<string, bool> Interpreter(int indesirables, int reseau, string[]? regles, byte[]? actions)
    {
        var posees = (regles ?? []).Zip(actions ?? []).Where(r => r.Second == 1).Select(r => r.First).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new() { ["pua"] = indesirables == 1, ["reseau"] = reseau == 1, ["regles"] = Regles.All(posees.Contains) };
    }

    /// <summary>Allume ou éteint, puis relit : une entreprise ou un autre outil peut imposer le contraire.</summary>
    /// <exception cref="InvalidOperationException">Windows a refusé, ou n'a rien changé.</exception>
    public static void Regler(string id, bool allumer)
    {
        Suivi.Noter("réglage de Windows", $"Defender, {id} : {(allumer ? "allumé" : "éteint")}");
        try
        {
            using var classe = new ManagementClass(Espace, Classe, null);
            var geste = id != "regles" ? "Set" : allumer ? "Add" : "Remove";
            using var demande = classe.GetMethodParameters(geste);
            var marche = (byte)(allumer ? 1 : 0);
            if (id == "pua")
                demande["PUAProtection"] = marche;
            else if (id == "reseau")
                demande["EnableNetworkProtection"] = marche;
            else
            {
                demande["AttackSurfaceReductionRules_Ids"] = Regles;
                demande["AttackSurfaceReductionRules_Actions"] = Regles.Select(_ => marche).ToArray();
            }
            using var reponse = classe.InvokeMethod(geste, demande, null);
            if (reponse?["ReturnValue"] is { } code && Convert.ToInt64(code, CultureInfo.InvariantCulture) != 0)
                throw new InvalidOperationException($"Microsoft Defender a refusé (code {code}).");
        }
        catch (Exception e) when (e is ManagementException or COMException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"Microsoft Defender a refusé : {e.Message.Trim()}", e);
        }
        if (Lire().GetValueOrDefault(id) != allumer)
            throw new InvalidOperationException("Microsoft Defender n'a pas gardé ce réglage : une stratégie du PC impose sans doute le contraire.");
    }
}
