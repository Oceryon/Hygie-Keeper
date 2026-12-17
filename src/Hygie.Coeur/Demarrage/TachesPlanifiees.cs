using System.Runtime.InteropServices;
using Microsoft.CSharp.RuntimeBinder;

namespace Hygie.Coeur.Demarrage;

/// <summary>
/// Tâches planifiées qui se lancent à l'ouverture de session ou au démarrage, hors tâches de Microsoft
/// (dossier \Microsoft, qu'il ne faut pas toucher). Passe par l'objet COM Schedule.Service, l'API
/// officielle du Planificateur de tâches.
/// </summary>
public static class TachesPlanifiees
{
    private const int DeclencheurDemarrage = 8;     // TASK_TRIGGER_BOOT
    private const int DeclencheurOuverture = 9;     // TASK_TRIGGER_LOGON
    private const int ActionExecution = 0;          // TASK_ACTION_EXEC
    private const int AvecTachesMasquees = 1;       // TASK_ENUM_HIDDEN

    public static IReadOnlyList<ElementDemarrage> Lister()
    {
        var elements = new List<ElementDemarrage>();
        dynamic? service = Connecter();
        if (service is null)
            return elements;
        Parcourir(service.GetFolder("\\"), (Action<object>)(t =>
        {
            if (Lire(t, false) is ElementDemarrage element)
                elements.Add(element);
        }));
        return elements;
    }

    /// <summary>Les tâches dont le programme a disparu, quel que soit leur déclencheur.</summary>
    /// <param name="avecDemarrage">Faux pour laisser celles du démarrage, que <see cref="Lister"/> rend déjà.</param>
    public static IReadOnlyList<ElementDemarrage> Disparues(bool avecDemarrage)
    {
        var disparues = new List<ElementDemarrage>();
        Parcourir(t =>
        {
            if (Lire(t, true) is ElementDemarrage { CibleIntrouvable: true } element && (avecDemarrage || Lire(t, false) is null))
                disparues.Add(element);
        });
        return disparues;
    }

    /// <summary>Ce que lance chaque tâche, quel que soit son déclencheur, par chemin de tâche. Celles de Windows sont laissées.</summary>
    internal static Dictionary<string, string> Actions()
    {
        var actions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (Connecter() is { } service)
            Parcourir(((dynamic)service).GetFolder("\\"), (Action<object>)(t =>
            {
                try { actions[((string)((dynamic)t).Path).TrimStart('\\')] = Commande(((dynamic)t).Definition); }
                catch (Exception e) when (e is COMException or UnauthorizedAccessException or RuntimeBinderException) { }
            }));
        return actions;
    }

    public static void ChangerEtat(ElementDemarrage element, bool actif)
    {
        if (element.Origine != OrigineDemarrage.TachePlanifiee)
            throw new ArgumentException("Cet élément n'est pas une tâche planifiée.", nameof(element));
        dynamic service = Connecter() ?? throw new InvalidOperationException("Planificateur de tâches indisponible.");
        int separateur = element.Cle.LastIndexOf('\\');
        var dossier = separateur <= 0 ? "\\" : element.Cle[..separateur];
        dynamic tache = service.GetFolder(dossier).GetTask(element.Cle[(separateur + 1)..]);
        tache.Enabled = actif;
    }

    /// <summary>Supprime une tâche orpheline après l'avoir exportée en XML (réimportable dans le Planificateur).</summary>
    public static string SupprimerOrpheline(ElementDemarrage element)
    {
        if (element.Origine != OrigineDemarrage.TachePlanifiee || !element.CibleIntrouvable || File.Exists(element.Executable))
            throw new InvalidOperationException("Seule une tâche dont le programme a disparu peut être supprimée.");
        dynamic service = Connecter() ?? throw new InvalidOperationException("Planificateur de tâches indisponible.");
        int separateur = element.Cle.LastIndexOf('\\');
        var dossier = separateur <= 0 ? "\\" : element.Cle[..separateur];
        var nom = element.Cle[(separateur + 1)..];
        dynamic repertoire = service.GetFolder(dossier);
        dynamic tache = repertoire.GetTask(nom);
        string xml = tache.Xml;
        var sauvegarde = Hygie.Coeur.Systeme.Sauvegardes.NouveauFichier("tache-" + nom, ".xml");
        Hygie.Coeur.Systeme.DossierDonnees.EcrireSauvegarde(sauvegarde, xml);
        repertoire.DeleteTask(nom, 0);
        return sauvegarde;
    }

    /// <summary>Passe à <paramref name="recevoir"/> toutes les tâches lisibles, hors celles de Windows.</summary>
    internal static void Parcourir(Action<dynamic> recevoir)
    {
        if (Connecter() is { } service)
            Parcourir(service.GetFolder("\\"), new Action<object>(t => recevoir(t)));
    }

    private static dynamic? Connecter()
    {
        var type = Type.GetTypeFromProgID("Schedule.Service");
        if (type is null)
            return null;
        dynamic service = Activator.CreateInstance(type)!;
        service.Connect();
        return service;
    }

    private static void Parcourir(dynamic dossier, Action<object> recevoir)
    {
        string chemin = dossier.Path;
        if (chemin.StartsWith(@"\Microsoft", StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            foreach (dynamic tache in dossier.GetTasks(AvecTachesMasquees))
                recevoir(tache);
            foreach (dynamic sousDossier in dossier.GetFolders(0))
                Parcourir(sousDossier, recevoir);
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException or RuntimeBinderException)
        {
            // Dossier réservé à un autre compte ou à l'administrateur : on passe.
        }
    }

    /// <param name="toutes">Faux pour ne garder que celles du démarrage et de l'ouverture de session.</param>
    private static ElementDemarrage? Lire(dynamic tache, bool toutes)
    {
        try
        {
            dynamic definition = tache.Definition;
            bool auDemarrage = false;
            foreach (dynamic declencheur in definition.Triggers)
            {
                int type = declencheur.Type;
                if (type is DeclencheurDemarrage or DeclencheurOuverture)
                    auDemarrage = true;
            }
            if (!auDemarrage && !toutes)
                return null;

            string commande = Commande(definition);
            if (commande.Length == 0)
                return null;

            string nom = tache.Name;
            string cheminTache = tache.Path;
            bool actif = tache.Enabled;
            var element = GestionnaireDemarrage.Creer(nom, cheminTache, commande, OrigineDemarrage.TachePlanifiee, actif);
            // Seule la première action est lue : si la tâche en a d'autres, elle sert peut-être encore.
            return (int)definition.Actions.Count > 1 ? element with { CibleIntrouvable = false } : element;
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException or RuntimeBinderException)
        {
            return null;
        }
    }

    private static string Commande(dynamic definition)
    {
        foreach (dynamic action in definition.Actions)
        {
            int type = action.Type;
            if (type != ActionExecution)
                continue;
            string programme = ((string)action.Path).Trim('"');
            string arguments = action.Arguments ?? "";
            return arguments.Length == 0 ? $"\"{programme}\"" : $"\"{programme}\" {arguments}";
        }
        return "";
    }
}
