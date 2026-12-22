using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Hygie.Coeur.Systeme;

/// <summary>
/// Envoi à la Corbeille par l'API du shell : ce qui est retiré par les modules Programmes,
/// Démarrage ou Espace disque reste récupérable. Seul le module Nettoyage supprime définitivement,
/// et uniquement des caches et des temporaires.
/// </summary>
public static class Corbeille
{
    public static bool Envoyer(IEnumerable<string> chemins)
    {
        var liste = chemins.Where(c => File.Exists(c) || Directory.Exists(c)).ToList();
        // Windows déplace par le chemin : en administrateur, il ne doit mener que là où il le dit.
        if (CheminReel.Exige && liste.RemoveAll(c => !CheminReel.EstDirect(c)) is > 0 and var ailleurs)
        {
            Suivi.Noter("sécurité", $"{ailleurs} élément(s) laissé(s) : leur chemin mène ailleurs");
            if (liste.Count == 0)
                return false;
        }
        if (liste.Count == 0)
            return true;
        var operation = new SHFILEOPSTRUCT
        {
            wFunc = FO_DELETE,
            // Liste terminée par deux caractères nuls, comme l'exige l'API.
            pFrom = string.Join('\0', liste) + "\0\0",
            fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI | FOF_WANTNUKEWARNING,
        };
        int code = SHFileOperation(ref operation);
        Suivi.Noter("corbeille", $"{liste.Count} élément(s), code {code}{(operation.fAnyOperationsAborted ? ", interrompu" : "")} : {string.Join(" ; ", liste.Take(50))}");
        return code == 0 && !operation.fAnyOperationsAborted;
    }

    /// <param name="Refuses">Ne tiennent pas dans la Corbeille de leur lecteur : Windows les effacerait pour de bon.</param>
    /// <param name="ChasseAnciens">La Corbeille les reçoit, mais oublie ses plus vieux éléments pour leur faire place.</param>
    public sealed record Place(IReadOnlyList<string> Acceptes, IReadOnlyList<string> Refuses, bool ChasseAnciens);

    /// <summary>Ce que la Corbeille peut recevoir sans rien effacer de ce qu'on lui envoie ensemble.</summary>
    public static Place Prevoir(IEnumerable<(string Chemin, long Taille)> elements) =>
        Prevoir(elements, Capacite, racine => Nettoyage.CategorieCorbeille.Occupation(racine));

    internal static Place Prevoir(IEnumerable<(string Chemin, long Taille)> elements, Func<string, long?> capacite, Func<string, long> occupation)
    {
        List<string> acceptes = [], refuses = [];
        bool chasse = false;
        foreach (var lecteur in elements.GroupBy(e => Path.GetPathRoot(e.Chemin) ?? "", StringComparer.OrdinalIgnoreCase))
        {
            long? place = capacite(lecteur.Key);
            long total = 0;
            foreach (var (chemin, taille) in lecteur)
            {
                if (place is { } p && total + taille > p)
                {
                    refuses.Add(chemin);
                    continue;
                }
                total += taille;
                acceptes.Add(chemin);
            }
            chasse |= total > 0 && place is { } c && occupation(lecteur.Key) + total > c;
        }
        return new Place(acceptes, refuses, chasse);
    }

    /// <summary>Contenance en octets de la Corbeille du lecteur ; zéro si elle est désactivée, nul si inconnue.</summary>
    public static long? Capacite(string chemin)
    {
        var volume = new StringBuilder(64);
        if (Path.GetPathRoot(Path.GetFullPath(chemin)) is not { Length: > 0 } racine || !GetVolumeNameForVolumeMountPoint(racine, volume, volume.Capacity))
            return null;
        var id = volume.ToString().Replace(@"\\?\Volume", "").TrimEnd('\\');
        using var cle = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\{id}");
        return cle?.GetValue("NukeOnDelete") is 1 ? 0 : cle?.GetValue("MaxCapacity") is int mo ? (long)(uint)mo << 20 : null;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetVolumeNameForVolumeMountPointW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeNameForVolumeMountPoint(string point, StringBuilder volume, int taille);

    private const uint FO_DELETE = 3;
    private const ushort FOF_SILENT = 0x4;
    private const ushort FOF_NOCONFIRMATION = 0x10;
    private const ushort FOF_ALLOWUNDO = 0x40;
    private const ushort FOF_NOERRORUI = 0x400;
    private const ushort FOF_WANTNUKEWARNING = 0x4000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT lpFileOp);
}

/// <summary>
/// Sauvegardes prises avant toute suppression dans le registre ou le Planificateur de tâches, dans
/// %LocalAppData%\Hygie\sauvegardes. Un double clic sur un .reg le restaure.
/// </summary>
public static class Sauvegardes
{
    public static string Dossier { get; set; } = Path.Combine(Produit.Donnees, "sauvegardes");

