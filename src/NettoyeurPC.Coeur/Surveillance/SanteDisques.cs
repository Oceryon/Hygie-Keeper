using System.Management;

namespace NettoyeurPC.Coeur.Surveillance;

public sealed record SanteDisque(string Nom, string Type, long Taille, string Sante, bool Alerte,
    int? Temperature, int? Usure, int? HeuresFonctionnement, string? Remarque);

/// <summary>
/// Santé des disques telle que Windows la connaît (espace de noms Storage, celui de Get-PhysicalDisk).
/// Température, usure et heures de fonctionnement viennent des compteurs de fiabilité, que Windows
/// ne livre qu'aux administrateurs. La température du processeur n'est pas lisible sans pilote : on ne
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
                    if (temperature is null && usure is null && heures is null)
                        remarque = Systeme.Privileges.EstAdministrateur()
                            ? "Compteurs de fiabilité non fournis par ce disque."
                            : "Température et usure : Windows ne les livre qu'en administrateur.";
                }
                catch (ManagementException)
                {
                    remarque = "Température et usure : relancer en administrateur pour les lire.";
                }
                catch (UnauthorizedAccessException)
                {
                    remarque = "Température et usure : relancer en administrateur pour les lire.";
                }

                var sante = Entier(disque["HealthStatus"]);
                resultat.Add(new SanteDisque(
                    disque["FriendlyName"] as string ?? "Disque",
                    Type(Entier(disque["MediaType"]), Entier(disque["BusType"])),
                    Convert.ToInt64(disque["Size"] ?? 0L),
                    sante switch { 0 => "Bon", 1 => "Avertissement", 2 => "Défaillant", _ => "Inconnu" },
                    sante is 1 or 2,
                    temperature, usure, heures, remarque));
            }
        }
        return resultat;
    }

    private static int? Entier(object? valeur) => valeur is null ? null : Convert.ToInt32(valeur);

    internal static string Type(int? media, int? bus)
    {
        var nature = media switch { 3 => "Disque dur", 4 => "SSD", 5 => "Mémoire persistante", _ => "Disque" };
        var liaison = bus switch { 17 => "NVMe", 11 => "SATA", 7 => "USB", 8 => "RAID", 10 => "SAS", _ => null };
        return liaison is null ? nature : $"{nature} {liaison}";
    }
}
