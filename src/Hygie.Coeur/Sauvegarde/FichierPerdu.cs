using System.Buffers.Binary;
using System.Management;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Suggestions;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Sauvegarde;

/// <summary>Où un fichier que l'on croit perdu se trouve encore, du plus sûr au moins sûr.</summary>
public enum LieuPerdu { SurLePc, Corbeille, Sauvegarde, AncienneVersion, Recuperation, Temporaire }

/// <param name="Chemin">Le fichier à rendre, là où il est.</param>
/// <param name="Origine">L'endroit d'où il vient ; vide s'il n'a jamais été enregistré, ou si rien ne le dit.</param>
/// <param name="Date">Effacé, mis de côté ou modifié, selon le lieu.</param>
/// <param name="Source">« Word », « Visual Studio Code » : le logiciel qui l'a gardé, quand c'en est un.</param>
public sealed record Piste(LieuPerdu Lieu, string Nom, string Chemin, string Origine, DateTime Date, long Taille, string Source = "");

/// <param name="Total">Trouvés, y compris ceux qui dépassent la liste.</param>
/// <param name="NonLus">Les lieux qui n'ont pas pu être regardés, et ce qu'il faudrait pour cela.</param>
public sealed record Enquete(IReadOnlyList<Piste> Pistes, int Total, IReadOnlyList<string> NonLus);

/// <summary>
/// Une seule recherche dans tous les endroits où un fichier effacé, déplacé ou jamais enregistré laisse une copie. Tout se
/// lit, rien ne se modifie : rendre un fichier le recopie, et la copie trouvée reste où elle est.
/// </summary>
public static partial class FichierPerdu
{
    internal const int ParLieu = 60;

