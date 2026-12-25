using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Hygie.Coeur.Systeme;

/// <summary>
/// Vérifie qu'un fichier est bien là où son chemin le dit. Un programme sans droits peut remplacer un dossier de son
/// profil par une jonction vers C:\Windows entre l'instant où Hygie regarde et celui où elle agit ; en administrateur,
/// elle effacerait ou écrirait alors à la place de ce programme. La vérification porte donc sur le fichier déjà ouvert,
/// et l'action passe par la même poignée : il n'y a plus d'instant où le remplacer.
/// </summary>
public static class CheminReel
{
    /// <summary>Sans droits d'administrateur, Hygie ne peut rien de plus que le programme qui la tromperait.</summary>
    internal static bool Exige { get; set; } = Privileges.EstAdministrateur();

    private static readonly string Profil = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private static readonly Dictionary<string, string?> Bases = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Où mène vraiment ce dossier, jonctions suivies ; lui-même si Windows ne le dit pas.</summary>
    internal static string Destination(string dossier)
    {
        using var poignee = CreateFile(dossier, 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero);
        return poignee.IsInvalid ? dossier : De(poignee) ?? dossier;
    }

    /// <summary>Emplacement réel d'un fichier ou dossier ouvert, jonctions et liens suivis.</summary>
    public static string? De(SafeFileHandle poignee)
    {
        var tampon = new char[32768];
        uint n = GetFinalPathNameByHandle(poignee, tampon, (uint)tampon.Length, 0);
        if (n == 0 || n >= tampon.Length)
            return null;
        var chemin = new string(tampon, 0, (int)n);
        return chemin.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ? @"\\" + chemin[8..]
            : chemin.StartsWith(@"\\?\", StringComparison.Ordinal) ? chemin[4..] : chemin;
    }

    /// <summary>
    /// Vrai si rien, sur ce chemin, ne mène ailleurs. Le profil et la racine du lecteur ont le droit d'être déplacés :
    /// l'utilisateur ne peut pas les changer seul.
    /// </summary>
    public static bool EstDirect(SafeFileHandle poignee, string chemin)
    {
        // Un lien ouvert sans être suivi est bien à sa place ; c'est ce qu'on ferait ensuite de son chemin qui irait ailleurs.
        // Les fichiers en nuage ou compressés portent aussi une étiquette, mais sans ce bit : ils ne mènent nulle part.
        const uint MeneAilleurs = 0x20000000;
        if (!GetFileInformationByHandleEx(poignee, AttributsEtEtiquette, out var infos, 8)
            || ((FileAttributes)infos.Attributs).HasFlag(FileAttributes.ReparsePoint) && (infos.Etiquette & MeneAilleurs) != 0
            || De(poignee) is not { } reel)
            return false;
        var attendu = Long(Exact(chemin));
        if (Chemins.Egaux(reel, attendu))
            return true;
        foreach (var depart in new[] { Profil, Path.GetPathRoot(attendu) ?? "" })
            if (depart.Length > 0 && Chemins.EstDans(attendu, depart) && Base(depart) is { } vraie
                && Chemins.Egaux(reel, Path.Combine(vraie, Path.GetRelativePath(depart, attendu))))
                return true;
        return false;
    }

    /// <summary>Le même, pour un chemin. À l'instant où la réponse arrive, elle peut déjà avoir changé : quand c'est possible, tenir le fichier ouvert.</summary>
    public static bool EstDirect(string chemin)
    {
        using var poignee = Ouvrir(chemin, 0);
        return !poignee.IsInvalid && EstDirect(poignee, chemin);
    }

    /// <summary>Supprime ce fichier, ou ce dossier vide, et rien d'autre. Faux si Windows refuse ou si le chemin mène ailleurs.</summary>
    public static bool Supprimer(string chemin, bool dossier = false)
    {
        const uint Effacer = 0x10000, LireAttributs = 0x80, EcrireAttributs = 0x100;
        using var poignee = Ouvrir(chemin, Effacer | LireAttributs | EcrireAttributs) is { IsInvalid: false } p ? p : Ouvrir(chemin, Effacer | LireAttributs);
        if (poignee.IsInvalid || !GetFileInformationByHandleEx(poignee, AttributsEtEtiquette, out var infos, 8))
            return false;
        var attributs = (FileAttributes)infos.Attributs;
        if (attributs.HasFlag(FileAttributes.ReparsePoint) || attributs.HasFlag(FileAttributes.Directory) != dossier)
            return false;
        if (Exige && !EstDirect(poignee, chemin))
        {
            Suivi.Noter("sécurité", $"laissé, son chemin mène ailleurs : {chemin}");
            return false;
        }
        return EffacerOuvert(poignee);
    }

    /// <summary>Efface par la poignée : même en lecture seule, et tout de suite même si un autre programme le lit encore.</summary>
    internal static bool EffacerOuvert(SafeFileHandle poignee)
    {
        uint options = 0x1 | 0x2 | 0x10;  // DELETE, POSIX_SEMANTICS, IGNORE_READONLY_ATTRIBUTE
        if (SetFileInformationByHandle(poignee, DispositionEtendue, ref options, 4))
            return true;
        if (Marshal.GetLastWin32Error() is not (1 or 50 or 87))  // pas NTFS : clé USB, partage
            return false;
        // Ces disques refusent un fichier en lecture seule : l'attribut s'enlève d'abord. Les dates à zéro restent comme elles sont.
        var ordinaire = new FILE_BASIC_INFO { Attributs = 0x80 };
        SetFileInformationByHandle(poignee, AttributsSeuls, ref ordinaire, (uint)Marshal.SizeOf<FILE_BASIC_INFO>());
        uint oui = 1;
        return SetFileInformationByHandle(poignee, Disposition, ref oui, 1);
    }

    /// <summary>
    /// Change le nom du fichier ouvert, dans son dossier. Par ntdll : SetFileInformationByHandle lit un nom sans dossier
    /// depuis le dossier de travail d'Hygie, et y déplacerait le fichier, ou échouerait s'il est sur un autre disque.
    /// </summary>
    internal static void Renommer(SafeFileHandle poignee, string nom)
    {
        // FILE_RENAME_INFO : remplacer (aligné sur un pointeur), dossier, longueur, nom.
        var octets = Encoding.Unicode.GetBytes(nom);
        var bloc = new byte[IntPtr.Size * 2 + 4 + octets.Length + 2];
        BitConverter.TryWriteBytes(bloc.AsSpan(IntPtr.Size * 2), octets.Length);
        octets.CopyTo(bloc, IntPtr.Size * 2 + 4);
        int etat = NtSetInformationFile(poignee, out _, bloc, (uint)bloc.Length, Renommage);
        if (etat < 0)
            throw new IOException(new Win32Exception((int)RtlNtStatusToDosError(etat)).Message);
    }

    /// <summary>
    /// Le chemin entier, sans les corrections de Windows quand elles changeraient de fichier : il lit « lettre. » comme
    /// « lettre », « dossier\... » comme « dossier », et « con.txt » comme la console. Agir sur ces noms toucherait le voisin.
    /// </summary>
    internal static string Exact(string chemin)
    {
        if (chemin.StartsWith(@"\\?\", StringComparison.Ordinal))
            chemin = chemin.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ? @"\\" + chemin[8..] : chemin[4..];
        var complet = Path.GetFullPath(chemin);
        return Path.IsPathFullyQualified(chemin) && !chemin.Contains('/') && (complet.StartsWith(@"\\.\", StringComparison.Ordinal)
            || chemin.Split('\\').Any(m => m.Length > 0 && m[^1] is '.' or ' ' && m is not ("." or ".."))) ? chemin : complet;
    }

    /// <summary>Ouvre sans suivre un lien posé au bout du chemin, dossiers compris.</summary>
    internal static SafeFileHandle Ouvrir(string chemin, uint acces, uint partage = 7)
    {
        var complet = Exact(chemin);
        if (complet.Length > 2 && complet[1] == ':')
            complet = @"\\?\" + complet;
        return CreateFile(complet, acces, partage, IntPtr.Zero, 3, 0x02000000 | 0x00200000, IntPtr.Zero);
    }

    private static string? Base(string depart)
    {
        lock (Bases)
        {
            if (!Bases.TryGetValue(depart, out var vraie))
            {
                using var poignee = CreateFile(depart, 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero);
                Bases[depart] = vraie = poignee.IsInvalid ? null : De(poignee);
            }
            return vraie;
        }
    }

    /// <summary>Noms courts (PRENOM~1) développés : Windows rend toujours les longs.</summary>
    private static string Long(string chemin)
    {
        if (!chemin.Contains('~'))
            return chemin;
        var tampon = new char[32768];
        uint n = GetLongPathName(chemin, tampon, (uint)tampon.Length);
        return n == 0 || n >= tampon.Length ? chemin : new string(tampon, 0, (int)n);
    }

    private const int Renommage = 10;  // FileRenameInformation, numérotation de ntdll
    private const int AttributsSeuls = 0, Disposition = 4, AttributsEtEtiquette = 9, DispositionEtendue = 21;

    private struct FILE_BASIC_INFO
    {
        public long Creation, Acces, Ecriture, Changement;
        public uint Attributs;
    }

    private struct FILE_ATTRIBUTE_TAG_INFO
    {
        public uint Attributs, Etiquette;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
    private static extern SafeFileHandle CreateFile(string nom, uint acces, uint partage, IntPtr securite, uint creation, uint options, IntPtr modele);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetFinalPathNameByHandleW")]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle fichier, [Out] char[] chemin, uint taille, uint options);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetLongPathNameW")]
    private static extern uint GetLongPathName(string court, [Out] char[] chemin, uint taille);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle fichier, int genre, out FILE_ATTRIBUTE_TAG_INFO infos, uint taille);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle fichier, int genre, ref uint infos, uint taille);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle fichier, int genre, ref FILE_BASIC_INFO infos, uint taille);

