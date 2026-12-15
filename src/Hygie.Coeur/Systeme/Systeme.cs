using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace Hygie.Coeur.Systeme;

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

    /// <summary>Exécutable d'un processus, même lancé en administrateur ; nul si Windows ne le dit pas.</summary>
    public static string? Chemin(Process processus) => Chemin(processus.Id);

    public static string? Chemin(int id)
    {
        const int InformationLimitee = 0x1000;
        var poignee = OpenProcess(InformationLimitee, false, id);
        if (poignee == IntPtr.Zero)
            return null;
        try
        {
            var tampon = new char[1024];
            int taille = tampon.Length;
            return QueryFullProcessImageName(poignee, 0, tampon, ref taille) ? new string(tampon, 0, taille) : null;
        }
        finally { CloseHandle(poignee); }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(int acces, bool heriter, int id);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "QueryFullProcessImageNameW")]
    private static extern bool QueryFullProcessImageName(IntPtr processus, int options, [Out] char[] nom, ref int taille);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr poignee);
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
