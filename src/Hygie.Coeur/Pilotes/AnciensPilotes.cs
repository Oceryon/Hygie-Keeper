using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Pilotes;

/// <summary>Un paquet du magasin de pilotes de Windows, tel que pnputil le décrit.</summary>
public sealed record PaquetPilote(string Publie, string Origine, string Fournisseur, string Classe, Version Version, DateTime? Date);

/// <summary>Une version qu'une plus récente a remplacée et dont aucun périphérique ne se sert.</summary>
public sealed record AncienPilote(PaquetPilote Paquet, PaquetPilote Remplacant, long Taille);

/// <summary>
/// Les anciennes versions de pilotes que Windows garde dans son magasin après chaque mise à jour : un pilote graphique
/// y laisse plusieurs centaines de Mo par version. Le Nettoyage de disque de Windows propose le même ménage
/// (« Packages de pilotes de périphériques »). La plus récente version de chaque pilote reste toujours, et une version
/// encore installée sur un périphérique, même débranché, n'est pas proposée ; Windows refuse de toute façon de la retirer
/// (pnputil sans /force).
/// </summary>
public static partial class AnciensPilotes
{
    private static readonly TimeSpan Limite = TimeSpan.FromMinutes(2);

    /// <summary>Les paquets décrits par <c>pnputil /enum-drivers /format xml</c>.</summary>
    internal static IReadOnlyList<PaquetPilote> Paquets(string xml)
    {
        var paquets = new List<PaquetPilote>();
        foreach (var p in Document(xml).Descendants("Driver"))
        {
            var publie = (string?)p.Attribute("DriverName") ?? "";
            var (date, version) = DateEtVersion((string?)p.Element("DriverVersion"));
            if (!NomPublie().IsMatch(publie) || version is null || (string?)p.Element("OriginalName") is not { Length: > 0 } origine)
                continue;
            paquets.Add(new(publie, origine, ((string?)p.Element("ProviderName") ?? "").Trim(), ((string?)p.Element("ClassName") ?? "").Trim(), version, date));
        }
        return paquets;
    }