    public static Enquete Chercher(string cherche, IProgress<string>? avance, CancellationToken jeton)
    {
        var pistes = new List<Piste>();
        var nonLus = new List<string>();
        bool nomme = cherche.Trim().Length > 0;
        void Lire(string quoi, Func<IEnumerable<Piste>> lire)
        {
            jeton.ThrowIfCancellationRequested();
            avance?.Report(quoi);
            try { pistes.AddRange(lire()); }
            catch (Exception e) when (ErreurWindows.Est(e))
            {
                Suivi.NoterErreur("fichier perdu", e);
                nonLus.Add($"{quoi} : {e.Message.Trim()}");
            }
        }
        Lire("La Corbeille", () => Corbeilles().SelectMany(c => DansLaCorbeille(c, cherche, jeton)));
        Lire("Ce que les logiciels ont gardé", () => Recuperations(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), cherche, jeton));
        Lire("Les sauvegardes d'Hygie", () => DansLesSauvegardes(cherche, nonLus, jeton));
        // Sans nom, ces trois-là rendraient des milliers de fichiers.
        if (nomme)
        {
            var dossiers = DossiersPersonnels();
            Lire("Les dossiers du PC", () => SurLePc(dossiers, cherche, jeton));
            Lire("L'Historique des fichiers", () => DansLHistorique(HistoriqueDesFichiers(), cherche, jeton));
            Lire("Les fichiers temporaires", () => Temporaires([(Path.GetTempPath(), 1), (Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\INetCache\Content.Outlook"), 2)], cherche, jeton));
            if (Privileges.EstAdministrateur())
                Lire("Les anciennes versions de Windows", () => DansLesInstantanes(Instantanes(), dossiers, cherche, jeton));
            else
                nonLus.Add("Les anciennes versions gardées par Windows ne se lisent qu'en administrateur.");
        }
        return Reunir(pistes, nonLus);
    }

    public static Enquete Reunir(IReadOnlyList<Piste> pistes, IReadOnlyList<string> nonLus) =>
        new(pistes.GroupBy(p => p.Lieu).OrderBy(g => g.Key).SelectMany(g => g.OrderByDescending(p => p.Date).Take(ParLieu)).ToList(), pistes.Count, nonLus);

    // --- La Corbeille ---

    private static IEnumerable<string> Corbeilles()
    {
        using var moi = WindowsIdentity.GetCurrent();
        var compte = moi.User?.Value ?? "";
        return DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType is DriveType.Fixed or DriveType.Removable).Select(d => Path.Combine(d.Name, "$Recycle.Bin", compte)).Where(Directory.Exists).ToList();
    }

    /// <summary>Pour chaque élément jeté, la Corbeille tient deux fichiers : « $R… », lui-même, et « $I… », d'où il vient et quand.</summary>
    internal static IEnumerable<Piste> DansLaCorbeille(string corbeille, string cherche, CancellationToken jeton)
    {
        foreach (var fiche in new DirectoryInfo(corbeille).EnumerateFiles("$I*", new System.IO.EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true }))
        {
            jeton.ThrowIfCancellationRequested();
            var element = Path.Combine(corbeille, "$R" + fiche.Name[2..]);
            if (LireFiche(fiche) is not var (origine, jete))
                continue;
            if (new FileInfo(element) is { Exists: true } fichier)
            {
                if (RechercheTexte.Contient(origine, cherche))
                    yield return new(LieuPerdu.Corbeille, Path.GetFileName(origine), element, origine, jete, fichier.Length);
            }
            else if (new DirectoryInfo(element) is { Exists: true } dossier)
                foreach (var f in ExplorateurFichiers.Fichiers(dossier, "*", recursif: true, jeton))
                    if (Path.Combine(origine, Path.GetRelativePath(element, f.FullName)) is var dedans && RechercheTexte.Contient(dedans, cherche))
                        yield return new(LieuPerdu.Corbeille, f.Name, f.FullName, dedans, jete, f.Length);
        }
    }

    private static (string Origine, DateTime Jete)? LireFiche(FileInfo fiche)
    {
        try { return fiche.Length is < 24 or > 1 << 17 ? null : LireFiche(File.ReadAllBytes(fiche.FullName)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Version (1 avant Windows 10, 2 depuis), taille, date, puis le chemin, à longueur fixe ou précédé de la sienne.</summary>
    internal static (string Origine, DateTime Jete)? LireFiche(byte[] fiche)
    {
        if (fiche.Length < 28)
            return null;
        long version = BinaryPrimitives.ReadInt64LittleEndian(fiche), date = BinaryPrimitives.ReadInt64LittleEndian(fiche.AsSpan(16));
        int debut = version == 2 ? 28 : 24;
        if (version is not (1 or 2) || date is <= 0 or > 2650467743999999999)
            return null;
        var chemin = Encoding.Unicode.GetString(fiche.AsSpan(debut)[..((fiche.Length - debut) & ~1)]);
        chemin = chemin.IndexOf('\0') is >= 0 and var fin ? chemin[..fin] : chemin;
        return Path.IsPathFullyQualified(chemin) && !chemin.StartsWith(@"\\", StringComparison.Ordinal) ? (chemin, DateTime.FromFileTime(date)) : null;
    }

    // --- Les sauvegardes d'Hygie ---

    private static IEnumerable<Piste> DansLesSauvegardes(string cherche, List<string> nonLus, CancellationToken jeton)
    {
        foreach (var reglage in Preferences.Lire().Sauvegardes.Where(s => s.EstChoisie))
            if (Volumes.Retrouver(reglage.Volume) is not { } lecteur)
                nonLus.Add($"La sauvegarde d'Hygie n'est pas branchée. {reglage.ARetablir}, puis cherche de nouveau.");
            else
                foreach (var f in RetrouverSauvegarde.Chercher(ReglageSauvegarde.Racine(lecteur), reglage.Dossiers, cherche, jeton).Fichiers)
                    yield return DepuisSauvegarde(f);
    }

    internal static Piste DepuisSauvegarde(FichierSauve f) => new(LieuPerdu.Sauvegarde, f.Nom, f.Versions[0].Chemin, f.Cible ?? "", f.Versions[0].Modifie, f.Versions[0].Taille);

    // --- Ce que les logiciels gardent ---

    private static readonly string[] Documents = [".asd", ".wbk", ".xlsb", ".xlsx", ".xls", ".xlsm", ".xar", ".pptx", ".ppt", ".pptm", ".docx", ".doc", ".tmp"];

    internal static IEnumerable<Piste> Recuperations(string local, string itinerant, string cherche, CancellationToken jeton)
    {
        // Jamais enregistrés : leur nom (« Document1 ») ne dira rien à celui qui cherche. Ils se montrent toujours.
        foreach (var f in Fichiers(Path.Combine(local, @"Microsoft\Office\UnsavedFiles"), jeton))
            yield return new(LieuPerdu.Recuperation, NomOffice(f.Name), f.FullName, "", f.LastWriteTime, f.Length, "Office, jamais enregistré");
        foreach (var logiciel in new[] { "Word", "Excel", "PowerPoint" })
            foreach (var f in Fichiers(Path.Combine(itinerant, "Microsoft", logiciel), jeton))
                if (Documents.Contains(f.Extension, StringComparer.OrdinalIgnoreCase) && !f.DirectoryName!.EndsWith("START", StringComparison.OrdinalIgnoreCase) && !f.DirectoryName.EndsWith("STARTUP", StringComparison.OrdinalIgnoreCase)
                    && RechercheTexte.Contient(NomOffice(f.Name), cherche))
                    yield return new(LieuPerdu.Recuperation, NomOffice(f.Name), f.FullName, "", f.LastWriteTime, f.Length, logiciel);
        foreach (var f in Fichiers(Path.Combine(itinerant, @"LibreOffice\4\user\backup"), jeton))
            if (RechercheTexte.Contient(f.Name, cherche))
                yield return new(LieuPerdu.Recuperation, f.Name, f.FullName, "", f.LastWriteTime, f.Length, "LibreOffice");
        foreach (var f in Fichiers(Path.Combine(itinerant, @"Notepad++\backup"), jeton))
            if (NomNotepad().Replace(f.Name, "") is var nom && RechercheTexte.Contient(nom, cherche))
                yield return new(LieuPerdu.Recuperation, nom, f.FullName, "", f.LastWriteTime, f.Length, "Notepad++");
        if (cherche.Trim().Length > 0)
            foreach (var editeur in new[] { ("Code", "Visual Studio Code"), ("Cursor", "Cursor"), ("VSCodium", "VSCodium") })
                foreach (var p in HistoriqueEditeur(Path.Combine(itinerant, editeur.Item1, @"User\History"), editeur.Item2, cherche, jeton))
                    yield return p;
    }

    private static IEnumerable<FileInfo> Fichiers(string dossier, CancellationToken jeton) =>
        ExplorateurFichiers.Fichiers(new DirectoryInfo(dossier), "*", recursif: true, jeton).Where(f => f.Length > 0 && !f.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase));

    /// <summary>« Rapport((Autosaved-310)).asd » redevient « Rapport.asd ».</summary>
    internal static string NomOffice(string nom) => Parentheses().Replace(nom, "").Trim();

    [GeneratedRegex(@"\(\([^()]*\)\)")]
    private static partial Regex Parentheses();

    [GeneratedRegex(@"@\d{4}-\d\d-\d\d_\d{6}$")]
    private static partial Regex NomNotepad();

    /// <summary>L'éditeur garde chaque enregistrement ; on propose le dernier de chaque fichier.</summary>
    internal static IEnumerable<Piste> HistoriqueEditeur(string historique, string logiciel, string cherche, CancellationToken jeton)
    {
        if (!Directory.Exists(historique))
            yield break;
        foreach (var dossier in new DirectoryInfo(historique).EnumerateDirectories("*", new System.IO.EnumerationOptions { IgnoreInaccessible = true }))
        {
            jeton.ThrowIfCancellationRequested();
            if (Derniere(dossier.FullName) is var (origine, copie, date) && RechercheTexte.Contient(origine, cherche) && new FileInfo(copie) is { Exists: true, Length: > 0 } f)
                yield return new(LieuPerdu.Recuperation, Path.GetFileName(origine), copie, origine, date, f.Length, logiciel);
        }
    }

    private static (string Origine, string Copie, DateTime Date)? Derniere(string dossier)
    {
        try
        {
            var liste = new FileInfo(Path.Combine(dossier, "entries.json"));
            if (liste is not { Exists: true, Length: < 1 << 20 })
                return null;
            using var json = JsonDocument.Parse(File.ReadAllText(liste.FullName));
            if (!Uri.TryCreate(json.RootElement.GetProperty("resource").GetString(), UriKind.Absolute, out var adresse) || !adresse.IsFile || adresse.IsUnc)
                return null;
            var (id, quand) = json.RootElement.GetProperty("entries").EnumerateArray().Select(e => (e.GetProperty("id").GetString() ?? "", e.GetProperty("timestamp").GetInt64())).MaxBy(e => e.Item2);
            // Un nom de fichier, et rien qui remonte ailleurs.
            return id.Length == 0 || id != Path.GetFileName(id) ? null : (Uri.UnescapeDataString(adresse.LocalPath).TrimStart('/').Replace('/', '\\'), Path.Combine(dossier, id), DateTimeOffset.FromUnixTimeMilliseconds(quand).LocalDateTime);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException) { return null; }
    }

    // --- Sur le PC, ailleurs ---

    public static IReadOnlyList<string> DossiersPersonnels() => new[]
    {
        Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.MyVideos,
    }.Select(Environment.GetFolderPath).Append(Examen.DossierTelechargements()).Where(d => Path.IsPathFullyQualified(d) && Directory.Exists(d)).ToList() is var tous
        ? tous.Where((d, i) => !tous.Where((a, j) => j != i && (j < i || !Chemins.Egaux(a, d))).Any(a => Chemins.EstDans(d, a))).ToList() : [];

    internal static IEnumerable<Piste> SurLePc(IEnumerable<string> dossiers, string cherche, CancellationToken jeton) => dossiers
        .SelectMany(d => ExplorateurFichiers.Fichiers(new DirectoryInfo(d), "*", recursif: true, jeton, Ecarte)).Where(f => RechercheTexte.Contient(f.Name, cherche))
        .Select(f => new Piste(LieuPerdu.SurLePc, f.Name, f.FullName, f.FullName, f.LastWriteTime, f.Length));

    /// <summary>Les données des logiciels et leurs dossiers de travail : personne n'y range un document.</summary>
    internal static bool Ecarte(DirectoryInfo d) => d.Name is "AppData" or "node_modules" || d.Name.StartsWith('.') || (d.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0;

    internal static IEnumerable<Piste> Temporaires(IEnumerable<(string Dossier, int Profondeur)> dossiers, string cherche, CancellationToken jeton) => dossiers.Where(d => Directory.Exists(d.Dossier))
        .SelectMany(d => ExplorateurFichiers.Fichiers(new DirectoryInfo(d.Dossier), "*", recursif: true, jeton, s => Path.GetRelativePath(d.Dossier, s.FullName).Count(c => c == '\\') >= d.Profondeur))
        .Where(f => f.Length > 0 && RechercheTexte.Contient(f.Name, cherche)).Select(f => new Piste(LieuPerdu.Temporaire, f.Name, f.FullName, "", f.LastWriteTime, f.Length));

    // --- L'Historique des fichiers de Windows ---

    private static string? HistoriqueDesFichiers()
    {
        var reglage = new FileInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\FileHistory\Configuration\Config1.xml"));
        return reglage is { Exists: true, Length: < 1 << 20 } ? DossierHistorique(File.ReadAllText(reglage.FullName)) : null;
    }

    internal static string? DossierHistorique(string xml)
    {
        try
        {
            var dossier = XDocument.Parse(xml).Descendants().FirstOrDefault(e => e.Name.LocalName == "TargetBackupStorePath")?.Value.Trim();
            return dossier is not null && Path.IsPathFullyQualified(dossier) ? dossier : null;
        }
        catch (System.Xml.XmlException) { return null; }
    }

    /// <summary>Windows y range « Data\C\Users\claire\Documents\lettre (2026_12_24 09_10_11 UTC).docx ».</summary>
    internal static IEnumerable<Piste> DansLHistorique(string? donnees, string cherche, CancellationToken jeton)
    {
        if (donnees is null || !Directory.Exists(donnees))
            yield break;
        foreach (var f in ExplorateurFichiers.Fichiers(new DirectoryInfo(donnees), "*", recursif: true, jeton))
        {
            var relatif = DateHistorique().Replace(Path.GetRelativePath(donnees, f.FullName), "");
            if (relatif.Length > 2 && relatif[1] == '\\' && RechercheTexte.Contient(Path.GetFileName(relatif), cherche))
                yield return new(LieuPerdu.AncienneVersion, Path.GetFileName(relatif), f.FullName, $"{relatif[0]}:{relatif[1..]}", f.LastWriteTime, f.Length);
        }
    }

    [GeneratedRegex(@" \(\d{4}_\d\d_\d\d \d\d_\d\d_\d\d UTC\)(?=\.[^.\\]*$|$)")]
    private static partial Regex DateHistorique();

    // --- Les anciennes versions de Windows ---

    /// <param name="Racine">« \\?\GLOBALROOT\Device\HarddiskVolumeShadowCopy3\ » : le disque tel qu'il était, en lecture seule.</param>
    internal sealed record Instantane(string Racine, string Lecteur, DateTime Pris);

    private const int InstantanesLus = 8;

    private static IReadOnlyList<Instantane> Instantanes()
    {
        var volumes = DriveInfo.GetDrives().Where(d => d is { IsReady: true, DriveType: DriveType.Fixed }).Select(d => (d.Name, Volume: Volumes.Identifiant(d.Name))).Where(v => v.Volume is not null).ToList();
        using var recherche = new ManagementObjectSearcher("SELECT DeviceObject, VolumeName, InstallDate FROM Win32_ShadowCopy");
        return recherche.Get().Cast<ManagementObject>().Select(o =>
        {
            using (o)
                return (Racine: o["DeviceObject"] as string ?? "", Volume: o["VolumeName"] as string ?? "", Date: ManagementDateTimeConverter.ToDateTime(o["InstallDate"] as string));
        }).Select(i => new Instantane(i.Racine + @"\", volumes.FirstOrDefault(v => string.Equals(v.Volume, i.Volume, StringComparison.OrdinalIgnoreCase)).Name ?? "", i.Date))
            .Where(i => i.Lecteur.Length > 0 && i.Racine.StartsWith(@"\\?\GLOBALROOT\Device\", StringComparison.OrdinalIgnoreCase)).OrderByDescending(i => i.Pris).Take(InstantanesLus).ToList();
    }

    /// <summary>Seulement ce qui a changé depuis : une version identique à celle du PC, ou déjà vue plus récente, n'apprend rien.</summary>
    internal static IEnumerable<Piste> DansLesInstantanes(IEnumerable<Instantane> instantanes, IEnumerable<string> dossiers, string cherche, CancellationToken jeton)
    {
        var vus = new HashSet<(string, DateTime, long)>();
        foreach (var i in instantanes)
            foreach (var dossier in dossiers.Where(d => d.StartsWith(i.Lecteur, StringComparison.OrdinalIgnoreCase)))
                foreach (var f in ExplorateurFichiers.Fichiers(new DirectoryInfo(Path.Combine(i.Racine, dossier[i.Lecteur.Length..])), "*", recursif: true, jeton, Ecarte))
                {
                    if (!RechercheTexte.Contient(f.Name, cherche))
                        continue;
                    var origine = Path.Combine(i.Lecteur, f.FullName[i.Racine.Length..]);
                    if (new FileInfo(origine) is { Exists: true } ici && ici.LastWriteTime == f.LastWriteTime && ici.Length == f.Length || !vus.Add((origine.ToUpperInvariant(), f.LastWriteTime, f.Length)))
                        continue;
                    yield return new(LieuPerdu.AncienneVersion, f.Name, f.FullName, origine, f.LastWriteTime, f.Length);
                }
    }

    // --- Rendre ---

    /// <summary>
    /// Le dossier où ce fichier peut revenir de lui-même ; nul s'il faut choisir. L'endroit d'origine se lit dans des fichiers
    /// que n'importe quel programme peut écrire : il n'ouvre ni Windows ni les programmes à ce qu'ils voudraient y poser.
    /// </summary>
    public static string? Destination(Piste piste)
    {
        if (piste.Lieu == LieuPerdu.SurLePc || piste.Origine.Length == 0 || !Path.IsPathFullyQualified(piste.Origine) || piste.Origine.StartsWith(@"\\", StringComparison.Ordinal))
            return null;
        var complet = Path.GetFullPath(piste.Origine);
        return Interdits.Any(d => Chemins.EstDans(complet, d)) || !Directory.Exists(Path.GetPathRoot(complet)) ? null : complet;
    }

    private static readonly IReadOnlyList<string> Interdits = new[]
    {
        Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData,
    }.Select(Environment.GetFolderPath).Where(d => d.Length > 0).ToList();

    /// <summary>Recopie le fichier trouvé et dit où il est posé. N'écrase rien.</summary>
    /// <exception cref="IOException">Disque plein, copie disparue, dossier qui mène ailleurs.</exception>
    public static string Rendre(Piste piste, string cible) => RetrouverSauvegarde.Rendre(new(piste.Chemin, piste.Date, piste.Taille, null), cible,
        // Un instantané est en lecture seule : personne n'y remplace un dossier, et son chemin ne se compare à aucun autre.
        fige: piste.Lieu == LieuPerdu.AncienneVersion && piste.Chemin.StartsWith(@"\\?\GLOBALROOT\", StringComparison.OrdinalIgnoreCase));
}
