using System.Diagnostics;
using Microsoft.Win32;
using Hygie.Coeur.Demarrage;
using Hygie.Coeur.Protection;
using Hygie.Coeur.Surveillance;

namespace Hygie.Coeur.Systeme;

/// <summary>
/// Présence d'Hygie dans Windows : entrée d'« Applications installées », lancement à l'ouverture de
/// session, et désinstallation qui ne laisse rien derrière elle (une application qui traque les restes
/// des autres n'en laisse pas).
/// </summary>
public static class Installation
{
    public const string ArgumentInscrire = "--inscrire";
    public const string ArgumentDesinstaller = "--desinstaller";
    public const string ArgumentSilencieux = "--silencieux";
    public const string ArgumentZone = "--zone";

    /// <summary>Demande à l'Hygie ouverte de se fermer d'elle-même, et attend qu'elle l'ait fait.</summary>
    public const string ArgumentQuitter = "--quitter";

    private const string Nom = "Hygie";
    private const string CleDesinstallation = Programmes.InventaireProgrammes.Desinstallation + @"\" + Nom;
    private const string CleNotification = @"Software\Classes\AppUserModelId\" + Nom;
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunApprouve = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    /// <summary>Déclare l'installation à Windows, pour l'utilisateur courant.</summary>
    public static void Inscrire(string executable, RegistryKey? racine = null)
    {
        var dossier = Path.GetDirectoryName(executable)!;
        using var cle = (racine ?? Registry.CurrentUser).CreateSubKey(CleDesinstallation);
        cle.SetValue("DisplayName", Produit.Nom);
        cle.SetValue("DisplayVersion", Produit.Version);
        cle.SetValue("DisplayIcon", executable);
        cle.SetValue("Publisher", "Oceryon");
        cle.SetValue("URLInfoAbout", "https://github.com/Oceryon/Hygie-Keeper");
        cle.SetValue("InstallLocation", dossier);
        cle.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
        cle.SetValue("UninstallString", $"\"{executable}\" {ArgumentDesinstaller}");
        cle.SetValue("QuietUninstallString", $"\"{executable}\" {ArgumentDesinstaller} {ArgumentSilencieux}");
        cle.SetValue("EstimatedSize", (int)(new DirectoryInfo(dossier).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) / 1024), RegistryValueKind.DWord);
        cle.SetValue("NoModify", 1, RegistryValueKind.DWord);
        cle.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    /// <summary>Pose le raccourci du menu Démarrer et retire ceux des anciens noms.</summary>
    public static void PoserRaccourci(string executable, string? menu = null)
    {
        menu ??= Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        dynamic lien = ((dynamic)Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!).CreateShortcut(Path.Combine(menu, Produit.Nom + ".lnk"));
        lien.TargetPath = executable;
        lien.WorkingDirectory = Path.GetDirectoryName(executable);
        lien.Description = "Nettoyage et entretien du PC";
        lien.Save();
        foreach (var ancien in Produit.AnciensNoms)
            File.Delete(Path.Combine(menu, ancien + ".lnk"));
    }

    /// <summary>
    /// Fait suivre le démarrage avec Windows et les tâches planifiées quand l'application a changé de dossier,
    /// sans rien activer qui ne l'était pas.
    /// </summary>
    public static void Rattacher(string executable, RegistryKey? racine = null)
    {
        bool reel = racine is null;
        using (var run = (racine ?? Registry.CurrentUser).OpenSubKey(Run, writable: true))
            if (run?.GetValue(Nom) is string)
                run.SetValue(Nom, $"\"{executable}\" {ArgumentZone}");
        if (!reel)
            return;
        NettoyagePlanifie.Rattacher(NettoyagePlanifie.NomParDefaut, executable);
        NettoyagePlanifie.Rattacher(NettoyagePlanifie.NomMisesAJour, executable);
        NettoyagePlanifie.Rattacher(Hygie.Coeur.Sauvegarde.PassageSauvegarde.Tache, executable);
    }

    /// <summary>Vrai si Hygie se lance avec Windows et n'a pas été désactivé dans le Gestionnaire des tâches.</summary>
    public static bool LanceAvecWindows(RegistryKey? racine = null)
    {
        racine ??= Registry.CurrentUser;
        using var run = racine.OpenSubKey(Run);
        using var approuve = racine.OpenSubKey(RunApprouve);
        return run?.GetValue(Nom) is string && Approbation.EstActif(approuve?.GetValue(Nom) as byte[]);
    }

