using System.Diagnostics;
using System.Globalization;
using System.Security.Principal;

namespace NettoyeurPC.Coeur.Systeme;

public static class Privileges
{
    public static bool EstAdministrateur()
    {
        using var identite = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identite).IsInRole(WindowsBuiltInRole.Administrator);
    }
}

public static class Processus
{
    /// <summary>Parmi les noms donnés, ceux dont au moins un processus tourne.</summary>
    public static IReadOnlyList<string> EnCours(IEnumerable<string> noms) =>
        noms.Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(nom =>
            {
                var trouves = Process.GetProcessesByName(nom);
                foreach (var p in trouves) p.Dispose();
                return trouves.Length > 0;
            })
            .ToList();
}

public static class FormatTaille
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");
    private static readonly string[] Unites = ["octets", "Ko", "Mo", "Go", "To"];

    public static string Texte(long octets)
    {
        if (octets < 1024)
            return $"{octets} {(octets <= 1 ? "octet" : "octets")}";
        double valeur = octets;
        int unite = 0;
        while (valeur >= 1024 && unite < Unites.Length - 1)
        {
            valeur /= 1024;
            unite++;
        }
        return valeur.ToString(valeur < 10 ? "0.0" : "0", Fr) + " " + Unites[unite];
    }
}
