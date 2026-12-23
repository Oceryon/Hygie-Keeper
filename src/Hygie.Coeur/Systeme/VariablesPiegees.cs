using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Hygie.Coeur.Systeme;

/// <summary>
/// Les variables de l'utilisateur suivent Hygie administrateur, et passent à tout ce qu'elle lance. Celles qui
/// désignent du code à charger s'en vont ; celles qui disent où est Windows reprennent leur vraie valeur.
/// Compilé aussi dans le lanceur et dans l'installateur.
/// </summary>
internal static class VariablesPiegees
{
    internal static IEnumerable<(string Nom, string? Valeur)> Corriger(IEnumerable<string> presentes)
    {
        foreach (var nom in presentes.Where(EstPiegeuse).ToList())
            yield return (nom, null);
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        yield return ("windir", windows);
        yield return ("SystemRoot", windows);
        yield return ("ComSpec", Path.Combine(Environment.SystemDirectory, "cmd.exe"));
        yield return ("PSModulePath", Environment.GetEnvironmentVariable("PSModulePath", EnvironmentVariableTarget.Machine));
    }

    /// <summary>.NET et Windows chargent du code désigné par ces variables, que tout programme sans droits sait poser.</summary>
    internal static bool EstPiegeuse(string nom) =>
        new[] { "COR_", "CORECLR_", "COMPLUS_", "DOTNET_" }.Any(p => nom.StartsWith(p, StringComparison.OrdinalIgnoreCase))
        || new[] { "__COMPAT_LAYER", "_NT_SYMBOL_PATH", "HYGIE_DONNEES" }.Contains(nom, StringComparer.OrdinalIgnoreCase);
}
