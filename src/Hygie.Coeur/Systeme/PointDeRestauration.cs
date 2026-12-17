using System.Management;

namespace Hygie.Coeur.Systeme;

/// <summary>
/// Point de restauration créé par l'API de Windows, et vérifié : Windows répond « réussi » sans rien
/// créer quand un point date de moins de 24 heures. Exige les droits administrateur.
/// </summary>
public static class PointDeRestauration
{
    private const string Espace = @"\\.\root\default";
    private const int InstallationPilote = 10;  // DEVICE_DRIVER_INSTALL
    private const int DebutChangement = 100;    // BEGIN_SYSTEM_CHANGE

    /// <summary>Rend nul si un point récent existe après l'appel, sinon la raison.</summary>
    public static string? Assurer(string description)
    {
        try
        {
            using var classe = new ManagementClass(new ManagementScope(Espace), new ManagementPath("SystemRestore"), null);
            using var parametres = classe.GetMethodParameters("CreateRestorePoint");
            parametres["Description"] = description;
            parametres["RestorePointType"] = InstallationPilote;
            parametres["EventType"] = DebutChangement;
            using var retour = classe.InvokeMethod("CreateRestorePoint", parametres, null);
            uint code = Convert.ToUInt32(retour["ReturnValue"]);
            if (Dernier() is { } d && DateTime.Now - d < TimeSpan.FromHours(24))
                return null;
            return code == 0 ? "Windows n'a créé aucun point." : $"Protection du système désactivée ou indisponible (code 0x{code:X8}).";
        }
        catch (Exception e) when (e is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            // Windows laisse parfois ce message vide : l'appelant y lirait un succès.
            return e.Message.Trim() is { Length: > 0 } message ? message : $"Windows a refusé (code 0x{e.HResult:X8}).";
        }
    }

    public static DateTime? Dernier()
    {
        using var recherche = new ManagementObjectSearcher(new ManagementScope(Espace), new ObjectQuery("SELECT CreationTime FROM SystemRestore"));
        DateTime? dernier = null;
        foreach (ManagementObject point in recherche.Get())
            using (point)
                if (point["CreationTime"] is string brut && ManagementDateTimeConverter.ToDateTime(brut) is var d && (dernier is null || d > dernier))
                    dernier = d;
        return dernier;
    }
}
