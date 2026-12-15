using System.Globalization;
using System.Runtime.InteropServices;

namespace Hygie.Coeur.Surveillance;

public sealed record Planification(DayOfWeek Jour, int Heure, string Executable, DateTime? DerniereExecution, DateTime? Prochaine);

/// <summary>
/// Nettoyage hebdomadaire par une tâche du Planificateur, au nom de l'utilisateur et sans élévation :
/// Hygie.exe --nettoyage-auto. Rattrapée au prochain démarrage si le PC était éteint, jamais
/// lancée sur batterie.
/// </summary>
public static class NettoyagePlanifie
{
    public const string NomParDefaut = "Hygie - nettoyage planifié";
    public const string Argument = "--nettoyage-auto";
    public const string NomMisesAJour = "Hygie - mises à jour planifiées";
    public const string ArgumentMisesAJour = "--mises-a-jour-auto";

    private const int TriggerHebdomadaire = 3;
    private const int ActionExecutable = 0;
    private const int CreerOuMettreAJour = 6;
    private const int JetonInteractif = 3;

    public static Planification? Lire(string nom = NomParDefaut)
    {
        dynamic tache;
        try { tache = Dossier().GetTask(nom); }
        catch (COMException) { return null; }
        catch (FileNotFoundException) { return null; }

        dynamic definition = tache.Definition;
        dynamic declencheur = definition.Triggers.Item(1);
        dynamic action = definition.Actions.Item(1);
        int jours = (int)declencheur.DaysOfWeek;
        var jour = Enumerable.Range(0, 7).Select(i => (DayOfWeek)i).FirstOrDefault(j => (jours & (1 << (int)j)) != 0);
        var debut = DateTime.Parse((string)declencheur.StartBoundary, CultureInfo.InvariantCulture);
        return new Planification(jour, debut.Hour, (string)action.Path, Date((DateTime)tache.LastRunTime), Date((DateTime)tache.NextRunTime));
    }

    public static void Enregistrer(string executable, DayOfWeek jour, int heure, string nom = NomParDefaut,
        string argument = Argument, string description = "Nettoyage hebdomadaire des fichiers temporaires et caches (catégories cochées par défaut).")
    {
        dynamic service = Service();
        dynamic definition = service.NewTask(0);
        definition.RegistrationInfo.Author = "Hygie";
        definition.RegistrationInfo.Description = description;
        definition.Principal.LogonType = JetonInteractif;
        definition.Principal.RunLevel = 0;
        definition.Settings.StartWhenAvailable = true;
        definition.Settings.DisallowStartIfOnBatteries = true;
        definition.Settings.ExecutionTimeLimit = "PT1H";
        definition.Settings.Enabled = true;

        dynamic declencheur = definition.Triggers.Create(TriggerHebdomadaire);
        declencheur.StartBoundary = ProchainDebut(DateTime.Now, jour, heure).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
        declencheur.DaysOfWeek = (short)(1 << (int)jour);
        declencheur.WeeksInterval = (short)1;

        dynamic action = definition.Actions.Create(ActionExecutable);
        action.Path = executable;
        action.Arguments = argument;

        Dossier(service).RegisterTaskDefinition(nom, definition, CreerOuMettreAJour, null, null, JetonInteractif, null);
    }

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
        try { Dossier().DeleteTask(nom, 0); }
        catch (FileNotFoundException) { }
        catch (COMException e) when ((uint)e.HResult == 0x80070002) { }
    }

    /// <summary>Premier créneau (jour, heure) à venir : sert de point de départ au déclencheur.</summary>
    internal static DateTime ProchainDebut(DateTime maintenant, DayOfWeek jour, int heure)
    {
        var date = maintenant.Date.AddHours(heure).AddDays(((int)jour - (int)maintenant.DayOfWeek + 7) % 7);
        return date <= maintenant ? date.AddDays(7) : date;
    }

    private static DateTime? Date(DateTime d) => d.Year < 2000 ? null : d;

    private static dynamic Service()
    {
        dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")!)!;
        service.Connect();
        return service;
    }

    private static dynamic Dossier(dynamic? service = null) => (service ?? Service()).GetFolder(@"\");
}
