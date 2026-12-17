namespace Hygie.Coeur.Demarrage;

/// <summary>
/// Format des valeurs de la clé Explorer\StartupApproved, celle qu'utilise le Gestionnaire des tâches
/// pour activer ou désactiver un programme sans supprimer son entrée.
///
/// Chaque valeur fait 12 octets : un octet d'état, trois octets nuls, puis la date de désactivation
/// (FILETIME, 8 octets). État pair (0x02, 0x06) : actif ; impair (0x01, 0x03, 0x07) : désactivé.
/// Une valeur absente veut dire actif. Désactiver par là est réversible et reconnu par Windows :
/// l'élément apparaît désactivé aussi dans le Gestionnaire des tâches.
/// </summary>
public static class Approbation
{
    public static bool EstActif(byte[]? valeur) => valeur is not { Length: > 0 } || (valeur[0] & 1) == 0;

    public static byte[] Valeur(bool actif, DateTime maintenantUtc)
    {
        var octets = new byte[12];
        if (actif)
        {
            octets[0] = 0x02;
            return octets;
        }
        octets[0] = 0x03;
        BitConverter.GetBytes(maintenantUtc.ToFileTimeUtc()).CopyTo(octets, 4);
        return octets;
    }
}

/// <summary>Retrouve l'exécutable d'une ligne de commande de démarrage.</summary>
public static class LigneCommande
{
    /// <summary>
    /// La commande d'un service ou le chemin d'un pilote, variables et préfixes résolus. Les chemins de pilotes partent
    /// souvent du dossier de Windows, sans le dire.
    /// </summary>
    internal static string DeService(string image, bool pilote)
    {
        image = Environment.ExpandEnvironmentVariables(ServicesTiers.NormaliserChemin(image)).Trim();
        return pilote && !Path.IsPathFullyQualified(image) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), image.TrimStart('\\')) : image;
    }

    public static string? Executable(string commande)
    {
        var texte = Environment.ExpandEnvironmentVariables(commande).Trim();
        if (texte.Length == 0)
            return null;

        if (texte[0] == '"')
        {
            // Certains logiciels doublent les guillemets (""C:\…\x.exe"" --option) : on les saute tous.
            var sansGuillemets = texte.TrimStart('"');
            int fin = sansGuillemets.IndexOf('"');
            return fin > 0 ? sansGuillemets[..fin] : sansGuillemets;
        }

        // Sans guillemets, un chemin peut contenir des espaces (C:\Program Files\…) : on allonge
        // le préfixe mot par mot jusqu'à tomber sur un .exe ou sur un fichier qui existe.
        var mots = texte.Split(' ');
        for (int i = 1; i <= mots.Length; i++)
        {
            var prefixe = string.Join(' ', mots, 0, i);
            if (prefixe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || File.Exists(prefixe))
                return prefixe;
            // Windows complète lui-même l'extension : « C:\Outils\veille /x » lance veille.exe.
            if (Path.IsPathFullyQualified(prefixe) && File.Exists(prefixe + ".exe"))
                return prefixe + ".exe";
        }
        return mots[0];
    }

    /// <summary>
    /// Chemin absolu de l'exécutable, cherché dans System32, dans Windows puis dans le PATH s'il n'est pas qualifié ;
    /// nul si on ne le trouve pas (on ne peut alors rien affirmer sur son existence).
    /// </summary>
    public static string? Resoudre(string? executable)
    {
        if (string.IsNullOrEmpty(executable))
            return null;
        if (Path.IsPathRooted(executable))
            return executable;

        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        // powershell.exe, pwsh.exe et python.exe ne se trouvent que par le PATH.
        var path = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(Path.IsPathFullyQualified);
        foreach (var dossier in path.Prepend(windows).Prepend(Environment.SystemDirectory))
        {
            var chemin = Path.Combine(dossier, executable);
            if (File.Exists(chemin))
                return chemin;
            if (!executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(chemin + ".exe"))
                return chemin + ".exe";
        }
        return null;
    }
}
