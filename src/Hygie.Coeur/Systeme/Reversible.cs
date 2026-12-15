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
        if (liste.Count == 0)
            return true;
        var operation = new SHFILEOPSTRUCT
        {
            wFunc = FO_DELETE,
            // Liste terminée par deux caractères nuls, comme l'exige l'API.
            pFrom = string.Join('\0', liste) + "\0\0",
            fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI | FOF_WANTNUKEWARNING,
        };
        return SHFileOperation(ref operation) == 0 && !operation.fAnyOperationsAborted;
    }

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
        File.WriteAllText(chemin, texte.ToString(), Encoding.Unicode);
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
        File.WriteAllText(chemin, texte.ToString(), Encoding.Unicode);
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
            var noms = cle.GetValueNames();
            foreach (var valeur in groupe.Select(e => e.Valeur!).Where(noms.Contains))
                texte.Append(LigneValeur(cle, valeur)).Append("\r\n");
        }
        File.WriteAllText(chemin, texte.ToString(), Encoding.Unicode);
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
        var genre = cle.GetValueKind(nom);
        var valeur = cle.GetValue(nom, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        return genre switch
        {
            RegistryValueKind.String => $"{entete}=\"{Echapper((string)valeur!)}\"",
            RegistryValueKind.DWord => $"{entete}=dword:{(uint)(int)valeur!:x8}",
            RegistryValueKind.ExpandString => $"{entete}=hex(2):{Hex(Encoding.Unicode.GetBytes((string)valeur! + "\0"))}",
            RegistryValueKind.MultiString => $"{entete}=hex(7):{Hex(Encoding.Unicode.GetBytes(string.Join("\0", (string[])valeur!) + "\0\0"))}",
            RegistryValueKind.QWord => $"{entete}=hex(b):{Hex(BitConverter.GetBytes((long)valeur!))}",
            _ => $"{entete}=hex:{Hex(valeur as byte[] ?? [])}",
        };
    }

    private static string Echapper(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static string Hex(byte[] octets) => string.Join(",", octets.Select(o => o.ToString("x2")));
}
