using System.Text.RegularExpressions;
using Microsoft.Win32;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Suggestions;

/// <summary>Ce que Windows, Steam et le disque disent d'un programme ; nul quand ils n'en savent rien.</summary>
public sealed record UsageProgramme(DateTime? Ouverture, long? Taille);

public sealed record JeuSteam(string Id, DateTime? DernierePartie, long Taille);

/// <summary>
/// Quand un programme a-t-il servi ? Windows note la date de ce qu'on ouvre depuis le menu Démarrer, la
/// barre des tâches, le Bureau ou l'Explorateur (UserAssist) ; Steam note celle de chaque jeu. Un programme
/// dont on ne sait rien n'est jamais dit inutilisé : il a pu être lancé autrement.
/// Windows écrit tantôt le chemin du programme, tantôt celui du raccourci cliqué, tantôt l'identifiant de
/// l'application : sans les deux derniers, Edge, Office, VS Code et LibreOffice passaient pour jamais ouverts (16/12/2026).
/// </summary>
public static partial class DernierUsage
{
    internal const string CleUserAssist = @"Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist";

    /// <summary>Redistribuables communs à tous les jeux Steam : ce n'est pas un jeu.</summary>
    private const string SteamCommun = "228980";

    internal static string Epingles { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned");

    /// <summary>Dossiers connus que Windows écrit par leur identifiant au lieu de leur chemin.</summary>
    private static readonly Dictionary<string, string> DossiersConnus = new(StringComparer.OrdinalIgnoreCase)
    {
        ["{6D809377-6AF0-444B-8957-A3773F02200E}"] = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        ["{7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E}"] = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        ["{F38BF404-1D43-42F2-9305-67DE0B28FC23}"] = Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        ["{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}"] = Environment.SystemDirectory,
        ["{D65231B0-B2F1-4857-A4CE-A8E7C6EA7D27}"] = Environment.GetFolderPath(Environment.SpecialFolder.SystemX86),
        ["{0139D44E-6AFE-49F2-8690-3DAFCAE6FFB8}"] = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
        ["{A77F5D77-2E2B-44C3-A6A2-ABA601054A51}"] = Environment.GetFolderPath(Environment.SpecialFolder.Programs),
        ["{9E3995AB-1F9C-4F13-B827-48B24B6C7174}"] = Epingles,
    };

    /// <summary>Dernière ouverture de chaque exécutable connu de Windows, par chemin complet.</summary>
    public static IReadOnlyDictionary<string, DateTime> Ouvertures(RegistryKey utilisateur, IReadOnlyList<RaccourciWindows> raccourcis)
    {
        var parFichier = raccourcis.ToLookup(r => r.Fichier, r => r.Cible, StringComparer.OrdinalIgnoreCase);
        // Plusieurs raccourcis portent le même identifiant ; ils visent le même programme, ou presque (Word et son mode sans échec).
        var parId = raccourcis.Where(r => r.Id.Length > 0).ToLookup(r => r.Id, r => r.Cible, StringComparer.OrdinalIgnoreCase);
        return Ouvertures(utilisateur, nom => Chemin(nom) is { } chemin
            // Un raccourci disparu garde son propre nom, souvent celui du programme.
            ? parFichier[chemin].FirstOrDefault() ?? chemin
            : parId[nom].FirstOrDefault());
    }

    /// <summary>Dernière ouverture de chaque application du Store, par famille de paquet.</summary>
    public static IReadOnlyDictionary<string, DateTime> OuverturesStore(RegistryKey utilisateur) => Ouvertures(utilisateur, Famille);

    /// <summary>« Famille!Application » pour une application du Store ; nul pour le reste.</summary>
    internal static string? Famille(string nom) =>
        nom.IndexOf('!') is > 0 and var fin && !nom.Contains('\\') ? nom[..fin] : null;

    private static Dictionary<string, DateTime> Ouvertures(RegistryKey utilisateur, Func<string, string?> identifier)
    {
        var dates = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        using var racine = utilisateur.OpenSubKey(CleUserAssist);
        foreach (var groupe in racine?.GetSubKeyNames() ?? [])
        {
            using var compte = racine!.OpenSubKey($@"{groupe}\Count");
            foreach (var nom in compte?.GetValueNames() ?? [])
                if (identifier(Rot13(nom)) is { } chemin && Date(compte!.GetValue(nom) as byte[]) is { } date
                    && (!dates.TryGetValue(chemin, out var connue) || date > connue))
                    dates[chemin] = date;
        }
        return dates;
    }

    /// <summary>Windows décale les lettres de treize rangs dans ces noms.</summary>
    internal static string Rot13(string texte) => string.Concat(texte.Select(c => c switch
    {
        >= 'a' and <= 'z' => (char)('a' + (c - 'a' + 13) % 26),
        >= 'A' and <= 'Z' => (char)('A' + (c - 'A' + 13) % 26),
        _ => c,
    }));

    /// <summary>Nul pour ce qui n'est ni un programme ni un raccourci rangé dans un dossier (identifiants d'applications).</summary>
    internal static string? Chemin(string nom)
    {
        if (nom.StartsWith('{') && nom.IndexOf('}') is > 0 and var fin)
        {
            if (!DossiersConnus.TryGetValue(nom[..(fin + 1)], out var dossier))
                return null;
            nom = dossier + nom[(fin + 1)..];
        }
        return Path.IsPathFullyQualified(nom) && (nom.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || nom.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) ? nom : null;
    }

    /// <summary>Date FILETIME à l'octet 60 ; Windows y laisse zéro ou n'importe quoi quand il ne la connaît pas.</summary>
    internal static DateTime? Date(byte[]? valeur)
    {
        if (valeur is not { Length: >= 68 })
            return null;
        long brut = BitConverter.ToInt64(valeur, 60);
        if (brut <= 0 || brut > DateTime.MaxValue.ToFileTimeUtc())
            return null;
        var date = DateTime.FromFileTime(brut);
        return date.Year >= 2010 && date <= DateTime.Now.AddDays(1) ? date : null;
    }

    /// <summary>Dernière ouverture d'un exécutable du dossier de ce programme ; nulle si Windows n'en sait rien.</summary>
    internal static DateTime? De(ProgrammeInstalle programme, IReadOnlyDictionary<string, DateTime> ouvertures)
    {
        var dossier = Dossier(programme);
        var dates = ouvertures.Where(o => EstDe(o.Key, programme, dossier)).Select(o => o.Value).ToList();
        // Discord se déclare dans un dossier et tourne depuis un autre (15/12/2026) : reste son nom, à l'identique.
        if (dates.Count == 0)
            dates = ouvertures.Where(o => string.Equals(Path.GetFileNameWithoutExtension(o.Key), programme.Nom, StringComparison.OrdinalIgnoreCase)).Select(o => o.Value).ToList();
        return dates.Count == 0 ? null : dates.Max();
    }

    /// <summary>
    /// Ce fichier est-il de ce programme ? Un raccourci posé par Windows Installer vise une copie de l'icône, rangée sous
    /// le code du produit, qui est aussi le nom de sa clé de désinstallation.
    /// </summary>
    internal static bool EstDe(string chemin, ProgrammeInstalle programme, string? dossier) =>
        dossier is not null && Chemins.EstDans(chemin, dossier)
        || CodeProduit().Match(programme.CleRegistre) is { Success: true } code && chemin.Contains($@"\Installer{code.Value}\", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Dossier déclaré, sinon celui de l'icône, pour y chercher ce qui a servi. Pas celui d'un installateur gardé
    /// en réserve (Package Cache) ni de Windows : il ne contient pas le programme.
    /// </summary>
    internal static string? Dossier(ProgrammeInstalle programme)
    {
        var dossier = programme.DossierInstallation;
        if (dossier is null && programme.Icone is { } icone && Path.IsPathFullyQualified(icone) && icone.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            && !icone.Contains(@"\Package Cache\", StringComparison.OrdinalIgnoreCase)
            && !Chemins.EstDans(icone, Environment.GetFolderPath(Environment.SpecialFolder.Windows)))
            dossier = Path.GetDirectoryName(icone);
        return dossier is not null && Path.IsPathFullyQualified(dossier) && !Chemins.EmporteUnProtege(dossier) ? dossier : null;
    }

    /// <summary>
    /// Depuis quand le programme est là. Une mise à jour réécrit sa date d'installation : celle de son dossier, plus
    /// ancienne, fait alors foi (41 logiciels mis à jour le 15/12/2026 passaient pour neufs le lendemain).
    /// </summary>
    internal static DateTime? Depuis(ProgrammeInstalle programme)
    {
        DateTime? dossier = Dossier(programme) is { } d && Directory.Exists(d) ? Directory.GetCreationTime(d) : null;
        return programme.DateInstallation < dossier || dossier is null ? programme.DateInstallation : dossier;
    }

    /// <summary>La plus récente des dates connues de Windows et de Steam.</summary>
    internal static DateTime? Derniere(ProgrammeInstalle programme, IReadOnlyDictionary<string, DateTime> ouvertures, JeuSteam? jeu) =>
        new[] { De(programme, ouvertures), jeu?.DernierePartie }.Max();

    /// <summary>Taille donnée par Steam, sinon déclarée à Windows, sinon pesée dans le dossier du programme.</summary>
    internal static long? Taille(ProgrammeInstalle programme, JeuSteam? jeu, CancellationToken jeton)
    {
        if (jeu is { Taille: > 0 })
            return jeu.Taille;
        if (programme.Taille is not null)
            return programme.Taille;
        if (programme.DossierInstallation is not { } dossier || !Path.IsPathFullyQualified(dossier) || Chemins.EmporteUnProtege(dossier))
            return null;
        long total = 0;
        foreach (var f in Nettoyage.ExplorateurFichiers.Fichiers(new DirectoryInfo(dossier), "*", true, jeton))
            try { total += f.Length; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return total > 0 ? total : null;
    }

    internal static JeuSteam? Jeu(ProgrammeInstalle programme, IReadOnlyDictionary<string, JeuSteam> jeux) =>
        IdSteam(programme) is { } id ? jeux.GetValueOrDefault(id) : null;

    /// <summary>L'usage de chaque programme, au fur et à mesure : peser un dossier prend du temps.</summary>
    public static IEnumerable<(ProgrammeInstalle Programme, UsageProgramme Usage)> Lire(IReadOnlyList<ProgrammeInstalle> programmes, RegistryKey utilisateur,
        IReadOnlyList<RaccourciWindows> raccourcis, CancellationToken jeton)
    {
        var ouvertures = new Dictionary<string, DateTime>(Ouvertures(utilisateur, raccourcis), StringComparer.OrdinalIgnoreCase);
        // Ce qui tourne en ce moment sert, même lancé d'une façon que Windows ne note pas.
        foreach (var p in System.Diagnostics.Process.GetProcesses())
            using (p)
                if (Processus.Chemin(p) is { } c)
                    ouvertures[c] = DateTime.Now;
        var paquets = OuverturesStore(utilisateur);
        var jeux = JeuxSteam(utilisateur);
        foreach (var p in programmes)
        {
            var jeu = Jeu(p, jeux);
            yield return (p, new UsageProgramme(p.Paquet is not null && paquets.TryGetValue(p.CleRegistre, out var note) ? new[] { note, Derniere(p, ouvertures, jeu) }.Max() : Derniere(p, ouvertures, jeu), Taille(p, jeu, jeton)));
        }
    }

    // --- Steam ---

    public static IReadOnlyDictionary<string, JeuSteam> JeuxSteam(RegistryKey utilisateur)
    {
        var jeux = new Dictionary<string, JeuSteam>();
        using var cle = utilisateur.OpenSubKey(@"Software\Valve\Steam");
        if (cle?.GetValue("SteamPath") is not string steam)
            return jeux;
        foreach (var bibliotheque in Bibliotheques(Path.GetFullPath(steam)))
        {
            var dossier = Path.Combine(bibliotheque, "steamapps");
            if (!Directory.Exists(dossier))
                continue;
            foreach (var fichier in Directory.EnumerateFiles(dossier, "appmanifest_*.acf"))
                if (LireJeu(File.ReadAllText(fichier)) is { } jeu && jeu.Id != SteamCommun)
                    jeux[jeu.Id] = jeu;
        }
        return jeux;
    }

    private static IEnumerable<string> Bibliotheques(string steam)
    {
        var liste = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        return File.Exists(liste)
            ? CheminVdf().Matches(File.ReadAllText(liste)).Select(m => m.Groups[1].Value.Replace(@"\\", @"\"))
                .Append(steam).Distinct(StringComparer.OrdinalIgnoreCase)
            : [steam];
    }

    internal static JeuSteam? LireJeu(string manifeste)
    {
        string? Champ(string nom) =>
            Regex.Match(manifeste, $"\"{nom}\"\\s+\"([^\"]*)\"", RegexOptions.IgnoreCase) is { Success: true } m ? m.Groups[1].Value : null;
        if (Champ("appid") is not { Length: > 0 } id)
            return null;
        // Zéro : installé mais jamais lancé, ou date perdue. Dans le doute, on ne dit rien.
        DateTime? partie = long.TryParse(Champ("LastPlayed"), out var s) && s > 0 ? DateTimeOffset.FromUnixTimeSeconds(s).LocalDateTime : null;
        return new JeuSteam(id, partie, long.TryParse(Champ("SizeOnDisk"), out var octets) ? octets : 0);
    }

    /// <summary>Identifiant Steam d'une entrée de désinstallation, ou nul.</summary>
    internal static string? IdSteam(ProgrammeInstalle programme) =>
        EntreeSteam().Match(programme.CleRegistre) is { Success: true } m ? m.Groups[1].Value : null;

    [GeneratedRegex("\"path\"\\s+\"([^\"]+)\"")]
    private static partial Regex CheminVdf();

    [GeneratedRegex(@"\\\{[0-9A-F-]{36}\}$", RegexOptions.IgnoreCase)]
    private static partial Regex CodeProduit();

    [GeneratedRegex(@"\\Steam App (\d+)$")]
    private static partial Regex EntreeSteam();
}