    public static string NouveauFichier(string prefixe, string extension)
    {
        Directory.CreateDirectory(Dossier);
        var nom = string.Concat($"{prefixe}-{DateTime.Now:yyyyMMdd-HHmmss-fff}".Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        Suivi.Noter("sauvegarde", nom + extension);
        return Path.Combine(Dossier, nom + extension);
    }

    /// <summary>Exporte une clé entière (valeurs et sous-clés) au format .reg de l'Éditeur du Registre.</summary>
    public static string ExporterCle(RegistryKey racine, string sousCle, string prefixe)
    {
        var chemin = NouveauFichier(prefixe, ".reg");
        var texte = new StringBuilder("Windows Registry Editor Version 5.00\r\n");
        using (var cle = racine.OpenSubKey(sousCle))
            if (cle is not null)
                EcrireCle(texte, cle);
        DossierDonnees.EcrireSauvegarde(chemin, texte.ToString());
        return chemin;
    }

    /// <summary>Exporte une seule valeur d'une clé.</summary>
    public static string ExporterValeur(RegistryKey racine, string sousCle, string nomValeur, string prefixe)
    {
        var chemin = NouveauFichier(prefixe, ".reg");
        var texte = new StringBuilder("Windows Registry Editor Version 5.00\r\n\r\n");
        using (var cle = racine.OpenSubKey(sousCle))
        {
            texte.Append('[').Append(racine.Name).Append('\\').Append(sousCle).Append("]\r\n");
            if (cle is not null)
                texte.Append(LigneValeur(cle, nomValeur)).Append("\r\n");
        }
        DossierDonnees.EcrireSauvegarde(chemin, texte.ToString());
        return chemin;
    }

    /// <summary>Exporte ensemble des clés entières (valeur nulle) et des valeurs seules, dans un même fichier.</summary>
    public static string Exporter(IEnumerable<(RegistryKey Racine, string SousCle, string? Valeur)> entrees, string prefixe)
    {
        var chemin = NouveauFichier(prefixe, ".reg");
        var texte = new StringBuilder("Windows Registry Editor Version 5.00\r\n");
        foreach (var groupe in entrees.GroupBy(e => (e.Racine.Name, e.SousCle)))
        {
            using var cle = groupe.First().Racine.OpenSubKey(groupe.Key.SousCle);
            if (cle is null)
                continue;
            if (groupe.Any(e => e.Valeur is null))
            {
                EcrireCle(texte, cle);
                continue;
            }
            texte.Append("\r\n[").Append(cle.Name).Append("]\r\n");
            // Windows ne distingue pas « Path » de « PATH » : la sauvegarde non plus, sinon la valeur partirait sans copie.
            var noms = cle.GetValueNames().ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var valeur in groupe.Select(e => e.Valeur!).Distinct(StringComparer.OrdinalIgnoreCase).Where(noms.Contains))
                texte.Append(LigneValeur(cle, valeur)).Append("\r\n");
        }
        DossierDonnees.EcrireSauvegarde(chemin, texte.ToString());
        return chemin;
    }

    private static void EcrireCle(StringBuilder texte, RegistryKey cle)
    {
        texte.Append("\r\n[").Append(cle.Name).Append("]\r\n");
        foreach (var nom in cle.GetValueNames())
            texte.Append(LigneValeur(cle, nom)).Append("\r\n");
        foreach (var nomSousCle in cle.GetSubKeyNames())
        {
            using var sousCle = cle.OpenSubKey(nomSousCle);
            if (sousCle is not null)
                EcrireCle(texte, sousCle);
        }
    }

    internal static string LigneValeur(RegistryKey cle, string nom)
    {
        var entete = nom.Length == 0 ? "@" : $"\"{Echapper(nom)}\"";
        // Type et octets tels que Windows les garde : .NET confond les types rares et refait les autres.
        var (type, octets) = Brut(cle, nom);
        return type switch
        {
            TexteRegistre when TexteSimple(octets) is { } texte => $"{entete}=\"{Echapper(texte)}\"",
            EntierRegistre when octets.Length == 4 => $"{entete}=dword:{BitConverter.ToUInt32(octets):x8}",
            BinaireRegistre => $"{entete}=hex:{Hex(octets)}",
            _ => $"{entete}=hex({type:x}):{Hex(octets)}",
        };
    }

    private const uint TexteRegistre = 1, BinaireRegistre = 3, EntierRegistre = 4;  // REG_SZ, REG_BINARY, REG_DWORD

    /// <summary>Nul si le texte ne tient pas entre guillemets sur une ligne de .reg : il s'écrit alors en octets.</summary>
    private static string? TexteSimple(byte[] octets)
    {
        if (octets.Length < 2 || octets.Length % 2 != 0 || octets[^1] != 0 || octets[^2] != 0)
            return null;
        var texte = Encoding.Unicode.GetString(octets, 0, octets.Length - 2);
        return texte.AsSpan().IndexOfAny('\r', '\n', '\0') < 0 ? texte : null;
    }

    private static (uint Type, byte[] Octets) Brut(RegistryKey cle, string nom)
    {
        const int PlusDeDonnees = 234;
        int taille = 0;
        int erreur = RegQueryValueEx(cle.Handle, nom, IntPtr.Zero, out uint type, null, ref taille);
        while (erreur is 0 or PlusDeDonnees)
        {
            var octets = new byte[taille];
            erreur = RegQueryValueEx(cle.Handle, nom, IntPtr.Zero, out type, octets, ref taille);
            if (erreur == 0)
                return (type, octets[..taille]);
        }
        throw new IOException($"Valeur « {nom} » illisible dans {cle.Name} (erreur {erreur}).");
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegQueryValueExW")]
    private static extern int RegQueryValueEx(Microsoft.Win32.SafeHandles.SafeRegistryHandle cle, string nom, IntPtr reserve, out uint type,
        [Out] byte[]? octets, ref int taille);

    private static string Echapper(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static string Hex(byte[] octets) => string.Join(",", octets.Select(o => o.ToString("x2")));
}
