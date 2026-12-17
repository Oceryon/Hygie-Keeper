using System.Runtime.InteropServices;

// Les bibliothèques de Windows se prennent dans System32, jamais dans le dossier courant ni dans le PATH.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace Hygie.Coeur.Systeme;

/// <summary>
/// Ferme, à l'ouverture, ce par quoi un programme sans droits ferait exécuter son code par Hygie administrateur ou par
/// ce qu'elle lance : bibliothèques posées au bon endroit, variables d'environnement de l'utilisateur.
/// </summary>
public static class Blindage
{
    /// <summary>À appeler avant toute autre chose.</summary>
    public static void Poser()
    {
        const uint ParDefaut = 0x1000;  // LOAD_LIBRARY_SEARCH_DEFAULT_DIRS : l'application et System32, pas le PATH
        SetDefaultDllDirectories(ParDefaut);
        SetDllDirectory("");
        uint accroches = 1;     // DisableExtensionPoints : ni AppInit_DLLs ni accroches de fenêtre d'un autre programme
        SetProcessMitigationPolicy(6, ref accroches, 4);
        uint images = 1 | 2 | 4;  // ni bibliothèque du réseau, ni d'un dossier à faible intégrité ; System32 d'abord
        SetProcessMitigationPolicy(10, ref images, 4);
        if (Privileges.EstAdministrateur())
            foreach (var (nom, valeur) in VariablesPiegees.Corriger(Environment.GetEnvironmentVariables().Keys.Cast<string>()))
                Environment.SetEnvironmentVariable(nom, valeur);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetDefaultDllDirectories(uint options);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetDllDirectory(string dossier);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessMitigationPolicy(int genre, ref uint reglage, uint taille);
}
