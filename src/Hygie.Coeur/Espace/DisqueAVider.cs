using System.Security.Cryptography;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Espace;

/// <summary>Un fichier du disque dont Hygie n'a trouvé aucun autre exemplaire.</summary>
/// <param name="PeutEtreEnLigne">Un fichier du même nom et de la même taille n'est gardé qu'en ligne : le comparer le téléchargerait.</param>
public sealed record FichierSeul(string Chemin, long Taille, DateTime Date, bool PeutEtreEnLigne);

/// <param name="Seuls">Ceux qui n'existent que là.</param>
/// <param name="Retrouves">Ceux dont un exemplaire est ailleurs.</param>
/// <param name="UnSeulAilleurs">Parmi eux, ceux qui n'auront plus qu'un exemplaire, sur le PC ou dans la sauvegarde.</param>
/// <param name="Illisibles">Que le disque ne rend plus, ou que Windows refuse de lire.</param>
/// <param name="Laisses">Les dossiers de Windows et des programmes, pas regardés.</param>
/// <param name="AvecSauvegarde">Une sauvegarde d'Hygie, sur un autre disque, a été regardée aussi.</param>
public sealed record BilanDisque(string Racine, IReadOnlyList<FichierSeul> Seuls, int Retrouves, int UnSeulAilleurs, IReadOnlyList<string> Illisibles, IReadOnlyList<string> Laisses, bool AvecSauvegarde)
{
    public long Taille => Seuls.Sum(s => s.Taille);

    /// <summary>Rien n'a été laissé de côté qui pourrait compter.</summary>
    public bool ToutEstAilleurs => Seuls.Count == 0 && Illisibles.Count == 0;
}

public sealed record BilanRecuperation(int Copies, long Octets, string Dossier, IReadOnlyList<string> Refuses);

/// <summary>
/// Avant d'effacer un vieux disque ou une clé : ce qui n'existe que dessus. Un fichier ne compte pour retrouvé que si un
/// autre a la même taille et le même contenu ; son nom n'y fait rien. Hygie n'efface rien.
/// </summary>
public static class DisqueAVider
{
    private const int Morceau = 64 * 1024, Morceaux = 8;

    /// <summary>
    /// En dessous, tout est comparé. Au-dessus, huit morceaux répartis suffisent si les deux fichiers ont aussi la même date,
    /// que toute copie garde ; sinon tout est lu : une base de données modifiée au milieu passerait pour sa vieille copie.
    /// </summary>
    internal const long ToutLire = 4L << 20;

    private static readonly HashSet<string> DeWindows = new(["Windows", "Windows.old", "Program Files", "Program Files (x86)", "ProgramData", "System Volume Information", "$Recycle.Bin", "Recovery", "PerfLogs", "$WinREAgent", "Boot", "EFI", "MSOCache", "Config.Msi", "Documents and Settings"], StringComparer.OrdinalIgnoreCase);

    /// <param name="entier">Comparer chaque octet, et non des morceaux.</param>
    /// <exception cref="IOException">Le disque n'est plus là.</exception>
    public static BilanDisque Comparer(string racine, bool entier, IProgress<(double Part, int Vus, int Total)>? avance, CancellationToken jeton)
    {
        var sauvegardes = Preferences.Lire().Sauvegardes.Where(s => s.EstChoisie).Select(s => Volumes.Retrouver(s.Volume)).OfType<string>().Select(ReglageSauvegarde.Racine).ToList();
        return Comparer(racine, FichierPerdu.DossiersPersonnels(), sauvegardes, entier, avance, jeton);
    }