    [DllImport("ntdll.dll")]
    private static extern int NtSetInformationFile(SafeFileHandle fichier, out IO_STATUS_BLOCK etat, byte[] infos, uint taille, int genre);

    [DllImport("ntdll.dll")]
    private static extern uint RtlNtStatusToDosError(int etat);

    private struct IO_STATUS_BLOCK
    {
        public IntPtr Etat, Information;
    }
}

/// <summary>Qui peut remplacer un programme ? Sert à Hygie administrateur avant d'en lancer un, et à la page Sécurité.</summary>
public static class Emplacement
{
    private const int Creer = 0x2 | 0x4, RetirerDedans = 0x40, Retirer = 0x10000, Posseder = 0x40000 | 0x80000, Generiques = 0x10000000 | 0x40000000;

    // Administrateurs, système, TrustedInstaller ; « Créateur propriétaire » ne désigne que celui qui possède déjà.
    private static readonly string[] Surs = ["S-1-5-32-544", "S-1-5-18", "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464", "S-1-3-0", "S-1-3-4"];

    /// <summary>
    /// Vrai si seul un administrateur peut remplacer ce programme, poser un fichier à côté (Windows le chargerait peut-être
    /// avec lui) ou échanger un des dossiers qui y mènent. Dans le doute, faux.
    /// </summary>
    public static bool EstProtege(string programme) => Juger(programme, servicesSurs: false) == true;

