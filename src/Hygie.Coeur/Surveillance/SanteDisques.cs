using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Hygie.Coeur.Surveillance;

public sealed record SanteDisque(string Nom, string Type, long Taille, string Sante, bool Alerte,
    int? Temperature, int? Usure, int? HeuresFonctionnement, string? Remarque, int? Limite = null);

/// <summary>
/// Santé des disques telle que Windows la connaît (espace de noms Storage, celui de Get-PhysicalDisk).
/// Usure et heures de fonctionnement viennent des compteurs de fiabilité, que Windows ne livre qu'aux
/// administrateurs ; la température aussi, sauf pour les disques qui la donnent d'eux-mêmes, avec leur limite. La température du processeur n'est pas lisible sans pilote : on ne
/// l'affiche pas plutôt que d'inventer un chiffre.
/// </summary>
public static class SanteDisques
{
    public static IReadOnlyList<SanteDisque> Lire()
    {
        var resultat = new List<SanteDisque>();
        var portee = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
        using var recherche = new ManagementObjectSearcher(portee, new ObjectQuery("SELECT * FROM MSFT_PhysicalDisk"));
        foreach (ManagementObject disque in recherche.Get())
        {
            using (disque)
            {
                int? temperature = null, usure = null, heures = null;
                string? remarque = null;
                try
                {
                    foreach (ManagementObject compteur in disque.GetRelated("MSFT_StorageReliabilityCounter"))
                        using (compteur)
                        {
                            temperature = Entier(compteur["Temperature"]) is > 0 and var t ? t : null;
                            usure = Entier(compteur["Wear"]);
                            heures = Entier(compteur["PowerOnHours"]);
                        }
                    if (usure is null && heures is null && (temperature is null || !Systeme.Privileges.EstAdministrateur()))
                        remarque = Systeme.Privileges.EstAdministrateur()
                            ? "Compteurs de fiabilité non fournis par ce disque."
                            : "Usure et heures de fonctionnement : Windows ne les livre qu'en administrateur.";
                }
                catch (ManagementException)
                {
                    remarque = "Usure et heures de fonctionnement : relancer en administrateur pour les lire.";
                }
                catch (UnauthorizedAccessException)
                {
                    remarque = "Usure et heures de fonctionnement : relancer en administrateur pour les lire.";
                }

                var (donnee, limite) = int.TryParse(disque["DeviceId"] as string, out int numero) ? DuDisque(numero) : default;
                var sante = Entier(disque["HealthStatus"]);
                resultat.Add(new SanteDisque(
                    disque["FriendlyName"] as string ?? "Disque",
                    Type(Entier(disque["MediaType"]), Entier(disque["BusType"])),
                    Convert.ToInt64(disque["Size"] ?? 0L),
                    sante switch { 0 => "Bon", 1 => "Avertissement", 2 => "Défaillant", _ => "Inconnu" },
                    sante is 1 or 2,
                    temperature ?? donnee, usure, heures, remarque, limite));
            }
        }
        return resultat;
    }

    // --- Ce que le disque dit de lui-même, sans droits particuliers ---

    /// <summary>Température et seuil d'avertissement ; nuls pour un disque qui ne les donne pas (USB, anciens SATA).</summary>
    private static (int? Temperature, int? Limite) DuDisque(int numero)
    {
        using var disque = CreateFile($@"\\.\PhysicalDrive{numero}", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (disque.IsInvalid)
            return default;
        var question = new byte[12];
        BitConverter.TryWriteBytes(question, 52);  // StorageDeviceTemperatureProperty, PropertyStandardQuery
        var reponse = new byte[1024];
        return DeviceIoControl(disque, 0x2D1400, question, question.Length, reponse, reponse.Length, out int lus, IntPtr.Zero) ? Interpreter(reponse.AsSpan(0, lus)) : default;
    }

    /// <summary>STORAGE_TEMPERATURE_DATA_DESCRIPTOR : la première mesure est celle du disque entier, les autres celles de ses puces.</summary>
    internal static (int? Temperature, int? Limite) Interpreter(ReadOnlySpan<byte> reponse)
    {
        if (reponse.Length < 24)
            return default;
        int limite = BitConverter.ToInt16(reponse[10..]), mesures = BitConverter.ToUInt16(reponse[12..]);
        int? temperature = mesures > 0 && reponse.Length >= 28 && BitConverter.ToInt16(reponse[26..]) is > 0 and < 150 and var t ? t : null;
        // Zéro ou 32767 : le disque n'en annonce pas.
        return (temperature, limite is > 30 and < 150 ? limite : null);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
    private static extern SafeFileHandle CreateFile(string nom, uint acces, uint partage, IntPtr securite, uint creation, uint options, IntPtr modele);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle h, uint code, byte[] entree, int tailleEntree, byte[] sortie, int tailleSortie, out int lus, IntPtr recouvrement);

    private static int? Entier(object? valeur) => valeur is null ? null : Convert.ToInt32(valeur);

    internal static string Type(int? media, int? bus)
    {
        var nature = media switch { 3 => "Disque dur", 4 => "SSD", 5 => "Mémoire persistante", _ => "Disque" };
        var liaison = bus switch { 17 => "NVMe", 11 => "SATA", 7 => "USB", 8 => "RAID", 10 => "SAS", _ => null };
        return liaison is null ? nature : $"{nature} {liaison}";
    }
}
