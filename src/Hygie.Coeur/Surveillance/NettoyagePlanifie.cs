using System.Globalization;
using System.Runtime.InteropServices;

namespace Hygie.Coeur.Surveillance;

/// <param name="Modifiee">
/// La tâche a été changée à la main dans le Planificateur et ne se résume plus à un jour et une heure :
/// Jour et Heure n'ont alors pas de sens.
/// </param>
/// <param name="Quotidien">Tous les jours à cette heure : Jour n'a alors pas de sens.</param>
/// <param name="Illisible">La tâche est là, mais Windows ne sait plus la rendre.</param>
public sealed record Planification(DayOfWeek Jour, int Heure, string Executable, DateTime? DerniereExecution, DateTime? Prochaine, bool Modifiee = false, bool Illisible = false, bool Quotidien = false)
{
    public string Texte => Illisible ? "La tâche est là, mais Windows ne sait plus la lire : enregistre-la de nouveau."
        : Modifiee ? "Tâche modifiée à la main dans le Planificateur de tâches."
        : Quotidien ? $"Chaque jour à {Heure} h."
        : $"Chaque {CultureInfo.GetCultureInfo("fr-FR").DateTimeFormat.GetDayName(Jour)} à {Heure} h.";
}

/// <summary>
/// Nettoyage hebdomadaire par une tâche du Planificateur, au nom de l'utilisateur, et avec les droits
/// d'administrateur seulement si Hygie s'ouvre toujours ainsi :
/// Hygie.exe --nettoyage-auto. Rattrapée au prochain démarrage si le PC était éteint, jamais
/// lancée sur batterie.
/// </summary>
public static class NettoyagePlanifie
{
    public const string NomParDefaut = "Hygie - nettoyage planifié";
    public const string Argument = "--nettoyage-auto";
    public const string NomMisesAJour = "Hygie - mises à jour planifiées";
    public const string ArgumentMisesAJour = "--mises-a-jour-auto";

    /// <summary>Ce que lance chaque passage : la seule chose qu'une tâche d'Hygie ait le droit de faire en administrateur.</summary>
    private static readonly (string Nom, string Argument, string Description, string Limite)[] Passages =
    [
        (NomParDefaut, Argument, "Nettoyage hebdomadaire des fichiers temporaires et caches (catégories cochées par défaut).", "PT1H"),
        // Quatre heures d'attente au plus, puis plusieurs gros installateurs à la suite : en couper un abîmerait le logiciel.
        (NomMisesAJour, ArgumentMisesAJour, "Mise à jour, par winget, des logiciels choisis dans Hygie.", "PT10H"),
    ];

    private const int TousLesJours = 0b111_1111;
    private const int TriggerHebdomadaire = 3;
    private const int ActionExecutable = 0;
    private const int CreerOuMettreAJour = 6;
    private const int JetonInteractif = 3;

    public static Planification? Lire(string nom = NomParDefaut)
    {
        dynamic tache;
        try { tache = Dossier().GetTask(nom); }
        catch (FileNotFoundException) { return null; }
        catch (Exception e) when (Systeme.ErreurWindows.Est(e))
        {
            Systeme.Suivi.NoterErreur("planificateur", e);
            return null;
        }
        try { return Lire(tache); }
        catch (Exception e) when (Systeme.ErreurWindows.Est(e))
        {
            Systeme.Suivi.NoterErreur("planificateur", e);
            return new Planification(DayOfWeek.Sunday, 0, "", null, null, Modifiee: true, Illisible: true);
        }
    }

    private static Planification Lire(dynamic tache)
    {
        dynamic definition = tache.Definition;
        (DayOfWeek Jour, int Heure, bool Quotidien)? creneau = null;
        var executable = "";
        if ((int)definition.Triggers.Count == 1)
        {
            dynamic declencheur = definition.Triggers.Item(1);
            if ((int)declencheur.Type == TriggerHebdomadaire)
                creneau = Creneau((int)declencheur.DaysOfWeek, (string)declencheur.StartBoundary);
        }
        if ((int)definition.Actions.Count > 0)
        {
            dynamic action = definition.Actions.Item(1);
            if ((int)action.Type == ActionExecutable)
                executable = (string)action.Path;
        }
        return new Planification(creneau?.Jour ?? DayOfWeek.Sunday, creneau?.Heure ?? 0, executable,
            Date((DateTime)tache.LastRunTime), Date((DateTime)tache.NextRunTime), Modifiee: creneau is null, Quotidien: creneau?.Quotidien ?? false);
    }

