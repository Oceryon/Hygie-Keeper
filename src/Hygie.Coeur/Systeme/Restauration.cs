using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Hygie.Coeur.Systeme;

public enum TypeSauvegarde
{
    Registre,
    Tache,
}

/// <summary>Une sauvegarde prise avant suppression. <paramref name="Contenu"/> dit ce qu'elle remet en place.</summary>
public sealed record FichierSauvegarde(string Chemin, string Nom, DateTime Date, TypeSauvegarde Type, string Contenu, bool NecessiteAdmin);

/// <summary>
/// Liste et restaure les sauvegardes du dossier d'Hygie : un .reg passe par reg.exe, l'outil de
/// Windows ; une tâche planifiée est réenregistrée depuis son XML, à son emplacement d'origine.
/// </summary>
public static partial class Restauration
{
    private const int CreerOuMettreAJour = 6;
    private const int JetonInteractif = 3;

    public static IReadOnlyList<FichierSauvegarde> Lister(string? dossier = null)
    {
        dossier ??= Sauvegardes.Dossier;
        if (!Directory.Exists(dossier))
            return [];
        return Directory.EnumerateFiles(dossier)
            .Select(Lire)
            .OfType<FichierSauvegarde>()
            .OrderByDescending(s => s.Date)
            .ToList();
    }

    internal static FichierSauvegarde? Lire(string chemin)
    {
        try
        {
            var nom = Path.GetFileNameWithoutExtension(chemin);
            var horodatage = Horodatage().Match(nom);
            var date = horodatage.Success && DateTime.TryParseExact(horodatage.Groups[1].Value, "yyyyMMdd-HHmmss",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : File.GetLastWriteTime(chemin);
            var court = horodatage.Success ? nom[..horodatage.Index] : nom;
            switch (Path.GetExtension(chemin).ToLowerInvariant())
            {
                case ".reg":
                    var cles = File.ReadLines(chemin).Where(l => l.StartsWith('[') && l.EndsWith(']')).Select(l => l[1..^1]).ToList();
                    if (cles.Count == 0)
                        return null;
                    return new FichierSauvegarde(chemin, court, date, TypeSauvegarde.Registre,
                        cles.Count == 1 ? cles[0] : $"{cles[0]} et {Mots.Nombre(cles.Count - 1, "autre clé")}",
                        cles.Any(c => !c.StartsWith("HKEY_CURRENT_USER", StringComparison.OrdinalIgnoreCase)));
                case ".xml":
                    return new FichierSauvegarde(chemin, court, date, TypeSauvegarde.Tache, CheminTache(chemin, court), false);
                default:
                    return null;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            return null;
        }
    }

    /// <summary>Remet en place. Rend faux si l'élévation, nécessaire hors de HKEY_CURRENT_USER, est refusée.</summary>
    public static async Task<bool> RestaurerAsync(FichierSauvegarde sauvegarde)
    {
        Suivi.Noter("restauration", sauvegarde.Nom);
        if (sauvegarde.Type == TypeSauvegarde.Tache)
        {
            await Task.Run(() => RestaurerTache(sauvegarde));
            return true;
        }
        bool elever = sauvegarde.NecessiteAdmin && !Privileges.EstAdministrateur();
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "reg.exe"), $"import \"{sauvegarde.Chemin}\"")
        {
            UseShellExecute = elever,
            Verb = elever ? "runas" : "",
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        try
        {
            using var processus = Process.Start(info) ?? throw new InvalidOperationException("reg.exe n'a pas démarré.");
            await processus.WaitForExitAsync();
            if (processus.ExitCode != 0)
                throw new InvalidOperationException($"Windows a refusé la restauration (reg.exe, code {processus.ExitCode}).");
            return true;
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223)
        {
            return false;
        }
    }

    private static void RestaurerTache(FichierSauvegarde sauvegarde)
    {
        dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")!)!;
        service.Connect();
        dynamic racine = service.GetFolder(@"\");
        racine.RegisterTask(sauvegarde.Contenu, File.ReadAllText(sauvegarde.Chemin), CreerOuMettreAJour, null, null, JetonInteractif, null);
    }

    /// <summary>Chemin d'origine, que Windows écrit dans le XML (RegistrationInfo/URI) ; à défaut, le nom du fichier.</summary>
    internal static string CheminTache(string fichier, string nomCourt)
    {
        var uri = XDocument.Parse(File.ReadAllText(fichier)).Descendants().FirstOrDefault(e => e.Name.LocalName == "URI")?.Value.Trim();
        return string.IsNullOrEmpty(uri)
            ? @"\" + (nomCourt.StartsWith("tache-", StringComparison.Ordinal) ? nomCourt["tache-".Length..] : nomCourt)
            : uri;
    }

    [GeneratedRegex(@"-(\d{8}-\d{6})-\d{3}$")]
    private static partial Regex Horodatage();
}
