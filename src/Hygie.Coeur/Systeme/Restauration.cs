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
public sealed record FichierSauvegarde(string Chemin, string Nom, DateTime Date, TypeSauvegarde Type, string Contenu, bool NecessiteAdmin)
{
    /// <summary>Écrite par Hygie administrateur, et pas changée depuis.</summary>
    public bool Scellee { get; init; }

    /// <summary>Ce qu'elle écrirait, ligne par ligne, pour le montrer avant de s'en servir.</summary>
    public IReadOnlyList<string> Detail { get; init; } = [];

    internal string Empreinte { get; init; } = "";

    /// <summary>
    /// Le dossier des sauvegardes est dans le profil : n'importe quel programme peut y changer un fichier. Restaurée en
    /// administrateur, une sauvegarde sans sceau écrirait donc peut-être ce qu'un autre a voulu.
    /// </summary>
    public bool Douteuse => !Scellee && (NecessiteAdmin || Type == TypeSauvegarde.Tache && Privileges.EstAdministrateur());
}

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
            var octets = File.ReadAllBytes(chemin);
            var sceau = new { Scellee = Sceaux.Valide(chemin, octets), Empreinte = Sceaux.Empreinte(octets) };
            switch (Path.GetExtension(chemin).ToLowerInvariant())
            {
                case ".reg":
                    var texte = Texte(octets);
                    var cles = Cles(texte).ToList();
                    if (cles.Count == 0)
                        return null;
                    // reg.exe n'y lirait pas la même chose qu'Hygie : ce qu'elle montre ne serait pas tout ce qui s'écrirait.
                    bool cachee = texte.Contains('\0');
                    if (cachee)
                        cles.Add("et des caractères cachés, qu'Hygie n'écrit jamais");
                    return new FichierSauvegarde(chemin, court, date, TypeSauvegarde.Registre,
                        cles.Count == 1 ? cles[0] : $"{cles[0]} et {Mots.Nombre(cles.Count - 1, "autre clé")}",
                        cachee || cles.Any(c => !EstALUtilisateur(c))) { Scellee = sceau.Scellee, Empreinte = sceau.Empreinte, Detail = cles };
                case ".xml":
                    return new FichierSauvegarde(chemin, court, date, TypeSauvegarde.Tache, CheminTache(Texte(octets), court), false)
                        { Scellee = sceau.Scellee, Empreinte = sceau.Empreinte, Detail = Lancements(Texte(octets)) };
                default:
                    return null;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            return null;
        }
    }

    private static string Texte(byte[] octets)
    {
        // .NET prendrait « FF FE 00 00 » pour un autre codage que Windows, et ne verrait plus les mêmes lignes.
        if (octets is [0xFF, 0xFE, ..])
            return System.Text.Encoding.Unicode.GetString(octets, 2, octets.Length - 2);
        using var lecteur = new StreamReader(new MemoryStream(octets), detectEncodingFromByteOrderMarks: true);
        return lecteur.ReadToEnd();
    }

    /// <summary>Tout ce qui ressemble à une clé, même mal écrit : reg.exe est plus tolérant qu'Hygie.</summary>
    private static IEnumerable<string> Cles(string texte) =>
        texte.Split('\n', '\r').Select(l => l.Trim().Trim('\0', ' ', '\t', '\uFEFF')).Where(l => l.StartsWith('[')).Select(l => l.EndsWith(']') ? l[1..^1] : l[1..]);

    /// <summary>Faux aussi pour les stratégies : elles sont rangées chez l'utilisateur, mais réservées à l'administrateur.</summary>
    private static bool EstALUtilisateur(string cle) =>
        cle.StartsWith(@"HKEY_CURRENT_USER\", StringComparison.OrdinalIgnoreCase) && !cle.Contains(']')
        && !cle.Contains(@"\Policies", StringComparison.OrdinalIgnoreCase);

    private static List<string> Lancements(string xml)
    {
        var elements = XDocument.Parse(xml).Descendants().ToList();
        string Un(string nom) => elements.FirstOrDefault(e => e.Name.LocalName == nom)?.Value.Trim() ?? "";
        var lignes = elements.Where(e => e.Name.LocalName == "Exec")
            .Select(e => string.Join(' ', e.Elements().Where(x => x.Name.LocalName is "Command" or "Arguments").Select(x => x.Value.Trim()))).ToList();
        if (Un("RunLevel") == "HighestAvailable")
            lignes.Add("avec les droits d'administrateur");
        return lignes;
    }

    /// <summary>Remet en place. Rend faux si l'élévation, nécessaire hors de HKEY_CURRENT_USER, est refusée.</summary>
    /// <param name="accepteDouteuse">L'utilisateur a lu ce que contient une sauvegarde sans sceau, et la veut quand même.</param>
    public static async Task<bool> RestaurerAsync(FichierSauvegarde sauvegarde, bool accepteDouteuse = false)
    {
        if (sauvegarde.Douteuse && !accepteDouteuse)
            throw new InvalidOperationException("Cette sauvegarde ne porte pas le sceau d'Hygie.");
        Suivi.Noter("restauration", sauvegarde.Nom + (sauvegarde.Scellee ? "" : ", sans sceau"));
        // Tenu ouvert jusqu'au bout : personne ne peut le changer entre la vérification et la restauration.
        using var tenu = new FileStream(sauvegarde.Chemin, FileMode.Open, FileAccess.Read, FileShare.Read);
        var octets = new byte[tenu.Length];
        tenu.ReadExactly(octets);
        if (Sceaux.Empreinte(octets) != sauvegarde.Empreinte)
            throw new InvalidOperationException("Ce fichier a changé depuis qu'il est affiché. Recharge la page et relis-le.");
        if (sauvegarde.Type == TypeSauvegarde.Tache)
        {
            await Task.Run(() => RestaurerTache(sauvegarde.Contenu, Texte(octets)));
            return true;
        }
        bool elever = sauvegarde.NecessiteAdmin && !Privileges.EstAdministrateur();
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "reg.exe"), $"import \"{CheminReel.De(tenu.SafeFileHandle) ?? sauvegarde.Chemin}\"")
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

    private static void RestaurerTache(string chemin, string xml)
    {
        dynamic racine = ComposantsWindows.Planificateur().GetFolder(@"\");
        racine.RegisterTask(chemin, xml, CreerOuMettreAJour, null, null, JetonInteractif, null);
    }

    /// <summary>Chemin d'origine, que Windows écrit dans le XML (RegistrationInfo/URI) ; à défaut, le nom du fichier.</summary>
    internal static string CheminTache(string xml, string nomCourt)
    {
        var uri = XDocument.Parse(xml).Descendants().FirstOrDefault(e => e.Name.LocalName == "URI")?.Value.Trim();
        return string.IsNullOrEmpty(uri)
            ? @"\" + (nomCourt.StartsWith("tache-", StringComparison.Ordinal) ? nomCourt["tache-".Length..] : nomCourt)
            : uri;
    }

    [GeneratedRegex(@"-(\d{8}-\d{6})-\d{3}$")]
    private static partial Regex Horodatage();
}