    /// <summary>
    /// Les paquets dont un périphérique se sert, d'après <c>pnputil /enum-devices /drivers /format xml</c> : le pilote du
    /// périphérique et ceux que pnputil marque « Installed », extensions comprises.
    /// </summary>
    internal static HashSet<string> Utilises(string xml)
    {
        var utilises = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var peripherique in Document(xml).Descendants("Device"))
        {
            if (peripherique.Element("DriverName") is { } direct && direct.Value.Trim() is { Length: > 0 } nom)
                utilises.Add(nom);
            foreach (var candidat in peripherique.Descendants("DriverName").Where(d => d.Attribute("DriverName") is not null))
                if (((string?)candidat.Element("Status") ?? "").Split('/').Contains("Installed", StringComparer.OrdinalIgnoreCase))
                    utilises.Add((string)candidat.Attribute("DriverName")!);
        }
        return utilises;
    }

    /// <summary>
    /// Pour chaque pilote (même fichier d'origine, même fournisseur, même classe), toutes les versions sauf la plus
    /// récente, à condition qu'aucun périphérique ne s'en serve. À version égale, la date départage.
    /// </summary>
    internal static IReadOnlyList<(PaquetPilote Ancien, PaquetPilote Remplacant)> Remplaces(IEnumerable<PaquetPilote> paquets, ISet<string> utilises) =>
        paquets.GroupBy(p => (p.Origine.ToLowerInvariant(), p.Fournisseur.ToLowerInvariant(), p.Classe.ToLowerInvariant()))
            .Where(g => g.Count() > 1)
            .SelectMany(g =>
            {
                var ordre = g.OrderByDescending(p => p.Version).ThenByDescending(p => p.Date ?? DateTime.MinValue).ToList();
                return ordre.Skip(1).Where(p => !utilises.Contains(p.Publie)).Select(p => (p, ordre[0]));
            })
            .OrderBy(r => r.Item1.Origine, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Item1.Version)
            .ToList();

    /// <summary>Lit le magasin et pèse chaque ancienne version. Demande les droits d'administrateur pour tout voir.</summary>
    /// <exception cref="InvalidOperationException">pnputil a refusé, ou ne sait pas écrire de XML (Windows trop ancien).</exception>
    public static async Task<IReadOnlyList<AncienPilote>> ChercherAsync(CancellationToken jeton = default)
    {
        var paquets = await LireAsync("/enum-drivers /format xml", jeton);
        var peripheriques = await LireAsync("/enum-devices /drivers /format xml", jeton);
        return Remplaces(Paquets(paquets), Utilises(peripheriques))
            .Select(r => new AncienPilote(r.Ancien, r.Remplacant, Taille(r.Ancien.Publie)))
            .ToList();
    }

    /// <summary>
    /// Retire un paquet du magasin. Sans /force : Windows refuse si un périphérique s'en sert. Rend null si c'est fait,
    /// sinon ce que pnputil a répondu.
    /// </summary>
    public static async Task<string?> RetirerAsync(PaquetPilote paquet, CancellationToken jeton = default)
    {
        if (!NomPublie().IsMatch(paquet.Publie))
            throw new ArgumentException("Nom de paquet inattendu.", nameof(paquet));
        Suivi.Noter("anciens pilotes", $"retrait de {paquet.Publie} ({paquet.Origine} {paquet.Version}, {paquet.Fournisseur})");
        var (code, sortie) = await OutilsWindows.ExecuterAsync("pnputil.exe", $"/delete-driver {paquet.Publie}", Limite, jeton);
        if (code == 0)
            return null;
        Suivi.Noter("anciens pilotes", $"{paquet.Publie} gardé par Windows : code {code}, {sortie.Trim()}");
        return DerniereLigne(sortie) is { Length: > 0 } ligne ? ligne : $"Windows l'a gardé (code {code}).";
    }

    /// <summary>Il le refusera jusqu'à la prochaine version de Windows : inutile de le redemander à chaque visite.</summary>
    private static bool _sansXml;

    private const string SansXml = "cette version ne sait pas encore le faire. En attendant, l'outil « Nettoyage de disque » de Windows propose le même ménage, sous « Packages de pilotes de périphériques ».";

    /// <summary>Un pnputil qui ne connaît pas « /format » s'arrête au code 1 ou montre son mode d'emploi, sans une ligne de XML.</summary>
    internal static bool Refuse(int code, string sortie) => code is 0 or 1 && !sortie.Contains("<PnpUtil", StringComparison.Ordinal);

    private static async Task<string> LireAsync(string arguments, CancellationToken jeton)
    {
        if (_sansXml)
            throw new InvalidOperationException(SansXml);
        var (code, sortie) = await OutilsWindows.ExecuterAsync("pnputil.exe", arguments, Limite, jeton);
        if (Refuse(code, sortie))
        {
            _sansXml = true;
            throw new InvalidOperationException(SansXml);
        }
        return code == 0 ? sortie : throw new InvalidOperationException($"pnputil a répondu par le code {code}.");
    }

    /// <summary>
    /// pnputil annonce de l'UTF-8 mais écrit dans la page de codes du système : le texte, déjà décodé, se lit tel quel.
    /// Seuls des noms de fichiers et des numéros de version en sont tirés.
    /// </summary>
    internal static XDocument Document(string xml)
    {
        int debut = xml.IndexOf("<PnpUtil", StringComparison.Ordinal);
        return XDocument.Parse(debut < 0 ? xml : xml[debut..]);
    }

    /// <summary>« 08/17/2026 32.0.31041.1004 » : date américaine, puis version.</summary>
    internal static (DateTime? Date, Version? Version) DateEtVersion(string? texte)
    {
        var morceaux = (texte ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (morceaux.Length == 0)
            return (null, null);
        var version = Version.TryParse(morceaux[^1], out var v) ? v : null;
        DateTime? date = morceaux.Length > 1 && DateTime.TryParseExact(morceaux[0], "MM/dd/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        return (date, version);
    }

    /// <summary>Taille du dossier du paquet dans le magasin (FileRepository), 0 si Windows ne le dit pas.</summary>
    private static long Taille(string publie)
    {
        var tampon = new char[1024];
        if (!SetupGetInfDriverStoreLocationW(publie, IntPtr.Zero, null, tampon, tampon.Length, out _))
            return 0;
        var dossier = Path.GetDirectoryName(new string(tampon).TrimEnd('\0'));
        if (dossier is null || !Directory.Exists(dossier))
            return 0;
        try
        {
            return new DirectoryInfo(dossier).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })
                .Sum(f => f.Length);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    private static string DerniereLigne(string sortie) =>
        sortie.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault() ?? "";

    [GeneratedRegex(@"^oem\d{1,5}\.inf$", RegexOptions.IgnoreCase)]
    private static partial Regex NomPublie();

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupGetInfDriverStoreLocationW(string nomInf, IntPtr plateforme, string? langue, [Out] char[] chemin, int taille, out int requise);
}
