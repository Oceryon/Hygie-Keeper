using System.Management;
using Microsoft.Win32;

namespace Hygie.Coeur.Reseau;

/// <summary>Un dossier ou une imprimante que ce PC partage sur le réseau.</summary>
/// <param name="Imprimante">Une file d'impression plutôt qu'un dossier.</param>
public sealed record Partage(string Nom, string Chemin, string Description, bool Imprimante);

/// <summary>Ce que le PC ouvre au réseau, en dehors du Bureau à distance que la page Protections suit déjà.</summary>
/// <param name="Administratifs">Partages que Windows crée seul (C$, ADMIN$) : réservés aux administrateurs, à ne pas toucher.</param>
/// <param name="AssistanceADistance">Quelqu'un peut être invité à prendre la main sur ce PC.</param>
public sealed record OuverturesReseau(IReadOnlyList<Partage> Partages, int Administratifs, bool AssistanceADistance);

/// <summary>Les partages du PC et l'Assistance à distance, lus par WMI et le registre.</summary>
public static class Partages
{
    private const string CleAssistance = @"SYSTEM\CurrentControlSet\Control\Remote Assistance";

    public static OuverturesReseau Lire()
    {
        var trouves = new List<(string Nom, string Chemin, string Description, uint Type)>();
        using (var recherche = new ManagementObjectSearcher("SELECT Name, Path, Description, Type FROM Win32_Share"))
            foreach (ManagementObject p in recherche.Get())
                using (p)
                    trouves.Add(((p["Name"] as string ?? "").Trim(), (p["Path"] as string ?? "").Trim(), (p["Description"] as string ?? "").Trim(), Convert.ToUInt32(p["Type"] ?? 0u)));
        var (partages, administratifs) = Trier(trouves);
        return new(partages, administratifs, AssistanceActive(Registry.LocalMachine));
    }

    /// <summary>
    /// Les partages de l'utilisateur : dossiers (type 0) et imprimantes (type 1). Les partages administratifs (bit
    /// 0x80000000, ou un nom en $ comme C$ et IPC$) sont seulement comptés.
    /// </summary>
    internal static (IReadOnlyList<Partage> Partages, int Administratifs) Trier(IEnumerable<(string Nom, string Chemin, string Description, uint Type)> trouves)
    {
        var liste = trouves.ToList();
        bool Administratif((string Nom, string Chemin, string Description, uint Type) p) => (p.Type & 0x80000000) != 0 || p.Nom.EndsWith('$');
        var partages = liste.Where(p => !Administratif(p) && (p.Type & 0xFFFF) is 0 or 1 && p.Nom.Length > 0)
            .Select(p => new Partage(p.Nom, p.Chemin, p.Description, (p.Type & 0xFFFF) == 1))
            .OrderBy(p => p.Nom, StringComparer.CurrentCultureIgnoreCase).ToList();
        return (partages, liste.Count(Administratif));
    }

    internal static bool AssistanceActive(RegistryKey machine)
    {
        using var cle = machine.OpenSubKey(CleAssistance);
        return cle?.GetValue("fAllowToGetHelp") is int valeur && valeur != 0;
    }

    /// <summary>Ferme l'Assistance à distance, comme la case du Panneau de configuration. Droits d'administrateur requis.</summary>
    public static void FermerAssistance(RegistryKey machine)
    {
        using var cle = machine.CreateSubKey(CleAssistance, writable: true);
        cle.SetValue("fAllowToGetHelp", 0, RegistryValueKind.DWord);
    }

    /// <summary>Arrête de partager, sans toucher au dossier ni à son contenu. Null si c'est fait, sinon la raison.</summary>
    public static string? Retirer(Partage partage)
    {
        if (!NomValide(partage.Nom))
            return "Nom de partage inattendu : rien n'a été fait.";
        try
        {
            using var objet = new ManagementObject($"Win32_Share.Name='{partage.Nom.Replace("\\", "\\\\").Replace("'", "\\'")}'");
            var code = Convert.ToUInt32(objet.InvokeMethod("Delete", null));
            return code switch
            {
                0 => null,
                2 => "Accès refusé : il faut les droits d'administrateur.",
                _ => $"Windows a refusé (code {code}).",
            };
        }
        catch (Exception e) when (e is ManagementException or UnauthorizedAccessException)
        {
            return e.Message.Trim();
        }
    }

    internal static bool NomValide(string nom) => nom.Length is > 0 and <= 80 && !nom.EndsWith('$') && nom.IndexOfAny(['\\', '/', '\0', '\r', '\n']) < 0;
}
