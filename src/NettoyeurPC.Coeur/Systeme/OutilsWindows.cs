using System.ComponentModel;
using System.Diagnostics;

namespace NettoyeurPC.Coeur.Systeme;

/// <summary>
/// Outils de Windows que NettoyeurPC lance plutôt que de les refaire : ils touchent à des zones
/// (magasin de composants WinSxS, points de restauration) où une erreur coûte une réinstallation.
/// </summary>
public static class OutilsWindows
{
    /// <summary>Point de restauration du système, demandé en administrateur. Windows n'en crée qu'un par 24 h.</summary>
    public static bool CreerPointDeRestauration(string description) => LancerEnAdmin("powershell.exe",
        $"-NoProfile -Command \"Checkpoint-Computer -Description '{description.Replace("'", "''")}' -RestorePointType MODIFY_SETTINGS; "
        + "if ($?) { Write-Host 'Point de restauration créé.' } ; Start-Sleep 4\"");

    /// <summary>Nettoyage de disque de Windows (fichiers système, anciennes mises à jour, Windows.old).</summary>
    public static bool NettoyageDeDisque() => Lancer("cleanmgr.exe", "", admin: false);

    /// <summary>Nettoyage du magasin de composants (WinSxS) par DISM, fenêtre laissée ouverte pour lire le résultat.</summary>
    public static bool NettoyageDesComposants() =>
        LancerEnAdmin("cmd.exe", "/k dism /online /cleanup-image /startcomponentcleanup");

    private static bool LancerEnAdmin(string programme, string arguments) => Lancer(programme, arguments, admin: true);

    private static bool Lancer(string programme, string arguments, bool admin)
    {
        try
        {
            Process.Start(new ProcessStartInfo(programme, arguments) { UseShellExecute = true, Verb = admin ? "runas" : "" });
            return true;
        }
        catch (Win32Exception)
        {
            // Demande d'élévation refusée par l'utilisateur.
            return false;
        }
    }
}
