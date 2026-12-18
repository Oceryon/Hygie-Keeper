using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Hygie.Coeur.Systeme;

/// <summary>
/// Outils de Windows qu'Hygie lance plutôt que de les refaire : ils touchent à des zones
/// (magasin de composants WinSxS, points de restauration) où une erreur coûte une réinstallation.
/// </summary>
public static class OutilsWindows
{
    /// <summary>Point de restauration du système, demandé en administrateur. Windows n'en crée qu'un par 24 h.</summary>
    public static bool CreerPointDeRestauration(string description) => LancerEnAdmin(@"WindowsPowerShell\v1.0\powershell.exe",
        $"-NoProfile -Command \"{ScriptPointDeRestauration(description)}\"");

    // Les modules de Windows seulement : ceux du profil pourraient porter une commande du même nom.
    /// <summary>Checkpoint-Computer réussit même quand il ne crée rien : on compare le dernier point avant et après.</summary>
    internal static string ScriptPointDeRestauration(string description) =>
        "$env:PSModulePath = $PSHOME + '\\Modules'; $dernier = { (Get-ComputerRestorePoint -ErrorAction SilentlyContinue | Select-Object -Last 1).SequenceNumber }; $avant = & $dernier; "
        + $"Checkpoint-Computer -Description '{description.Replace("'", "''")}' -RestorePointType MODIFY_SETTINGS; $apres = & $dernier; "
        + "if ($apres -and $apres -ne $avant) { Write-Host 'Point de restauration créé.' } "
        + "else { Write-Host 'Aucun point créé : Windows n''en fait qu''un par 24 h, et seulement si la Protection du système est active.' }; Start-Sleep 6";

    /// <summary>Nettoyage de disque de Windows (fichiers système, anciennes mises à jour, Windows.old).</summary>
    public static bool NettoyageDeDisque() => Lancer("cleanmgr.exe", "", admin: false);

    /// <summary>Nettoyage du magasin de composants (WinSxS) par DISM, fenêtre laissée ouverte pour lire le résultat.</summary>
    public static bool NettoyageDesComposants() =>
        LancerEnAdmin("cmd.exe", $"/d /k \"{Chemin("dism.exe")}\" /online /cleanup-image /startcomponentcleanup");

    /// <summary>
    /// Réparation des fichiers de Windows : DISM remet le magasin de composants d'aplomb depuis Windows Update, puis le
    /// vérificateur de fichiers système (sfc) répare ce qui en dépend. Fenêtre laissée ouverte pour lire le résultat ;
    /// compter de dix minutes à une demi-heure.
    /// </summary>
    public static bool ReparationDeWindows() =>
        LancerEnAdmin("cmd.exe", $"/d /k \"\"{Chemin("dism.exe")}\" /online /cleanup-image /restorehealth && \"{Chemin("sfc.exe")}\" /scannow\"");

    /// <summary>
    /// Un outil se lance par son chemin entier : par son seul nom, Windows regarderait d'abord dans le registre de
    /// l'utilisateur, où n'importe quel programme peut l'avoir remplacé.
    /// </summary>
    public static string Chemin(string outil) => Path.Combine(Environment.SystemDirectory, outil);

    /// <summary>
    /// Lance un outil de System32 sans fenêtre, avec les droits d'Hygie, et attend sa fin. Sa sortie est lue dans la page
    /// de codes du système, celle qu'emploient pnputil et powercfg quand on la redirige.
    /// </summary>
    public static async Task<(int Code, string Sortie)> ExecuterAsync(string outil, string arguments, TimeSpan limite, CancellationToken jeton = default)
    {
        var page = PageDuSysteme();
        var info = new ProcessStartInfo(Chemin(outil), arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = page,
            StandardErrorEncoding = page,
            WorkingDirectory = Environment.SystemDirectory,
        };
        using var processus = Process.Start(info) ?? throw new InvalidOperationException($"{outil} n'a pas pu être lancé.");
        using var delai = CancellationTokenSource.CreateLinkedTokenSource(jeton);
        delai.CancelAfter(limite);
        var sortie = processus.StandardOutput.ReadToEndAsync(delai.Token);
        var erreurs = processus.StandardError.ReadToEndAsync(delai.Token);
        try { await processus.WaitForExitAsync(delai.Token); }
        catch (OperationCanceledException) when (!jeton.IsCancellationRequested)
        {
            throw new TimeoutException($"{outil} n'a pas répondu en {limite.TotalMinutes:0} minutes.");
        }
        return (processus.ExitCode, await sortie + await erreurs);
    }

    private static Encoding PageDuSysteme()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        try { return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.ANSICodePage); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException) { return Encoding.Latin1; }
    }

    private static bool LancerEnAdmin(string programme, string arguments) => Lancer(programme, arguments, admin: true);

    private static bool Lancer(string programme, string arguments, bool admin)
    {
        try
        {
            Process.Start(new ProcessStartInfo(Chemin(programme), arguments) { UseShellExecute = true, Verb = admin ? "runas" : "", WorkingDirectory = Environment.SystemDirectory });
            return true;
        }
        catch (Win32Exception)
        {
            // Demande d'élévation refusée par l'utilisateur.
            return false;
        }
    }
}
