using Windows.ApplicationModel;
using Windows.Management.Deployment;
using Hygie.Coeur.Nettoyage;

namespace Hygie.Coeur.Programmes;

public sealed record ApplicationStore(string Nom, string Editeur, string Version, DateTime? Date, string NomComplet, string? Dossier)
{
    /// <summary>Nom du paquet sans sa version : le premier et le dernier morceau du nom complet.</summary>
    public string Famille => $"{NomComplet.Split('_')[0]}_{NomComplet.Split('_')[^1]}";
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
                    paquet.InstalledDate.LocalDateTime, paquet.Id.FullName, Dossier(paquet)));
            }
            catch (Exception e) when (Systeme.ErreurWindows.Est(e))
            {
                // Paquet abîmé ou en cours de mise à jour : il reste visible dans les Paramètres de Windows.
            }
        }
        return applications.OrderBy(a => a.Nom, StringComparer.CurrentCultureIgnoreCase).ToList();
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
    public static async Task<string?> DesinstallerAsync(ApplicationStore application)
    {
        try
        {
            var resultat = await new PackageManager().RemovePackageAsync(application.NomComplet);
            return string.IsNullOrEmpty(resultat.ErrorText) ? null : resultat.ErrorText;
        }
        catch (Exception e) when (Systeme.ErreurWindows.Est(e))
        {
            return e.Message;
        }
    }
}
