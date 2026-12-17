using System.Runtime.InteropServices;
using System.Security.Principal;

namespace Hygie.Coeur.Systeme;

/// <summary>
/// Ouvre Hygie en administrateur sans que Windows le demande à chaque fois : une tâche du Planificateur, sans
/// déclencheur, créée une seule fois avec l'accord de l'utilisateur et lancée ensuite à la demande.
/// Qui pourrait remplacer l'exécutable ou changer la tâche deviendrait administrateur sans le demander : l'un doit
/// être dans Program Files, l'autre ne se modifie pas sans ces droits, et seuls quelques arguments la traversent.
/// </summary>
public static class OuvertureAdministrateur
{
    public const string Nom = "Hygie - administrateur";
    public const string ArgumentActiver = "--activer-administrateur";
    public const string ArgumentRetirer = "--retirer-administrateur";

    /// <summary>Marque un lancement par la tâche : ses autres arguments sont triés, et il ne se relaie pas une seconde fois.</summary>
    public const string ArgumentTache = "--par-tache";

    public const string ArgumentPage = "--page";

    /// <summary>Suivi d'un numéro de processus : attendre sa fin avant de prendre la place.</summary>
    public const string ArgumentApres = "--apres";

    private const int ActionExecutable = 0;
    private const int CreerOuMettreAJour = 6;
    private const int JetonInteractif = 3;
    private const int DroitsLesPlusEleves = 1;

