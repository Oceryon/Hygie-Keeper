using Windows.ApplicationModel;
using Windows.Management.Deployment;
using Hygie.Coeur.Nettoyage;

namespace Hygie.Coeur.Programmes;

public sealed record ApplicationStore(string Nom, string Editeur, string Version, DateTime? Date, string NomComplet, string? Dossier)
{
    /// <summary>Nom du paquet sans sa version : le premier et le dernier morceau du nom complet.</summary>
    public string Famille => $"{NomComplet.Split('_')[0]}_{NomComplet.Split('_')[^1]}";

    /// <summary>Prise sur le site de son éditeur, comme Claude : elle a sa place parmi les programmes, pas parmi celles du Store.</summary>
    public bool HorsDuStore { get; init; }

    public ProgrammeInstalle EnProgramme() => new(Nom, Editeur, Version, Date, null, Dossier, "", PorteeInstallation.Utilisateur, Famille) { Paquet = NomComplet, Icone = Icone() };

    /// <summary>Le programme au nom de l'application, souvent un dossier plus bas que la racine du paquet.</summary>
    private string? Icone()
    {
        try
        {
            return Dossier is null ? null : new DirectoryInfo(Dossier).EnumerateFiles("*.exe", new System.IO.EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, MaxRecursionDepth = 2 })
                .FirstOrDefault(f => Path.GetFileNameWithoutExtension(f.Name).Equals(Nom, StringComparison.OrdinalIgnoreCase))?.FullName;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}

/// <summary>
/// Applications empaquetées (Microsoft Store, MSIX) de l'utilisateur, par l'API de déploiement de Windows.
/// Les composants du système, les bibliothèques partagées et les paquets de ressources sont écartés.
/// La désinstallation ne concerne que l'utilisateur courant et n'exige pas l'administrateur.
/// </summary>
public static class ApplicationsStore
{
    public static IReadOnlyList<ApplicationStore> Lister() => Lister(false);

    /// <summary>Avec celles que Windows apporte : elles aussi demandent le micro ou la position.</summary>
    public static IReadOnlyList<ApplicationStore> ListerTout() => Lister(true);

    private static IReadOnlyList<ApplicationStore> Lister(bool dontSysteme)
    {
        var applications = new List<ApplicationStore>();
        foreach (var paquet in new PackageManager().FindPackagesForUser(""))
        {
            try
            {
                if (paquet.IsFramework || paquet.IsResourcePackage || paquet.IsOptional || !dontSysteme && paquet.SignatureKind == PackageSignatureKind.System)
                    continue;
                var nom = paquet.DisplayName;
                if (string.IsNullOrWhiteSpace(nom) || nom.StartsWith("ms-resource:", StringComparison.Ordinal))
                    nom = paquet.Id.Name;
                // Au moins une application de Microsoft se déclare avec des guillemets autour de son nom.
                nom = nom.Trim(' ', '"');
                var v = paquet.Id.Version;
                applications.Add(new ApplicationStore(nom, paquet.PublisherDisplayName ?? "", $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}",
                    paquet.InstalledDate.LocalDateTime, paquet.Id.FullName, Dossier(paquet))
                {
                    HorsDuStore = EstHorsDuStore(paquet.SignatureKind, paquet.Id.Publisher) && Entrees(paquet) > 0,
                });
            }
            catch (Exception e) when (Systeme.ErreurWindows.Est(e))
            {
                // Paquet abîmé ou en cours de mise à jour : il reste visible dans les Paramètres de Windows.
            }
        }
        return applications.OrderBy(a => a.Nom, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>
    /// Signée par son éditeur, et non par le Store. Celles de Microsoft restent à part : ce sont des morceaux de Windows,
    /// d'Edge ou d'Office.
    /// </summary>
    internal static bool EstHorsDuStore(PackageSignatureKind signature, string editeur) =>
        signature is PackageSignatureKind.Developer or PackageSignatureKind.Enterprise && !editeur.StartsWith("CN=Microsoft ", StringComparison.OrdinalIgnoreCase);

    /// <summary>Sans entrée au menu Démarrer, ce n'est que le clic droit d'un programme déjà dans la liste.</summary>
    private static int Entrees(Package paquet)
    {
        try { return paquet.GetAppListEntries().Count; }
        catch (Exception e) when (Systeme.ErreurWindows.Est(e)) { return 0; }
    }

    private static string? Dossier(Package paquet)
    {
        try { return paquet.InstalledPath; }
        catch (Exception e) when (Systeme.ErreurWindows.Est(e)) { return null; }
    }

    /// <summary>Place occupée par les fichiers du paquet, hors données de l'application ; nulle si illisible.</summary>
    public static long? Taille(ApplicationStore application, CancellationToken jeton = default)
    {
        if (application.Dossier is null || !Directory.Exists(application.Dossier))
            return null;
        long total = 0;
        foreach (var f in ExplorateurFichiers.Fichiers(new DirectoryInfo(application.Dossier), "*", true, jeton))
            try { total += f.Length; }
            catch (IOException) { }
        return total == 0 ? null : total;
    }

    /// <summary>Retire l'application et ses données pour l'utilisateur courant ; rend nul, ou le message d'erreur de Windows.</summary>
    public static Task<string?> DesinstallerAsync(ApplicationStore application) => DesinstallerAsync(application.NomComplet);

    internal static async Task<string?> DesinstallerAsync(string nomComplet)
    {
        try
        {
            var resultat = await new PackageManager().RemovePackageAsync(nomComplet);
            return string.IsNullOrEmpty(resultat.ErrorText) ? null : resultat.ErrorText;
        }
        catch (Exception e) when (Systeme.ErreurWindows.Est(e))
        {
            return e.Message;
        }
    }
}
