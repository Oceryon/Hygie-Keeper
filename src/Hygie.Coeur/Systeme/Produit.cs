namespace Hygie.Coeur.Systeme;

/// <summary>
/// Nom montré à l'utilisateur (fenêtre, menu Démarrer, notifications). Le projet, l'exécutable, le
/// dossier de données et les tâches planifiées gardent « Hygie », pour ne rien avoir à migrer.
/// </summary>
public static class Produit
{
    public const string Nom = "Hygie Keeper";

    /// <summary>Son nom chez winget, le gestionnaire de paquets de Windows (voir outils/winget.ps1).</summary>
    public const string IdentifiantWinget = "Oceryon.HygieKeeper";

    /// <summary>Noms qu'a portés le raccourci du menu Démarrer ; la désinstallation les retire aussi.</summary>
    internal static IReadOnlyList<string> AnciensNoms { get; } = ["Hygie Cleaner", "Hygie"];

    /// <summary>Déplace le dossier de données, pour essayer l'application sans toucher aux vraies données.</summary>
    public const string VariableDonnees = "HYGIE_DONNEES";

    /// <remarks>Ignorée par l'Hygie installée quand elle est administrateur : tout programme sait poser une variable, et celle-ci lèverait des précautions.</remarks>
    public static bool DonneesDEssai { get; } = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(VariableDonnees))
        && !(Privileges.EstAdministrateur() && OuvertureAdministrateur.DossierSur(Environment.ProcessPath!));

    /// <summary>%LocalAppData%\Hygie, sauf essai.</summary>
    public static string Donnees { get; } = DonneesDEssai
        ? Path.GetFullPath(Environment.GetEnvironmentVariable(VariableDonnees)!)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Hygie");

    public static string Version { get; } =
        System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "";
}