    /// <summary>Vrai si un programme sans droits peut prendre sa place. Dans le doute, faux aussi : on n'accuse pas sans preuve.</summary>
    public static bool EstRemplacable(string programme) => Juger(programme, servicesSurs: true) == false;

    /// <summary>
    /// Rend le programme, et les fichiers de son dossier, aux seuls administrateurs : ils reprennent les droits du dossier
    /// qui les contient. Refuse si un de ces dossiers est lui-même ouvert, car le geste ne servirait à rien.
    /// </summary>
    /// <returns>Le nombre de fichiers repris.</returns>
    /// <exception cref="InvalidOperationException">Le dossier lui-même est modifiable.</exception>
    public static int Reprendre(string programme) => Reprendre(programme, new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));

    internal static int Reprendre(string programme, SecurityIdentifier maitre)
    {
        var dossier = Path.GetDirectoryName(Path.GetFullPath(programme))!;
        if (!PeutReprendre(programme))
            throw new InvalidOperationException($"{dossier} est lui-même ouvert aux programmes sans droits : c'est à l'installateur de ce logiciel de le corriger.");
        int repris = 0;
        foreach (var fichier in new DirectoryInfo(dossier).EnumerateFiles().Where(f => !f.Attributes.HasFlag(FileAttributes.ReparsePoint)))
        {
            if (DroitsSurs(fichier.GetAccessControl(Parties), Creer | Retirer | Posseder))
                continue;
            // Le propriétaire d'abord : c'est de lui que viennent une partie des droits hérités.
            var droits = new FileSecurity();
            droits.SetOwner(maitre);
            fichier.SetAccessControl(droits);
            droits = new FileSecurity();
            droits.SetAccessRuleProtection(isProtected: false, preserveInheritance: false);
            fichier.SetAccessControl(droits);
            repris++;
        }
        return repris;
    }

    /// <summary>Vrai si seuls les fichiers sont ouverts, pas les dossiers qui y mènent.</summary>
    public static bool PeutReprendre(string programme)
    {
        try { return Path.GetDirectoryName(Path.GetFullPath(programme)) is { } dossier && CheminReel.EstDirect(dossier) && DossiersSurs(new DirectoryInfo(dossier)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or SystemException) { return false; }
    }

    private static bool DossiersSurs(DirectoryInfo? dossier, bool servicesSurs = false)
    {
        for (bool voisin = true; dossier is not null; dossier = dossier.Parent, voisin = false)
            if (!DroitsSurs(dossier.GetAccessControl(Parties), RetirerDedans | Posseder | (voisin ? Creer : 0) | (dossier.Parent is null ? 0 : Retirer), servicesSurs))
                return false;
        return true;
    }

    /// <summary>Nul si Windows ne laisse pas lire les droits, comme pour les applications du Microsoft Store.</summary>
    private static bool? Juger(string programme, bool servicesSurs)
    {
        try
        {
            var complet = Path.GetFullPath(programme);
            if (!File.Exists(complet) || !CheminReel.EstDirect(complet))
                return null;
            return DroitsSurs(new FileInfo(complet).GetAccessControl(Parties), Creer | Retirer | Posseder, servicesSurs) && DossiersSurs(new FileInfo(complet).Directory, servicesSurs);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or SystemException) { return null; }
    }

    /// <summary>Vrai si n'importe quel programme de l'utilisateur peut créer un fichier dans ce dossier.</summary>
    public static bool AccueilleDesFichiers(string dossier)
    {
        try { return Directory.Exists(dossier) && !DroitsSurs(new DirectoryInfo(dossier).GetAccessControl(Parties), 0x2 | Posseder, servicesSurs: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }

    /// <summary>
    /// Vrai si n'importe quel programme peut faire naître ce fichier, absent aujourd'hui, en recréant au besoin les dossiers
    /// qui y mènent. Tout compte a le droit de créer un dossier à la racine du disque.
    /// </summary>
    public static bool PeutNaitre(string programme)
    {
        try
        {
            var dossier = Path.GetDirectoryName(Path.GetFullPath(programme));
            if (File.Exists(programme))
                return false;
            bool voisin = true;
            for (; dossier is not null && !Directory.Exists(dossier); dossier = Path.GetDirectoryName(dossier))
                voisin = false;
            return dossier is not null && !DroitsSurs(new DirectoryInfo(dossier).GetAccessControl(Parties), (voisin ? 0x2 : 0x4) | Posseder, servicesSurs: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or SystemException) { return false; }
    }

    // Tout le monde, anonyme, présents devant l'écran, connectés, utilisateurs, invités, comptes locaux.
    private static readonly string[] ToutLeMonde = ["S-1-1-0", "S-1-5-7", "S-1-5-4", "S-1-5-11", "S-1-5-32-545", "S-1-5-32-546", "S-1-2-0"];

    internal static bool EstToutLeMonde(SecurityIdentifier compte) => ToutLeMonde.Contains(compte.Value, StringComparer.Ordinal);

    private const AccessControlSections Parties = AccessControlSections.Access | AccessControlSections.Owner;

    /// <param name="servicesSurs">Vrai pour se fier aussi aux comptes de service : aucun programme de l'utilisateur ne peut les prendre.</param>
    internal static bool DroitsSurs(FileSystemSecurity droits, int interdits, bool servicesSurs = false)
    {
        if (droits.GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier maitre || !Sur(maitre, servicesSurs))
            return false;
        return !droits.GetAccessRules(true, true, typeof(SecurityIdentifier)).OfType<FileSystemAccessRule>()
            .Any(r => r.AccessControlType == AccessControlType.Allow && !r.PropagationFlags.HasFlag(PropagationFlags.InheritOnly)
                && ((int)r.FileSystemRights & (interdits | Generiques)) != 0 && !Sur((SecurityIdentifier)r.IdentityReference, servicesSurs));
    }

    private static bool Sur(SecurityIdentifier compte, bool services) => Surs.Contains(compte.Value, StringComparer.Ordinal)
        || services && (compte.Value is "S-1-5-19" or "S-1-5-20" || compte.Value.StartsWith("S-1-5-80-", StringComparison.Ordinal) || compte.Value.StartsWith("S-1-5-99-", StringComparison.Ordinal));
}
