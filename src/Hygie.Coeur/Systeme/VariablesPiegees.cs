using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace Hygie.Coeur.Systeme;

/// <summary>
/// Les variables de l'utilisateur suivent Hygie administrateur, et passent à tout ce qu'elle lance. Celles qui
/// désignent du code à charger s'en vont ; celles qui disent où est Windows reprennent leur vraie valeur.
/// Compilé aussi dans le lanceur et dans l'installateur.
/// </summary>
internal static class VariablesPiegees
{
    private const string Machine = @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment";

    private static readonly string[] Prefixes = { "COR_", "CORECLR_", "COMPLUS_", "DOTNET_", "APPDOMAIN_MANAGER_" };

    // Les désinstallateurs et les installateurs que lance Hygie sont parfois écrits en Java, Python, Node, Perl ou Qt :
    // chacun de ces moteurs a sa propre variable pour charger un fichier de plus.
    private static readonly string[] Noms =
    {
        "__COMPAT_LAYER", "_NT_SYMBOL_PATH", "_NT_ALT_SYMBOL_PATH", "HYGIE_DONNEES", "SEE_MASK_NOZONECHECKS", "DEVPATH",
        "PSExecutionPolicyPreference", "PSModuleAnalysisCachePath",
        "JAVA_TOOL_OPTIONS", "_JAVA_OPTIONS", "JDK_JAVA_OPTIONS", "NODE_OPTIONS", "NODE_PATH", "PYTHONSTARTUP", "PYTHONPATH", "PYTHONHOME",
        "PERL5OPT", "PERL5LIB", "RUBYOPT", "RUBYLIB", "OPENSSL_CONF", "OPENSSL_MODULES", "QT_PLUGIN_PATH", "QT_QPA_PLATFORM_PLUGIN_PATH",
    };

    internal static IEnumerable<(string Nom, string? Valeur)> Corriger(IEnumerable<string> presentes)
    {
        foreach (var nom in presentes.Where(EstPiegeuse).ToList())
            yield return (nom, null);
        var vraies = Vraies();
        foreach (var vraie in vraies)
            yield return (vraie.Key, vraie.Value);
        foreach (var nom in new[] { "PSModulePath", "PATHEXT" })
            yield return (nom, DeLaMachine(nom, vraies));
    }

    /// <summary>Où sont vraiment les dossiers de Windows : demandé à Windows, jamais aux variables.</summary>
    private static Dictionary<string, string> Vraies()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var programmes = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var communs = Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles);
        var donnees = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["windir"] = windows,
            ["SystemRoot"] = windows,
            ["SystemDrive"] = windows.Substring(0, 2),
            ["ComSpec"] = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            ["ProgramFiles"] = programmes,
            ["ProgramW6432"] = programmes,
            ["ProgramFiles(x86)"] = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            ["CommonProgramFiles"] = communs,
            ["CommonProgramW6432"] = communs,
            ["CommonProgramFiles(x86)"] = Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFilesX86),
            ["ProgramData"] = donnees,
            ["ALLUSERSPROFILE"] = donnees,
        }.Where(v => v.Value.Length > 0).ToDictionary(v => v.Key, v => v.Value, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// La valeur donnée à tous les comptes. Elle cite souvent %ProgramFiles% : .NET la compléterait avec les variables d'ici,
    /// celles justement dont on se méfie.
    /// </summary>
    private static string? DeLaMachine(string nom, Dictionary<string, string> vraies)
    {
        using (var cle = Registry.LocalMachine.OpenSubKey(Machine))
        {
            if (!(cle?.GetValue(nom, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string brute))
                return null;
            var morceaux = brute.Split('%');
            // Un morceau sur deux est entre deux « % » ; une variable inconnue reste telle quelle, donc sans effet.
            for (int i = 1; i < morceaux.Length - 1; i += 2)
                morceaux[i] = vraies.TryGetValue(morceaux[i], out var vraie) ? vraie : "%" + morceaux[i] + "%";
            return string.Concat(morceaux);
        }
    }

    /// <summary>.NET, Windows et d'autres moteurs chargent du code désigné par ces variables, que tout programme sans droits sait poser.</summary>
    internal static bool EstPiegeuse(string nom) =>
        Prefixes.Any(p => nom.StartsWith(p, StringComparison.OrdinalIgnoreCase)) || Noms.Contains(nom, StringComparer.OrdinalIgnoreCase);
}