    /// <summary>Faux si un programme sans droits peut remplacer l'exécutable.</summary>
    public static bool DossierSur(string executable) =>
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) is { Length: > 0 } programmes && Chemins.EstDans(Path.GetFullPath(executable), programmes);

    /// <summary>Par où ouvrir Hygie en administrateur : son lanceur natif, ou elle-même si elle a été compilée sans lui.</summary>
    public static string Lanceur(string executable) =>
        Path.Combine(Path.GetDirectoryName(executable) ?? "", "Hygie.Lanceur.exe") is var lanceur && File.Exists(lanceur) ? lanceur : executable;

    /// <summary>Vrai si ce chemin, lu dans une tâche, mène à cette Hygie, par son lanceur ou non.</summary>
    internal static bool Vise(string chemin, string executable) =>
        new[] { executable, Path.Combine(Path.GetDirectoryName(executable) ?? "", "Hygie.Lanceur.exe") }.Contains(chemin, StringComparer.OrdinalIgnoreCase);

    /// <summary>Les tâches créées avant la version 1.23 ouvrent Hygie sans passer par son lanceur. À appeler en administrateur.</summary>
    public static void Renforcer(string executable)
    {
        if (Lanceur(executable) == executable)
            return;
        try
        {
            if (!string.Equals((string)Dossier().GetTask(Nom).Definition.Actions.Item(1).Path, Lanceur(executable), StringComparison.OrdinalIgnoreCase))
                Activer(executable);
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or InvalidOperationException) { Suivi.NoterErreur("administrateur", e); }
    }

    /// <summary>Vrai si la tâche existe, n'a pas été désactivée, et lance bien cet exécutable.</summary>
    public static bool Active(string executable)
    {
        try
        {
            dynamic tache = Dossier().GetTask(Nom);
            dynamic definition = tache.Definition;
            return (bool)tache.Enabled && (int)definition.Principal.RunLevel == DroitsLesPlusEleves && (int)definition.Actions.Count == 1
                && Vise((string)definition.Actions.Item(1).Path, executable);
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Hygie est administrateur et s'ouvre toujours ainsi : ses passages planifiés peuvent l'être aussi.</summary>
    public static bool Accordee => Privileges.EstAdministrateur() && Active(Environment.ProcessPath!);

    /// <summary>Crée la tâche. À appeler en administrateur.</summary>
    /// <param name="compte">Compte attendu : si Windows a demandé le mot de passe d'un autre, la tâche serait pour lui.</param>
    public static void Activer(string executable, string? compte = null)
    {
        if (!DossierSur(executable))
            throw new InvalidOperationException($"{executable} peut être remplacé par n'importe quel programme : Hygie doit d'abord être installée dans Program Files.");
        var moi = WindowsIdentity.GetCurrent().User!.Value;
        if (compte is not null && compte != moi)
            throw new InvalidOperationException("L'accord a été donné par un autre compte que celui qui utilise Hygie : ce compte-ci n'est pas administrateur.");
        dynamic service = Service();
        dynamic definition = service.NewTask(0);
        definition.RegistrationInfo.Author = "Hygie";
        definition.RegistrationInfo.Description = "Ouvre Hygie en administrateur à la demande, sans question. Se retire dans ses Réglages.";
        definition.Principal.LogonType = JetonInteractif;
        definition.Principal.RunLevel = DroitsLesPlusEleves;
        definition.Settings.DisallowStartIfOnBatteries = false;
        definition.Settings.StopIfGoingOnBatteries = false;
        definition.Settings.ExecutionTimeLimit = "PT0S";  // sans limite : l'application reste ouverte des jours
        definition.Settings.MultipleInstances = 0;        // une relance attend la fin de la précédente
        definition.Settings.Priority = 4;                 // normale ; une tâche tourne sinon au ralenti
        dynamic action = definition.Actions.Create(ActionExecutable);
        action.Path = Lanceur(executable);
        action.Arguments = $"{ArgumentTache} $(Arg0)";
        Suivi.Noter("planificateur", $"enregistre « {Nom} » : {executable}");
        Dossier(service).RegisterTaskDefinition(Nom, definition, CreerOuMettreAJour, null, null, JetonInteractif, Verrou());
        Surveillance.NettoyagePlanifie.Accorder(executable, eleve: true);
    }

    /// <summary>
    /// Droits sur une tâche. Administrateurs et système : tout. L'utilisateur sans ces droits : lire et lancer, et la
    /// modifier seulement si elle ne donne aucun droit.
    /// </summary>
    internal static string Verrou(bool modifiable = false) =>
        $"D:P(A;;FA;;;BA)(A;;FA;;;SY)(A;;{(modifiable ? "FA" : "GRGX")};;;{WindowsIdentity.GetCurrent().User})";

    public static void Retirer(string executable)
    {
        Surveillance.NettoyagePlanifie.Accorder(executable, eleve: false);
        Suivi.Noter("planificateur", $"retire « {Nom} »");
        try { Dossier().DeleteTask(Nom, 0); }
        catch (FileNotFoundException) { }
        catch (COMException e) when ((uint)e.HResult == 0x80070002) { }
    }

    /// <summary>Demande à la tâche d'ouvrir Hygie ; faux si elle ne le peut pas.</summary>
    public static bool Ouvrir(string executable, IReadOnlyList<string> arguments)
    {
        if (!Active(executable))
            return false;
        try
        {
            Lancement.CederPremierPlan();
            Dossier().GetTask(Nom).Run(string.Join(' ', Trier(arguments).Select(a => a.Contains(' ') ? $"\"{a}\"" : a)));
            return true;
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException)
        {
            Suivi.NoterErreur("administrateur", e);
            return false;
        }
    }

    /// <summary>
    /// Ce qu'un lancement sans droits peut demander à Hygie administrateur : ouvrir une page, se ranger dans la zone,
    /// attendre la fin d'un autre. Rien qui écrive, supprime ou désinstalle.
    /// </summary>
    internal static string[] Trier(IReadOnlyList<string> arguments)
    {
        var gardes = new List<string>();
        for (int i = 0; i < arguments.Count; i++)
        {
            bool suivi = i + 1 < arguments.Count;
            if (arguments[i].Equals(Installation.ArgumentZone, StringComparison.OrdinalIgnoreCase))
                gardes.Add(Installation.ArgumentZone);
            else if (arguments[i] == ArgumentApres && suivi && int.TryParse(arguments[i + 1], out int numero))
                (gardes, i) = ([.. gardes, ArgumentApres, $"{numero}"], i + 1);
            else if (arguments[i] == ArgumentPage && suivi && !arguments[i + 1].Contains('"') && !arguments[i + 1].StartsWith('-'))
                (gardes, i) = ([.. gardes, ArgumentPage, arguments[i + 1]], i + 1);
        }
        return [.. gardes];
    }

    /// <summary>Arguments à suivre vraiment : triés si c'est la tâche qui lance, tels quels sinon.</summary>
    public static string[] Recevoir(string[] arguments, out bool parTache)
    {
        parTache = arguments.Contains(ArgumentTache, StringComparer.OrdinalIgnoreCase);
        return parTache ? Trier(arguments) : arguments;
    }

    private static dynamic Service()
    {
        dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")!)!;
        service.Connect();
        return service;
    }

    private static dynamic Dossier(dynamic? service = null) => (service ?? Service()).GetFolder(@"\");
}
