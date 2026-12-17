using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.CSharp.RuntimeBinder;
using Microsoft.Win32;
using Hygie.Coeur.Demarrage;
using Hygie.Coeur.Registre;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Securite;

/// <summary>Un endroit par lequel un programme sans droits deviendrait administrateur.</summary>
/// <param name="Chemin">Fichier ou dossier à montrer ; nul s'il n'y en a pas.</param>
public sealed record PointFaible(string Titre, string Detail, string Conseil, string? Chemin = null)
{
    /// <summary>Hygie administrateur peut fermer cette porte elle-même.</summary>
    public bool Reparable { get; init; }

    /// <summary>Le programme n'existe plus : c'est le service ou la tâche qu'il faut retirer, dans la page Démarrage.</summary>
    public bool Disparu { get; init; }
}

/// <summary>
/// Cherche ce qui tourne avec les droits d'administrateur, ou du système, tout en restant modifiable par n'importe quel
/// programme : il suffit alors de le remplacer pour prendre ces droits, sans que Windows ne demande rien.
/// </summary>
public static class PointsFaibles
{
    private const string Ailleurs = "Réinstalle ce logiciel dans Program Files, mets-le à jour, ou désinstalle-le s'il ne sert plus.";

    public static IReadOnlyList<PointFaible> Chercher() =>
        [.. Services(Registry.LocalMachine, ServicesTiers.ReglableParTous), .. Taches(), .. DuPath(Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.Machine) ?? ""), .. Variables(Registry.CurrentUser)];

    // --- Services et pilotes ---

    /// <param name="reglable">Vrai si tous les comptes peuvent changer ce service, d'après le gestionnaire de services.</param>
    internal static IEnumerable<PointFaible> Services(RegistryKey machine, Func<string, bool>? reglable = null)
    {
        using var services = machine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
        foreach (var nom in services?.GetSubKeyNames() ?? [])
        {
            using var cle = Ouvrir(services!, nom);
            if (cle?.GetValue("ImagePath") is not string image || cle.GetValue("Type") is not int type || cle.GetValue("Start") is not int debut)
                continue;
            bool pilote = (type & 0x30) == 0;
            var genre = pilote ? "Pilote" : "Service";
            var affiche = cle.GetValue("DisplayName") is string d && !d.StartsWith('@') ? d : nom;
            // Même désactivé, ou sous un compte ordinaire : qui peut le régler peut aussi changer cela.
            if (OuverteATous(cle) || reglable?.Invoke(nom) == true)
                yield return new($"{genre} que tout programme peut régler : {affiche}", "N'importe quel programme peut lui faire lancer autre chose, avec les droits du système.",
                    "Mets ce logiciel à jour, ou désinstalle-le s'il ne sert plus : c'est à son installateur de fermer cette porte.");
            // Désactivé (4), il ne se lance pas.
            if (debut > 3)
                continue;
            // Sous un compte ordinaire, le remplacer n'apporte aucun droit.
            if (!pilote && cle.GetValue("ObjectName") is string compte && compte.Contains('\\') && !compte.StartsWith("NT ", StringComparison.OrdinalIgnoreCase))
                continue;
            var commande = LigneCommande.DeService(image, pilote);
            if (!pilote && SansGuillemets(commande).FirstOrDefault(i => File.Exists(i) || Emplacement.PeutNaitre(i)) is { } intrus)
                yield return new($"Chemin sans guillemets : {affiche}", File.Exists(intrus) ? $"Windows lance {intrus} à la place du bon programme, avec les droits du système. Fais analyser ce fichier par ton antivirus."
                    : $"Windows essaie d'abord {intrus}, qui n'existe pas et que n'importe quel programme peut créer. Il tournerait avec les droits du système.",
                    Ailleurs, Path.GetDirectoryName(intrus));
            const string Droits = "tourne avec les droits du système";
            if ((pilote ? commande : LigneCommande.Executable(commande)) is { } programme)
            {
                foreach (var vu in Juger($"{genre} remplaçable : {affiche}", programme, Droits))
                    yield return vu;
                if (!pilote)
                    foreach (var vu in Scripts($"Script remplaçable, lancé par le service {affiche}", programme, commande, Droits))
                        yield return vu;
            }
            // svchost.exe charge la bibliothèque nommée là ; NSSM, un lanceur courant, y note le vrai programme.
            using var parametres = pilote ? null : Ouvrir(cle, "Parameters");
            foreach (var valeur in new[] { "ServiceDll", "Application" })
                if (parametres?.GetValue(valeur) is string { Length: > 0 } charge)
                    foreach (var vu in Juger($"{genre} remplaçable : {affiche}", Environment.ExpandEnvironmentVariables(charge.Trim('"')), Droits))
                        yield return vu;
        }
    }

    /// <summary>Remplaçable aujourd'hui, ou disparu d'un endroit où n'importe qui peut le remettre.</summary>
    /// <param name="droits">« tourne avec les droits du système »…</param>
    private static IEnumerable<PointFaible> Juger(string titre, string programme, string droits)
    {
        if (!Path.IsPathFullyQualified(programme))
            yield break;
        if (Emplacement.EstRemplacable(programme))
            yield return new(titre, $"{programme} {droits}, et n'importe quel programme peut le remplacer.", Conseil(programme), programme) { Reparable = Emplacement.PeutReprendre(programme) };
        else if (NettoyageRegistre.CibleAbsente(programme) && Emplacement.PeutNaitre(programme))
            yield return new(titre.Replace("remplaçable", "sans programme", StringComparison.Ordinal), $"{programme} n'existe plus, et n'importe quel programme peut prendre sa place. Windows le lancera : il {droits}.",
                "Reste d'une désinstallation : retire-le dans la page Démarrage.") { Disparu = true };
    }

    /// <summary>PowerShell ou Python sont bien gardés ; le script qu'on leur donne l'est rarement.</summary>
    internal static IEnumerable<PointFaible> Scripts(string titre, string programme, string commande, string droits) => !ARecognaitre.EstInterprete(programme) ? []
        : ARecognaitre.Fichiers(commande).Distinct(StringComparer.OrdinalIgnoreCase).Where(Emplacement.EstRemplacable)
            .Select(f => new PointFaible(titre, $"{f} {droits}, et n'importe quel programme peut en changer le contenu.", ConseilScript(f), f) { Reparable = Emplacement.PeutReprendre(f) });

    private static string ConseilScript(string script) => Emplacement.PeutReprendre(script) ? Conseil(script)
        : "Range ce script dans un dossier où seul un administrateur écrit, comme Program Files, ou retire-lui ses droits d'administrateur s'il n'en a pas besoin.";

    private static bool OuverteATous(RegistryKey cle)
    {
        const RegistryRights Changer = RegistryRights.SetValue | RegistryRights.ChangePermissions | RegistryRights.TakeOwnership;
        try
        {
            return cle.GetAccessControl(AccessControlSections.Access).GetAccessRules(true, true, typeof(SecurityIdentifier)).OfType<RegistryAccessRule>()
                .Any(r => r.AccessControlType == AccessControlType.Allow && !r.PropagationFlags.HasFlag(PropagationFlags.InheritOnly) && (r.RegistryRights & Changer) != 0
                    && Emplacement.EstToutLeMonde((SecurityIdentifier)r.IdentityReference));
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException or InvalidOperationException) { return false; }
    }

    internal static RegistryKey? Ouvrir(RegistryKey parent, string nom)
    {
        try { return parent.OpenSubKey(nom); }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return null; }
    }

    /// <summary>« C:\Mes outils\a.exe -x » sans guillemets : Windows essaie « C:\Mes.exe » avant le bon.</summary>
    internal static IEnumerable<string> SansGuillemets(string commande)
    {
        int fin = commande.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (commande.StartsWith('"') || fin < 0)
            yield break;
        var programme = commande[..fin];
        for (int i = programme.IndexOf(' '); i >= 0; i = programme.IndexOf(' ', i + 1))
            yield return programme[..i] + ".exe";
    }

    private static string Conseil(string programme) => Emplacement.PeutReprendre(programme)
        ? "« Réparer » rend ces fichiers aux seuls administrateurs. Le logiciel marche comme avant ; sa prochaine mise à jour peut rouvrir la porte." : Ailleurs;

    // --- Tâches planifiées ---

    private static List<PointFaible> Taches()
    {
        var vues = new List<PointFaible>();
        TachesPlanifiees.Parcourir(tache =>
        {
            try
            {
                dynamic definition = tache.Definition;
                string compte = definition.Principal.UserId ?? "";
                bool systeme = compte.Equals("S-1-5-18", StringComparison.Ordinal) || compte.Split('\\')[^1].ToUpperInvariant() is "SYSTEM" or "SYSTÈME";
                if (!(bool)tache.Enabled || !systeme && (int)definition.Principal.RunLevel != 1)
                    return;
                foreach (dynamic action in definition.Actions)
                {
                    if ((int)action.Type != 0)
                        continue;
                    vues.AddRange(DeTache((string)tache.Name, Environment.ExpandEnvironmentVariables(((string)action.Path).Trim('"')), (string?)action.Arguments ?? ""));
                }
            }
            catch (Exception e) when (e is COMException or UnauthorizedAccessException or RuntimeBinderException or ArgumentException) { }
        });
        return vues;
    }

    internal static IEnumerable<PointFaible> DeTache(string nom, string programme, string arguments)
    {
        const string Droits = "se lance en administrateur sans rien demander";
        if (LigneCommande.Resoudre(programme) is not { } complet)
            return [];
        return Juger($"Tâche remplaçable : {nom}", complet, Droits).Concat(Scripts($"Script remplaçable, lancé par la tâche {nom}", complet, $"\"{programme}\" {arguments}", Droits));
    }

    // --- Dossiers où Windows cherche ses programmes ---

    internal static IEnumerable<PointFaible> DuPath(string path) => path.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(Environment.ExpandEnvironmentVariables).Distinct(StringComparer.OrdinalIgnoreCase).Where(Emplacement.AccueilleDesFichiers)
        .Select(d => new PointFaible($"Dossier ouvert dans le PATH : {d}",
            "Windows y cherche des programmes pour tous les comptes, services compris, et n'importe quel programme peut y en déposer un.",
            "Retire-le du PATH de la machine, et remets-le au besoin dans celui de ton compte : cherche « variables d'environnement » dans le menu Démarrer.", d));

    // --- Variables ---

    /// <summary>Seules celles qui désignent un fichier à charger : les autres DOTNET_ sont de simples réglages de confort.</summary>
    private static readonly string[] Chargent = ["PROFILER_PATH", "STARTUP_HOOKS", "ADDITIONAL_DEPS", "SHARED_STORE"];

    internal static IEnumerable<PointFaible> Variables(RegistryKey utilisateur)
    {
        using var cle = utilisateur.OpenSubKey("Environment");
        foreach (var nom in (cle?.GetValueNames() ?? []).Where(n => VariablesPiegees.EstPiegeuse(n) && Chargent.Any(m => n.Contains(m, StringComparison.OrdinalIgnoreCase))))
            yield return new($"Variable à risque : {nom}", $"Elle fait charger un fichier par tous les programmes .NET, ceux ouverts en administrateur compris : {cle!.GetValue(nom)}",
                "Si tu ne l'as pas posée pour développer, retire-la : cherche « variables d'environnement » dans le menu Démarrer.");
    }
}