    public static void LancerAvecWindows(bool oui, string executable, RegistryKey? racine = null)
    {
        racine ??= Registry.CurrentUser;
        using (var run = racine.CreateSubKey(Run))
        {
            if (oui)
                run.SetValue(Nom, $"\"{executable}\" {ArgumentZone}");
            else
                run.DeleteValue(Nom, throwOnMissingValue: false);
        }
        using var approuve = racine.OpenSubKey(RunApprouve, writable: true);
        approuve?.DeleteValue(Nom, throwOnMissingValue: false);
    }

    /// <summary>
    /// Ce qui interdit de désinstaller : des dossiers encore protégés. Sans Hygie ni son fichier
    /// protection.json, leur verrou ne se lèverait plus que par une commande.
    /// </summary>
    public static string? Empechement()
    {
        var protection = new GestionnaireProtection(GestionnaireProtection.FichierParDefaut);
        var dossiers = protection.Dossiers;
        return dossiers.Count == 0 ? protection.Avarie
            : $"{Mots.Nombre(dossiers.Count, "dossier est encore protégé", "dossiers sont encore protégés")} par Hygie. Retire d'abord leur protection (page Vie privée, onglet Dossiers protégés) :\n"
              + string.Join("\n", dossiers.Select(d => d.Chemin));
    }

    /// <summary>
    /// Retire tout ce qu'Hygie a inscrit dans Windows ; les données partent à la Corbeille si demandé. Les
    /// tâches planifiées d'abord, car Windows peut les refuser ; l'entrée d'« Applications installées » en
    /// dernier, pour que la désinstallation se relance si quoi que ce soit a échoué avant.
    /// </summary>
    public static void RetirerInscriptions(bool donnees, RegistryKey? racine = null, Action? retirerTaches = null)
    {
        bool reel = racine is null;
        racine ??= Registry.CurrentUser;
        if (reel)
            retirerTaches ??= () =>
            {
                NettoyagePlanifie.Supprimer();
                NettoyagePlanifie.Supprimer(NettoyagePlanifie.NomMisesAJour);
                NettoyagePlanifie.Supprimer(Hygie.Coeur.Sauvegarde.PassageSauvegarde.Tache);
                OuvertureAdministrateur.Retirer(Environment.ProcessPath!);
            };
        retirerTaches?.Invoke();
        LancerAvecWindows(false, "", racine);
        racine.DeleteSubKeyTree(CleNotification, throwOnMissingSubKey: false);
        if (reel)
        {
            foreach (var raccourci in Produit.AnciensNoms.Prepend(Produit.Nom)
                .Select(n => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), n + ".lnk")))
                File.Delete(raccourci);
            if (donnees && Directory.Exists(Produit.Donnees))
                Corbeille.Envoyer([Produit.Donnees]);
            if (Privileges.EstAdministrateur())
                Sceaux.Oublier();
        }
        racine.DeleteSubKeyTree(CleDesinstallation, throwOnMissingSubKey: false);
    }

    /// <summary>
    /// Un exécutable ne peut pas s'effacer lui-même : un interpréteur de commandes supprime le dossier
    /// après la fermeture. Refusé si le dossier n'est pas, sans doute possible, celui d'Hygie. À appeler en
    /// dernier, juste avant de quitter.
    /// </summary>
    public static bool SupprimerDossier(string executable)
    {
        var dossier = Path.GetDirectoryName(Path.GetFullPath(executable))!;
        if (!EstDossierDInstallation(dossier))
            return false;
        EffacerQuandLibre(dossier);
        return true;
    }

    /// <summary>
    /// Recommence chaque seconde, une minute au plus, tant que le dossier résiste : l'exécutable reste
    /// verrouillé jusqu'à la vraie fin de l'application, dont la durée n'est pas connue d'avance.
    /// </summary>
    internal static void EffacerQuandLibre(string dossier) =>
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            $"/d /c \"for /l %i in (1,1,60) do @if exist \"{dossier}\" (ping -n 2 127.0.0.1 >nul & rmdir /s /q \"{dossier}\" 2>nul)\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Environment.SystemDirectory,
        })?.Dispose();

    public static bool EstDossierDInstallation(string dossier) =>
        new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Nom),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", Nom) }
            .Contains(dossier, StringComparer.OrdinalIgnoreCase)
        && File.Exists(Path.Combine(dossier, "Hygie.exe")) && File.Exists(Path.Combine(dossier, "Hygie.Coeur.dll"));

    /// <summary>Ferme les autres instances de ce même exécutable (celle de la zone de notification).</summary>
    public static void FermerAutresInstances(string executable)
    {
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(executable)))
            using (p)
            {
                try
                {
                    if (p.Id != Environment.ProcessId && string.Equals(p.MainModule?.FileName, executable, StringComparison.OrdinalIgnoreCase))
                    {
                        p.Kill();
                        p.WaitForExit(5000);
                    }
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            }
    }
}