    /// <summary>Nul si le déclencheur hebdomadaire ne tient pas en une heure, un jour précis ou tous les jours.</summary>
    internal static (DayOfWeek Jour, int Heure, bool Quotidien)? Creneau(int jours, string? debut)
    {
        var choisis = Enumerable.Range(0, 7).Where(j => (jours & (1 << j)) != 0).ToList();
        return choisis.Count is 1 or 7 && DateTime.TryParse(debut, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? ((DayOfWeek)choisis[0], date.Hour, choisis.Count == 7)
            : null;
    }

    /// <param name="nom">Un des deux passages d'Hygie ; pour les essais, un autre nom fait un nettoyage.</param>
    /// <param name="eleve">Passage en administrateur : à ne demander que pour un exécutable que rien ne peut remplacer.</param>
    public static void Enregistrer(string executable, DayOfWeek jour, int heure, string nom = NomParDefaut, bool eleve = false, bool quotidien = false)
    {
        dynamic service = Service();
        dynamic definition = Definir(service, executable, jour, heure, nom, eleve, quotidien);
        Systeme.Suivi.Noter("planificateur", $"enregistre « {nom} » : {(quotidien ? "chaque jour" : jour)} à {heure} h, {executable} {(string)definition.Actions.Item(1).Arguments}");
        try
        {
            if (eleve)
                Recreer(Dossier(service), nom, definition, Systeme.OuvertureAdministrateur.Verrou());
            else
                Dossier(service).RegisterTaskDefinition(nom, definition, CreerOuMettreAJour, null, null, JetonInteractif, null);
        }
        catch (UnauthorizedAccessException e) { throw Refus(nom, e); }
    }

    private static dynamic Definir(dynamic service, string executable, DayOfWeek jour, int heure, string nom, bool eleve, bool quotidien)
    {
        var (_, argument, description, limite) = Passages.FirstOrDefault(p => p.Nom == nom, Passages[0]);
        dynamic definition = service.NewTask(0);
        definition.RegistrationInfo.Author = "Hygie";
        definition.RegistrationInfo.Description = description;
        definition.Principal.LogonType = JetonInteractif;
        definition.Principal.RunLevel = eleve ? 1 : 0;
        definition.Settings.StartWhenAvailable = true;
        definition.Settings.DisallowStartIfOnBatteries = true;
        // Commencé, un passage finit même si le portable est débranché : interrompre un installateur abîme le logiciel.
        definition.Settings.StopIfGoingOnBatteries = false;
        definition.Settings.ExecutionTimeLimit = limite;
        definition.Settings.Enabled = true;

        dynamic declencheur = definition.Triggers.Create(TriggerHebdomadaire);
        declencheur.StartBoundary = (quotidien ? ProchainDebut(DateTime.Now, heure) : ProchainDebut(DateTime.Now, jour, heure)).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
        declencheur.DaysOfWeek = (short)(quotidien ? TousLesJours : 1 << (int)jour);
        declencheur.WeeksInterval = (short)1;

        dynamic action = definition.Actions.Create(ActionExecutable);
        action.Path = eleve ? Systeme.OuvertureAdministrateur.Lanceur(executable) : executable;
        action.Arguments = argument;
        return definition;
    }

    private const int TriggerQuotidien = 2;
    private const int IgnorerLesNouveaux = 2;

    /// <summary>
    /// Une tâche qui passe toutes les heures, sans droits d'administrateur. Le programme lancé décide seul s'il a
    /// quelque chose à faire : c'est ce qui rattrape un disque branché entre deux passages prévus.
    /// </summary>
    public static void EnregistrerHoraire(string executable, string nom, string argument, string description)
    {
        dynamic service = Service();
        dynamic definition = service.NewTask(0);
        definition.RegistrationInfo.Author = "Hygie";
        definition.RegistrationInfo.Description = description;
        definition.Principal.LogonType = JetonInteractif;
        definition.Principal.RunLevel = 0;
        definition.Settings.StartWhenAvailable = true;
        definition.Settings.DisallowStartIfOnBatteries = false;
        definition.Settings.StopIfGoingOnBatteries = false;
        definition.Settings.MultipleInstances = IgnorerLesNouveaux;
        definition.Settings.ExecutionTimeLimit = "PT12H";
        definition.Settings.Enabled = true;

        dynamic declencheur = definition.Triggers.Create(TriggerQuotidien);
        declencheur.StartBoundary = DateTime.Now.AddMinutes(10).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
        declencheur.DaysInterval = (short)1;
        declencheur.Repetition.Interval = "PT1H";
        declencheur.Repetition.Duration = "P1D";

        dynamic action = definition.Actions.Create(ActionExecutable);
        action.Path = executable;
        action.Arguments = argument;

        Systeme.Suivi.Noter("planificateur", $"enregistre « {nom} » : toutes les heures, {executable} {argument}");
        try { Dossier(service).RegisterTaskDefinition(nom, definition, CreerOuMettreAJour, null, null, JetonInteractif, null); }
        catch (UnauthorizedAccessException e) { throw Refus(nom, e); }
    }

    /// <summary>L'application a changé de dossier : la tâche la suit, sans rien perdre de ses autres réglages.</summary>
    public static void Rattacher(string nom, string executable)
    {
        try
        {
            dynamic dossier = Dossier();
            dynamic definition = dossier.GetTask(nom).Definition;
            dynamic action = definition.Actions.Item(1);
            if ((int)action.Type != ActionExecutable || string.Equals((string)action.Path, executable, StringComparison.OrdinalIgnoreCase)
                || !Path.GetFileName((string)action.Path).Equals("Hygie.exe", StringComparison.OrdinalIgnoreCase))
                return;
            action.Path = executable;
            dossier.RegisterTaskDefinition(nom, definition, CreerOuMettreAJour, null, null, JetonInteractif, null);
            Systeme.Suivi.Noter("planificateur", $"« {nom} » suit l'application : {executable}");
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException) { Systeme.Suivi.NoterErreur("planificateur", e); }
    }

    /// <summary>
    /// Enregistrer par-dessus une tâche existante garde ses anciens droits : créée sans administrateur, elle resterait
    /// modifiable par n'importe quel programme. Enregistrée d'abord pour vérifier que Windows l'accepte, puis refaite.
    /// </summary>
    private static void Recreer(dynamic dossier, string nom, dynamic definition, string droits)
    {
        dossier.RegisterTaskDefinition(nom, definition, CreerOuMettreAJour, null, null, JetonInteractif, null);
        dossier.DeleteTask(nom, 0);
        dossier.RegisterTaskDefinition(nom, definition, CreerOuMettreAJour, null, null, JetonInteractif, droits);
    }

    /// <summary>
    /// Donne aux passages déjà planifiés les droits d'administrateur, ou les leur retire, au même jour et à la même heure.
    /// À appeler en administrateur.
    /// </summary>
    public static void Accorder(string executable, bool eleve)
    {
        foreach (var (nom, argument, _, _) in Passages)
            try
            {
                dynamic service = Service();
                dynamic dossier = Dossier(service);
                dynamic ancienne = dossier.GetTask(nom).Definition;
                var voulu = eleve ? Systeme.OuvertureAdministrateur.Lanceur(executable) : executable;
                if (!Vise(ancienne, executable) || (int)ancienne.Principal.RunLevel == (eleve ? 1 : 0) && Lance(ancienne, voulu, argument))
                    continue;
                dynamic? definition = ARefaire(service, ancienne, executable, nom, eleve);
                if (definition is null && eleve)
                {
                    Systeme.Suivi.Noter("planificateur", $"« {nom} » garde ses droits ordinaires : son horaire a été changé à la main");
                    continue;
                }
                if (definition is null)
                {
                    // Rendre des droits ne se refuse jamais, même avec un horaire qu'Hygie ne sait pas écrire.
                    definition = ancienne;
                    definition.Principal.RunLevel = 0;
                    definition.Actions.Item(1).Path = voulu;
                    definition.Actions.Item(1).Arguments = argument;
                    definition.RegistrationInfo.SecurityDescriptor = null;  // sinon l'ancien l'emporte
                }
                Recreer(dossier, nom, definition, Systeme.OuvertureAdministrateur.Verrou(modifiable: !eleve));
                Systeme.Suivi.Noter("planificateur", $"« {nom} » passe {(eleve ? "en administrateur" : "avec des droits ordinaires")}");
            }
            catch (FileNotFoundException) { }
            catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException) { Systeme.Suivi.NoterErreur("planificateur", e); }
    }