    internal static BilanDisque Comparer(string racine, IReadOnlyList<string> pc, IReadOnlyList<string> sauvegardes, bool entier, IProgress<(double Part, int Vus, int Total)>? avance, CancellationToken jeton)
    {
        if (!Directory.Exists(racine))
            throw new IOException($"{racine} n'est plus là : rebranche-le.");
        var laisses = new List<string>();
        var fichiers = new List<FileInfo>();
        var refuses = new List<string>();
        Parcourir(racine, fichiers, laisses, refuses, jeton);
        // Par taille : seuls ceux qui ont exactement la même peuvent être les mêmes.
        var tailles = fichiers.Select(f => f.Length).ToHashSet();
        var ailleurs = new Dictionary<long, List<Exemplaire>>();
        var enLigne = new HashSet<(string, long)>();
        // Ce qui est sur ce même disque s'effacera avec lui : ce n'est pas un autre exemplaire.
        var vraie = CheminReel.Destination(racine);
        (pc, sauvegardes) = (pc.Where(Ailleurs).ToList(), sauvegardes.Where(Ailleurs).ToList());
        bool Ailleurs(string dossier) => Directory.Exists(dossier) && !Chemins.EstDans(dossier, racine) && !Chemins.EstDans(CheminReel.Destination(dossier), vraie);
        foreach (var (dossiers, sauvegarde) in new[] { (pc, false), (sauvegardes, true) })
            foreach (var f in dossiers.SelectMany(d => ExplorateurFichiers.Fichiers(new DirectoryInfo(d), "*", recursif: true, jeton, x => sauvegarde ? x.Name.Equals(CopieSauvegarde.DossierVersions, StringComparison.OrdinalIgnoreCase) : FichierPerdu.Ecarte(x))))
                if (Chemins.EstDans(f.FullName, racine))
                    continue;
                else if (CopieSauvegarde.EstEnLigne(f))
                    enLigne.Add((f.Name.ToUpperInvariant(), f.Length));
                else if (tailles.Contains(f.Length))
                    (ailleurs.TryGetValue(f.Length, out var liste) ? liste : ailleurs[f.Length] = []).Add(new(f.FullName, f.LastWriteTimeUtc, sauvegarde));

        var (seuls, illisibles) = (new List<FichierSeul>(), refuses);
        int retrouves = 0, unSeul = 0, vus = 0;
        double total = Math.Max(1, fichiers.Sum(f => (double)Cout(f.Length, entier))), fait = 0;
        foreach (var f in fichiers)
        {
            jeton.ThrowIfCancellationRequested();
            var trouve = f.Length == 0 ? null : Chercher(f, ailleurs.GetValueOrDefault(f.Length), entier, jeton);
            if (trouve is { Lu: false })
                illisibles.Add(f.FullName);
            else if (trouve is { } t && (t.SurLePc || t.EnSauvegarde))
            {
                retrouves++;
                if (t.SurLePc != t.EnSauvegarde)
                    unSeul++;
            }
            else if (f.Length > 0)
                seuls.Add(new(f.FullName, f.Length, f.LastWriteTime, enLigne.Contains((f.Name.ToUpperInvariant(), f.Length))));
            avance?.Report(((fait += Cout(f.Length, entier)) / total, ++vus, fichiers.Count));
        }
        Suivi.Noter("disque à vider", $"{fichiers.Count} fichiers, {seuls.Count} seuls, {illisibles.Count} illisibles");
        return new(racine, seuls, retrouves, unSeul, illisibles, laisses, sauvegardes.Count > 0);
    }

    private static long Cout(long taille, bool entier) => 4096 + (entier || taille <= ToutLire ? taille : Morceau * Morceaux);

