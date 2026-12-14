using System.Runtime.InteropServices;
using Microsoft.CSharp.RuntimeBinder;

namespace NettoyeurPC.Coeur.Demarrage;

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
        Parcourir(service.GetFolder("\\"), elements);
        return elements;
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
        if (element.Origine != OrigineDemarrage.TachePlanifiee || !element.CibleIntrouvable)
            throw new InvalidOperationException("Seule une tâche dont le programme a disparu peut être supprimée.");
        dynamic service = Connecter() ?? throw new InvalidOperationException("Planificateur de tâches indisponible.");
        int separateur = element.Cle.LastIndexOf('\\');
        var dossier = separateur <= 0 ? "\\" : element.Cle[..separateur];
        var nom = element.Cle[(separateur + 1)..];
        dynamic repertoire = service.GetFolder(dossier);
        dynamic tache = repertoire.GetTask(nom);
        string xml = tache.Xml;
        var sauvegarde = NettoyeurPC.Coeur.Systeme.Sauvegardes.NouveauFichier("tache-" + nom, ".xml");
        File.WriteAllText(sauvegarde, xml, System.Text.Encoding.Unicode);
        repertoire.DeleteTask(nom, 0);
        return sauvegarde;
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

    private static void Parcourir(dynamic dossier, List<ElementDemarrage> elements)
    {
        string chemin = dossier.Path;
        if (chemin.StartsWith(@"\Microsoft", StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            foreach (dynamic tache in dossier.GetTasks(AvecTachesMasquees))
            {
                var element = Lire(tache);
                if (element is not null)
                    elements.Add(element);
            }
            foreach (dynamic sousDossier in dossier.GetFolders(0))
                Parcourir(sousDossier, elements);
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException or RuntimeBinderException)
        {
            // Dossier réservé à un autre compte ou à l'administrateur : on passe.
        }
    }

    private static ElementDemarrage? Lire(dynamic tache)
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
            if (!auDemarrage)
                return null;

            string commande = "";
            foreach (dynamic action in definition.Actions)
            {
                int type = action.Type;
                if (type != ActionExecution)
                    continue;
                string programme = ((string)action.Path).Trim('"');
                string arguments = action.Arguments ?? "";
                commande = arguments.Length == 0 ? $"\"{programme}\"" : $"\"{programme}\" {arguments}";
                break;
            }
            if (commande.Length == 0)
                return null;

            string nom = tache.Name;
            string cheminTache = tache.Path;
            bool actif = tache.Enabled;
            return GestionnaireDemarrage.Creer(nom, cheminTache, commande, OrigineDemarrage.TachePlanifiee, actif);
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException or RuntimeBinderException)
        {
            return null;
        }
    }
}