    /// <summary>
    /// La même tâche, écrite à neuf. Créée sans administrateur, l'ancienne a pu être changée par n'importe quel programme :
    /// avec ses arguments, elle ferait faire à Hygie administrateur autre chose qu'un passage. On n'en reprend donc que le
    /// jour, l'heure et si elle est coupée ; nul s'ils ne se lisent pas.
    /// </summary>
    internal static object? ARefaire(dynamic service, dynamic ancienne, string executable, string nom, bool eleve)
    {
        if ((int)ancienne.Triggers.Count != 1)
            return null;
        dynamic declencheur = ancienne.Triggers.Item(1);
        if ((int)declencheur.Type != TriggerHebdomadaire || Creneau((int)declencheur.DaysOfWeek, (string)declencheur.StartBoundary) is not { } creneau)
            return null;
        dynamic refaite = Definir(service, executable, creneau.Jour, creneau.Heure, nom, eleve, creneau.Quotidien);
        refaite.Settings.Enabled = (bool)ancienne.Settings.Enabled;
        return refaite;
    }

    private static bool Vise(dynamic definition, string executable) => (int)definition.Actions.Count == 1
        && (int)definition.Actions.Item(1).Type == ActionExecutable && Systeme.OuvertureAdministrateur.Vise((string)definition.Actions.Item(1).Path, executable);

