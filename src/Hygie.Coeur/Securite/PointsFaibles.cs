using System.Runtime.InteropServices;
using Microsoft.CSharp.RuntimeBinder;
using Microsoft.Win32;
using Hygie.Coeur.Demarrage;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Securite;

/// <summary>Un endroit par lequel un programme sans droits deviendrait administrateur.</summary>
/// <param name="Chemin">Fichier ou dossier à montrer ; nul s'il n'y en a pas.</param>
public sealed record PointFaible(string Titre, string Detail, string Conseil, string? Chemin = null)
{
    /// <summary>Hygie administrateur peut fermer cette porte elle-même.</summary>
    public bool Reparable { get; init; }
}

/// <summary>
/// Cherche ce qui tourne avec les droits d'administrateur, ou du système, tout en restant modifiable par n'importe quel
/// programme : il suffit alors de le remplacer pour prendre ces droits, sans que Windows ne demande rien.
/// </summary>
public static class PointsFaibles
{
    private const string Ailleurs = "Réinstalle ce logiciel dans Program Files, mets-le à jour, ou désinstalle-le s'il ne sert plus.";

    public static IReadOnlyList<PointFaible> Chercher() =>
        [.. Services(Registry.LocalMachine), .. Taches(), .. DuPath(Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.Machine) ?? ""), .. Variables(Registry.CurrentUser)];

    // --- Services et pilotes ---

    internal static IEnumerable<PointFaible> Services(RegistryKey machine)
    {
        using var services = machine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
        foreach (var nom in services?.GetSubKeyNames() ?? [])
        {
            using var cle = Ouvrir(services!, nom);
            // Désactivé (4), il ne se lance pas.
            if (cle?.GetValue("ImagePath") is not string image || cle.GetValue("Type") is not int type || cle.GetValue("Start") is not int debut || debut > 3)
                continue;
            bool pilote = (type & 0x30) == 0;
            // Sous un compte ordinaire, le remplacer n'apporte aucun droit.
            if (!pilote && cle.GetValue("ObjectName") is string compte && compte.Contains('\\') && !compte.StartsWith("NT ", StringComparison.OrdinalIgnoreCase))
                continue;
            var affiche = cle.GetValue("DisplayName") is string d && !d.StartsWith('@') ? d : nom;
            var commande = Complet(image, pilote);
            if (!pilote && SansGuillemets(commande).FirstOrDefault(PeutNaitre) is { } intrus)
                yield return new($"Chemin sans guillemets : {affiche}", $"Windows essaie d'abord {intrus}, qui n'existe pas et que n'importe quel programme peut créer. Il tournerait avec les droits du système.",
                    Ailleurs, Path.GetDirectoryName(intrus));
            var programme = pilote ? commande : LigneCommande.Executable(commande);
            if (programme is not null && Emplacement.EstRemplacable(programme))
                yield return new($"{(pilote ? "Pilote" : "Service")} remplaçable : {affiche}", $"{programme} tourne avec les droits du système, et n'importe quel programme peut le remplacer.", Conseil(programme), programme) { Reparable = Emplacement.PeutReprendre(programme) };
        }
    }

    internal static RegistryKey? Ouvrir(RegistryKey parent, string nom)
    {
        try { return parent.OpenSubKey(nom); }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return null; }
    }

    /// <summary>Les chemins de pilotes partent souvent du dossier de Windows, sans le dire.</summary>
    internal static string Complet(string image, bool pilote)
    {
        image = Environment.ExpandEnvironmentVariables(ServicesTiers.NormaliserChemin(image)).Trim();
        return pilote && !Path.IsPathFullyQualified(image) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), image.TrimStart('\\')) : image;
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

    private static bool PeutNaitre(string programme) => Path.GetDirectoryName(programme) is { } dossier && Emplacement.AccueilleDesFichiers(dossier);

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
                    string brut = action.Path;
                    string nom = tache.Name;
                    var programme = LigneCommande.Resoudre(Environment.ExpandEnvironmentVariables(brut.Trim('"')));
                    if (programme is not null && Emplacement.EstRemplacable(programme))
                        vues.Add(new($"Tâche remplaçable : {nom}", $"{programme} se lance en administrateur sans rien demander, et n'importe quel programme peut le remplacer.", Conseil(programme), programme) { Reparable = Emplacement.PeutReprendre(programme) });
                }
            }
            catch (Exception e) when (e is COMException or UnauthorizedAccessException or RuntimeBinderException or ArgumentException) { }
        });
        return vues;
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
