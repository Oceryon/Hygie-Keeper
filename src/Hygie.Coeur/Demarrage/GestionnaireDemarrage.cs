using System.Diagnostics;
using Microsoft.Win32;

namespace Hygie.Coeur.Demarrage;

/// <summary>
/// Où chercher. Les racines du registre et les dossiers sont injectés pour que les tests travaillent
/// dans une clé et un dossier jetables, sans jamais toucher au vrai démarrage du PC.
/// </summary>
public sealed record SourcesDemarrage(RegistryKey Utilisateur, RegistryKey Machine, string DossierUtilisateur, string DossierCommun)
{
    public static SourcesDemarrage Systeme() => new(
        Registry.CurrentUser,
        RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64),
        Environment.GetFolderPath(Environment.SpecialFolder.Startup),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup));
}

/// <summary>
/// Programmes lancés à l'ouverture de session par les clés Run et les dossiers Démarrage.
/// On n'efface jamais une entrée : on l'active ou la désactive par StartupApproved, comme le
/// Gestionnaire des tâches, ce qui se défait d'un clic.
/// </summary>
public sealed class GestionnaireDemarrage(SourcesDemarrage sources)
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Run32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    private const string Approuve = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved";

    private sealed record Source(OrigineDemarrage Origine, RegistryKey Racine, string? CleRun, string? Dossier, string CleApprobation);

    private IEnumerable<Source> Sources() =>
    [
        new(OrigineDemarrage.RegistreUtilisateur, sources.Utilisateur, Run, null, Approuve + @"\Run"),
        new(OrigineDemarrage.RegistreMachine, sources.Machine, Run, null, Approuve + @"\Run"),
        new(OrigineDemarrage.RegistreMachine32, sources.Machine, Run32, null, Approuve + @"\Run32"),
        new(OrigineDemarrage.DossierUtilisateur, sources.Utilisateur, null, sources.DossierUtilisateur, Approuve + @"\StartupFolder"),
        new(OrigineDemarrage.DossierCommun, sources.Machine, null, sources.DossierCommun, Approuve + @"\StartupFolder"),
    ];

    public IReadOnlyList<ElementDemarrage> Lister()
    {
        var elements = new List<ElementDemarrage>();
        foreach (var source in Sources())
        {
            using var approbations = source.Racine.OpenSubKey(source.CleApprobation);
            bool Actif(string cle) => Approbation.EstActif(approbations?.GetValue(cle) as byte[]);

            if (source.CleRun is not null)
            {
                using var run = source.Racine.OpenSubKey(source.CleRun);
                if (run is null)
                    continue;
                foreach (var nom in run.GetValueNames().Where(n => n.Length > 0))
                {
                    if (run.GetValue(nom) is not string commande)
                        continue;
                    elements.Add(Creer(nom, nom, commande, source.Origine, Actif(nom)));
                }
            }
            else if (Directory.Exists(source.Dossier))
            {
                foreach (var fichier in Directory.EnumerateFiles(source.Dossier!))
                {
                    var nomFichier = Path.GetFileName(fichier);
                    if (nomFichier.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var commande = Raccourci.Cible(fichier) ?? fichier;
                    elements.Add(Creer(Path.GetFileNameWithoutExtension(fichier), nomFichier, commande, source.Origine, Actif(nomFichier)));
                }
            }
        }
        return elements;
    }

    public void ChangerEtat(ElementDemarrage element, bool actif)
    {
        var source = Sources().FirstOrDefault(s => s.Origine == element.Origine)
            ?? throw new ArgumentException("Cet élément ne relève pas du registre ni des dossiers Démarrage.", nameof(element));
        using var cle = source.Racine.CreateSubKey(source.CleApprobation, writable: true);
        Systeme.Suivi.Noter("démarrage", $"{element.Nom} : {(actif ? "activé" : "désactivé")}");
        cle.SetValue(element.Cle, Approbation.Valeur(actif, DateTime.UtcNow), RegistryValueKind.Binary);
    }

    /// <summary>
    /// Supprime une entrée orpheline (son fichier n'existe plus), et seulement celle-là. La valeur de
    /// registre est d'abord exportée en .reg ; un fichier du dossier Démarrage part à la Corbeille.
    /// Rend le chemin de la sauvegarde, ou nul pour un fichier envoyé à la Corbeille.
    /// </summary>
    public string? SupprimerOrphelin(ElementDemarrage element)
    {
        if (!element.CibleIntrouvable || File.Exists(element.Executable))
            throw new InvalidOperationException("Seule une entrée dont le fichier a disparu peut être supprimée.");
        var source = Sources().FirstOrDefault(s => s.Origine == element.Origine)
            ?? throw new ArgumentException("Cet élément ne relève pas du registre ni des dossiers Démarrage.", nameof(element));

        string? sauvegarde = null;
        if (source.CleRun is not null)
        {
            sauvegarde = Hygie.Coeur.Systeme.Sauvegardes.ExporterValeur(source.Racine, source.CleRun, element.Cle, "demarrage-" + element.Nom);
            using var run = source.Racine.OpenSubKey(source.CleRun, writable: true);
            run?.DeleteValue(element.Cle, throwOnMissingValue: false);
        }
        else
        {
            var fichier = Path.Combine(source.Dossier!, element.Cle);
            if (!Hygie.Coeur.Systeme.Corbeille.Envoyer([fichier]))
                throw new IOException($"Impossible d'envoyer {fichier} à la Corbeille.");
        }
        using (var approbations = source.Racine.OpenSubKey(source.CleApprobation, writable: true))
            approbations?.DeleteValue(element.Cle, throwOnMissingValue: false);
        return sauvegarde;
    }

    internal static ElementDemarrage Creer(string nom, string cle, string commande, OrigineDemarrage origine, bool actif)
    {
        var executable = LigneCommande.Resoudre(LigneCommande.Executable(commande));
        // La même prudence que pour le registre : un lecteur débranché ou un dossier illisible n'est pas une absence.
        bool introuvable = executable is not null && Hygie.Coeur.Registre.NettoyageRegistre.CibleAbsente(executable);
        return new ElementDemarrage(nom, cle, commande, executable, introuvable ? null : Editeur(executable), origine, actif, introuvable);
    }

    internal static string? Editeur(string? executable)
    {
        if (executable is null || !File.Exists(executable))
            return null;
        try
        {
            var societe = FileVersionInfo.GetVersionInfo(executable).CompanyName?.Trim();
            return string.IsNullOrEmpty(societe) ? null : societe;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>Lecture d'un raccourci .lnk par l'objet COM WScript.Shell, présent sur tout Windows.</summary>
internal static class Raccourci
{
    public static string? Cible(string chemin)
    {
        if (!chemin.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            return null;
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type is null)
                return null;
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic raccourci = shell.CreateShortcut(chemin);
            string cible = raccourci.TargetPath;
            string arguments = raccourci.Arguments;
            if (string.IsNullOrEmpty(cible))
                return null;
            // L'outil de Windows rend parfois « Program Files (x86) » pour un programme 64 bits.
            if (!File.Exists(cible) && cible.Replace(@"\Program Files (x86)\", @"\Program Files\", StringComparison.OrdinalIgnoreCase) is var autre && File.Exists(autre))
                cible = autre;
            return string.IsNullOrEmpty(arguments) ? $"\"{cible}\"" : $"\"{cible}\" {arguments}";
        }
        catch (Exception e) when (Hygie.Coeur.Systeme.ErreurWindows.Est(e))
        {
            return null;
        }
    }
}