    private static bool Lance(dynamic definition, string programme, string argument)
    {
        dynamic action = definition.Actions.Item(1);
        return programme.Equals((string)action.Path, StringComparison.OrdinalIgnoreCase) && argument == (string?)action.Arguments && string.IsNullOrEmpty((string?)action.WorkingDirectory);
    }

    /// <summary>Une tâche enregistrée par Hygie lancé en administrateur ne se change ni ne se retire sans ces droits.</summary>
    private static UnauthorizedAccessException Refus(string nom, Exception e) =>
        new($"Windows refuse de toucher à la tâche « {nom} », créée en administrateur : ouvre Hygie en administrateur, puis recommence.", e);

    /// <summary>Lance la tâche tout de suite, par le Planificateur : le même chemin qu'un passage planifié.</summary>
    public static void Lancer(string nom = NomParDefaut) => Dossier().GetTask(nom).Run(null);

    /// <summary>État de la tâche (TASK_STATE : 3 prête, 4 en cours) et code de sortie du dernier passage.</summary>
    public static (int Etat, int DernierCode) Etat(string nom = NomParDefaut)
    {
        dynamic tache = Dossier().GetTask(nom);
        return ((int)tache.State, (int)tache.LastTaskResult);
    }

    public const int TacheEnCours = 4;

    public static void Supprimer(string nom = NomParDefaut)
    {
        Systeme.Suivi.Noter("planificateur", $"retire « {nom} »");
        try { Dossier().DeleteTask(nom, 0); }
        catch (FileNotFoundException) { }
        catch (COMException e) when ((uint)e.HResult == 0x80070002) { }
        catch (UnauthorizedAccessException e) { throw Refus(nom, e); }
    }

    /// <summary>Premier créneau (jour, heure) à venir : sert de point de départ au déclencheur.</summary>
    internal static DateTime ProchainDebut(DateTime maintenant, DayOfWeek jour, int heure)
    {
        var date = maintenant.Date.AddHours(heure).AddDays(((int)jour - (int)maintenant.DayOfWeek + 7) % 7);
        return date <= maintenant ? date.AddDays(7) : date;
    }

    internal static DateTime ProchainDebut(DateTime maintenant, int heure)
    {
        var date = maintenant.Date.AddHours(heure);
        return date <= maintenant ? date.AddDays(1) : date;
    }

    private static DateTime? Date(DateTime d) => d.Year < 2000 ? null : d;

    private static dynamic Service() => Systeme.ComposantsWindows.Planificateur();

    private static dynamic Dossier(dynamic? service = null) => (service ?? Service()).GetFolder(@"\");
}
