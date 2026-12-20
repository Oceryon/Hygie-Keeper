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
    private const int ChangementReglages = 12;  // MODIFY_SETTINGS
    private const int DebutChangement = 100;    // BEGIN_SYSTEM_CHANGE

    /// <summary>Le demande et dit ce qu'il en est : créé, déjà là depuis moins d'un jour, ou refusé.</summary>
    public static string Creer(string description)
    {
        DateTime? avant = DernierOuRien();
        return Conclure(Assurer(description, ChangementReglages), avant, DernierOuRien());
    }

    internal static string Conclure(string? raison, DateTime? avant, DateTime? apres) => raison is not null ? $"Aucun point de restauration créé. {raison}"
        : apres is { } d && d != avant ? $"Point de restauration créé ({d:HH:mm})."
        : $"Windows ne fait qu'un point de restauration par 24 heures : celui du {apres:dd/MM à HH:mm} sert encore.";

    private static DateTime? DernierOuRien()
    {
        try { return Dernier(); }
        catch (Exception e) when (e is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException) { return null; }
    }

    /// <summary>Rend nul si un point récent existe après l'appel, sinon la raison.</summary>
    public static string? Assurer(string description) => Assurer(description, InstallationPilote);

    private static string? Assurer(string description, int nature)
    {
        try
        {
            using var classe = new ManagementClass(new ManagementScope(Espace), new ManagementPath("SystemRestore"), null);
            using var parametres = classe.GetMethodParameters("CreateRestorePoint");
            parametres["Description"] = description;
            parametres["RestorePointType"] = nature;
            parametres["EventType"] = DebutChangement;
            using var retour = classe.InvokeMethod("CreateRestorePoint", parametres, null);
            uint code = Convert.ToUInt32(retour["ReturnValue"]);
            if (Dernier() is { } d && DateTime.Now - d < TimeSpan.FromHours(24))
                return null;
            return code == 0 ? "Windows l'a accepté sans le faire : la Protection du système est sans doute coupée." : $"Protection du système désactivée ou indisponible (code 0x{code:X8}).";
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