    /// <summary>Un dossier refusé se dit : on ne peut pas jurer de ce qu'il contient.</summary>
    private static void Parcourir(string racine, List<FileInfo> fichiers, List<string> laisses, List<string> refuses, CancellationToken jeton)
    {
        var tout = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false };
        var aVoir = new Stack<(DirectoryInfo Dossier, bool AuDebut)>([(new DirectoryInfo(racine), true)]);
        while (aVoir.TryPop(out var ici))
        {
            jeton.ThrowIfCancellationRequested();
            FileSystemInfo[] contenu;
            try { contenu = ici.Dossier.GetFileSystemInfos("*", tout); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                refuses.Add(ici.Dossier.FullName);
                continue;
            }
            foreach (var e in contenu)
                if (e is DirectoryInfo d)
                {
                    if (ici.AuDebut && DeWindows.Contains(d.Name) || d.Name.Equals("AppData", StringComparison.OrdinalIgnoreCase) || d.Name is "node_modules")
                    {
                        if (d.Name[0] != '$' && !d.Name.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase))
                            laisses.Add(d.FullName);
                    }
                    else if (!ExplorateurFichiers.EstPointAnalyse(d.Attributes))
                        aVoir.Push((d, false));
                }
                else if (e is FileInfo f && !SansInteret(f, ici.AuDebut))
                    fichiers.Add(f);
        }
    }

    private static bool SansInteret(FileInfo f, bool auDebut) => f.Name.ToLowerInvariant() is "thumbs.db" or "desktop.ini" or ".ds_store" || f.Name.StartsWith("._", StringComparison.Ordinal)
        || auDebut && f.Name.ToLowerInvariant() is "pagefile.sys" or "hiberfil.sys" or "swapfile.sys" or "bootmgr" or "bootnxt" or "dumpstack.log.tmp";

    /// <summary>Les cartes et les vieilles clés arrondissent les dates à deux secondes.</summary>
    private static bool MemeDate(DateTime a, DateTime b) => (a - b).Duration() <= TimeSpan.FromSeconds(2);

    private sealed class Exemplaire(string chemin, DateTime date, bool sauvegarde)
    {
        private byte[]? _empreinte, _entiere;
        private bool _lu, _toutLu;
        public DateTime Date => date;
        public bool Sauvegarde => sauvegarde;

        /// <summary>Lue une fois ; un exemplaire qui ne se lit pas n'en est pas un.</summary>
        public byte[]? Empreinte(bool entier, CancellationToken jeton)
        {
            if (!_lu)
                (_empreinte, _lu) = (DisqueAVider.Empreinte(chemin, entier, jeton), true);
            return _empreinte;
        }

        public byte[]? Entiere(CancellationToken jeton)
        {
            if (!_toutLu)
                (_entiere, _toutLu) = (DisqueAVider.Empreinte(chemin, true, jeton), true);
            return _entiere;
        }
    }

    private static (bool Lu, bool SurLePc, bool EnSauvegarde)? Chercher(FileInfo f, List<Exemplaire>? candidats, bool entier, CancellationToken jeton)
    {
        if (candidats is null)
            return null;
        if (Empreinte(f.FullName, entier, jeton) is not { } sien)
            return (false, false, false);
        byte[]? tout = null;
        bool Trouve(bool sauvegarde) => candidats.Where(c => c.Sauvegarde == sauvegarde).OrderByDescending(c => MemeDate(c.Date, f.LastWriteTimeUtc)).Any(c => c.Empreinte(entier, jeton) is { } e && e.AsSpan().SequenceEqual(sien)
            && (entier || f.Length <= ToutLire || MemeDate(c.Date, f.LastWriteTimeUtc) || c.Entiere(jeton) is { } sienne && (tout ??= Empreinte(f.FullName, true, jeton)) is { } t && t.AsSpan().SequenceEqual(sienne)));
        return (true, Trouve(false), Trouve(true));
    }

    /// <summary>Nulle si le fichier ne se lit pas.</summary>
    internal static byte[]? Empreinte(string fichier, bool entier, CancellationToken jeton)
    {
        try
        {
            using var flux = new FileStream(fichier, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, entier ? FileOptions.SequentialScan : FileOptions.None);
            using var calcul = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long taille = flux.Length;
            if (entier || taille <= ToutLire)
            {
                var tampon = new byte[1 << 20];
                while (flux.Read(tampon) is > 0 and var n)
                {
                    jeton.ThrowIfCancellationRequested();
                    calcul.AppendData(tampon, 0, n);
                }
            }
            else
            {
                // Du premier octet au dernier : la fin d'une vidéo coupée ou d'une copie remplie de zéros se voit.
                var tampon = new byte[Morceau];
                for (int i = 0; i < Morceaux; i++)
                {
                    jeton.ThrowIfCancellationRequested();
                    flux.Position = (taille - Morceau) / (Morceaux - 1) * i + (i == Morceaux - 1 ? (taille - Morceau) % (Morceaux - 1) : 0);
                    flux.ReadExactly(tampon);
                    calcul.AppendData(tampon);
                }
            }
            return calcul.GetHashAndReset();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    // --- Récupérer ---

    /// <summary>Un dossier neuf dans Documents, pour que rien ne se mêle à ce qui y est.</summary>
    public static string DossierDArrivee(string racine, DateTime maintenant)
    {
        var nom = PapiersPc.NomDeDossier($"Repris de {(new DriveInfo(Path.GetPathRoot(racine)!) is { IsReady: true, VolumeLabel: { Length: > 0 } etiquette } ? etiquette : Path.GetPathRoot(racine)![..1])} {maintenant:yyyy-MM-dd}");
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return Enumerable.Range(1, 999).Select(i => Path.Combine(documents, i == 1 ? nom : $"{nom} ({i})")).First(d => !Path.Exists(d));
    }

    /// <summary>Copie ces fichiers dans ce dossier, rangés comme sur le disque, et relit chaque copie. N'écrase rien.</summary>
    /// <exception cref="IOException">Plus assez de place.</exception>
    public static BilanRecuperation Recuperer(string racine, IReadOnlyList<FichierSeul> fichiers, string arrivee, IProgress<double>? avance, CancellationToken jeton)
    {
        long total = fichiers.Sum(f => f.Taille), octets = 0, passes = 0;
        if (Volumes.Libre(Path.GetPathRoot(arrivee)!) is { } libre && total + (1L << 30) > libre)
            throw new IOException($"Il faudrait {FormatTaille.Texte(total)}, et le disque du PC n'a que {FormatTaille.Texte(libre)} de libres.");
        int copies = 0;
        var refuses = new List<string>();
        using var tenus = new DossiersTenus();
        foreach (var f in fichiers)
        {
            jeton.ThrowIfCancellationRequested();
            var cible = Path.GetFullPath(Path.Combine(arrivee, Path.GetRelativePath(racine, f.Chemin)));
            var provisoire = Path.Combine(Path.GetDirectoryName(cible)!, $".{Guid.NewGuid():N}{DossierTenu.Partiel}");
            try
            {
                if (!Chemins.EstDans(cible, arrivee))
                    throw new IOException("Son chemin sort du disque.");
                tenus.Tenir(Path.GetDirectoryName(cible)!);
                using var lue = DossierTenu.Lire(f.Chemin);
                File.Copy(f.Chemin, provisoire);
                if (Empreinte(f.Chemin, true, jeton) is not { } sienne || Empreinte(provisoire, true, jeton) is not { } copie || !sienne.AsSpan().SequenceEqual(copie))
                    throw new IOException("La copie ne rend pas ce que le disque a donné.");
                File.Move(provisoire, cible, overwrite: false);
                (copies, octets) = (copies + 1, octets + f.Taille);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                refuses.Add($"{f.Chemin} : {e.Message.Trim()}");
            }
            finally
            {
                if (File.Exists(provisoire))
                    ExplorateurFichiers.SupprimerFichier(provisoire);
            }
            avance?.Report((double)(passes += f.Taille) / Math.Max(1, total));
        }
        Suivi.Noter("disque à vider", $"{copies} fichiers repris, {refuses.Count} refusés");
        return new(copies, octets, arrivee, refuses);
    }
}
