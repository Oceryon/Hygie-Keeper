using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Sauvegarde;

/// <summary>Ce qui est sauvegardé, où, et à quel rythme ; gardé dans preferences.json.</summary>
public sealed class ReglageSauvegarde
{
    /// <summary>Dossiers du PC copiés, chemins complets.</summary>
    public List<string> Dossiers { get; set; } = [];

    /// <summary>Le volume où copier (voir <see cref="Volumes.Identifiant"/>) ; vide tant qu'aucun n'est choisi.</summary>
    public string Volume { get; set; } = "";

    /// <summary>Lettre et nom du volume à son dernier passage, pour dire lequel brancher.</summary>
    public string Description { get; set; } = "";

    /// <summary>Heures entre deux passages : 1, 24 ou 168.</summary>
    public int Heures { get; set; } = 24;

    /// <summary>Jours pendant lesquels une version remplacée ou un fichier effacé restent sur le disque de sauvegarde.</summary>
    public int JoursVersions { get; set; } = 30;

    public DateTime? Derniere { get; set; }

    /// <summary>Les jours où une sauvegarde est allée au bout, sur les trois derniers mois : le rapport du mois les compte.</summary>
    public List<DateTime> Reussies { get; set; } = [];

    internal void NoterReussite(DateTime maintenant)
    {
        Reussies.RemoveAll(d => d < maintenant.Date.AddDays(-100) || d >= maintenant.Date);
        Reussies.Add(maintenant.Date);
    }

    public string DernierBilan { get; set; } = "";

    /// <summary>Le dernier passage a laissé des fichiers ou des dossiers de côté.</summary>
    public bool Incomplete { get; set; }

    /// <summary>Le grand changement qui attend une réponse ; vide s'il n'y en a pas.</summary>
    public string Attente { get; set; } = "";

    /// <summary>Ce changement porte la trace d'un logiciel qui prend les fichiers en otage.</summary>
    public bool AttenteOtage { get; set; }

    /// <summary>Quand ce disque a été choisi : une sauvegarde jamais faite se rappelle à partir de là.</summary>
    public DateTime? Choisie { get; set; }

    /// <summary>Dernière relecture de copies prises au hasard, et ce qu'elle a donné.</summary>
    public DateTime? DernierControle { get; set; }

    public string BilanControle { get; set; } = "";

    /// <summary>Le dernier contrôle a trouvé une copie illisible ou différente de l'original.</summary>
    public bool ControleMauvais { get; set; }

    /// <summary>Dernier rappel d'une sauvegarde en retard, pour ne pas le répéter toutes les heures.</summary>
    public DateTime? DernierRappel { get; set; }

    /// <summary>Faux tant que la sauvegarde est en pause.</summary>
    public bool Active { get; set; } = true;

    /// <summary>Les favoris des navigateurs partent avec les copies.</summary>
    public bool Favoris { get; set; } = true;

    /// <summary>Dernier essai de restauration mené jusqu'au bout.</summary>
    public DateTime? DernierEssai { get; set; }

    /// <summary>Un dossier du réseau, et non un disque de ce PC.</summary>
    public bool EstReseau => Volumes.EstReseau(Volume);

    /// <summary>Pourquoi on ne peut pas y copier maintenant.</summary>
    public string Absence => EstReseau ? $"{Description} ne répond pas."
        : Volumes.EstVerrouille(Volume) ? $"{Description} est branché, mais verrouillé : ouvre-le dans l'Explorateur et donne son mot de passe."
        : $"{Description} n'est pas branché.";

    /// <summary>Ce qu'il faut faire pour que la copie reprenne.</summary>
    public string ARetablir => EstReseau ? $"Vérifie que {Description} répond" : $"Branche {Description}";

    public bool EstChoisie => Volume.Length > 0 && Dossiers.Count > 0;

    public bool EstDue(DateTime maintenant) => Active && EstChoisie && (Derniere is not { } d || maintenant - d >= TimeSpan.FromHours(Heures));

    /// <summary>Un contrôle par mois suffit : relire use un disque dur et prend quelques minutes.</summary>
    public bool ControleDu(DateTime maintenant) => Derniere is not null && (DernierControle is not { } d || maintenant - d >= TimeSpan.FromDays(30));

    /// <summary>Un an sans avoir rendu un seul fichier pour voir : le moment d'essayer, avant d'en avoir besoin.</summary>
    public bool EssaiDu(DateTime maintenant) => Derniere is not null && (DernierEssai ?? Choisie) is { } d && maintenant - d >= TimeSpan.FromDays(365);

    /// <summary>Dossier de la sauvegarde sur ce lecteur : un par PC, pour qu'un même disque serve à plusieurs.</summary>
    public static string Racine(string lecteur) => Path.Combine(lecteur, "Hygie-Sauvegarde", Environment.MachineName);

    /// <summary>Ce qu'une sauvegarde neuve propose : les dossiers personnels qui existent.</summary>
    public static List<string> DossiersDOrigine() => new[]
        {
            Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures,
            Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.MyMusic,
        }.Select(Environment.GetFolderPath).Append(DossiersConnus.Lire(DossiersConnus.Telechargements) ?? "")
        .Where(d => Path.IsPathFullyQualified(d) && Directory.Exists(d)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}
