using System.ComponentModel;
using System.Diagnostics;

namespace Hygie.Coeur.Systeme;

/// <summary>
/// Outils de Windows qu'Hygie lance plutôt que de les refaire : ils touchent à des zones
/// (magasin de composants WinSxS, points de restauration) où une erreur coûte une réinstallation.
/// </summary>
public static class OutilsWindows
{
    /// <summary>Point de restauration du système, demandé en administrateur. Windows n'en crée qu'un par 24 h.</summary>
    public static bool CreerPointDeRestauration(string description) => LancerEnAdmin("powershell.exe",
        $"-NoProfile -Command \"{ScriptPointDeRestauration(description)}\"");

    /// <summary>Checkpoint-Computer réussit même quand il ne crée rien : on compare le dernier point avant et après.</summary>
    internal static string ScriptPointDeRestauration(string description) =>
        "$dernier = { (Get-ComputerRestorePoint -ErrorAction SilentlyContinue | Select-Object -Last 1).SequenceNumber }; $avant = & $dernier; "
        + $"Checkpoint-Computer -Description '{description.Replace("'", "''")}' -RestorePointType MODIFY_SETTINGS; $apres = & $dernier; "
        + "if ($apres -and $apres -ne $avant) { Write-Host 'Point de restauration créé.' } "
        + "else { Write-Host 'Aucun point créé : Windows n''en fait qu''un par 24 h, et seulement si la Protection du système est active.' }; Start-Sleep 6";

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
