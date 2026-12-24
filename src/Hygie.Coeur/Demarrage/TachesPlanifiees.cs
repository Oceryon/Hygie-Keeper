using System.Collections.Concurrent;
using System.Security.Principal;
using Hygie.Coeur.Systeme;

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

    /// <param name="illisibles">Reçoit le nom des tâches que Windows énumère sans savoir les rendre.</param>
    public static IReadOnlyList<ElementDemarrage> Lister(ICollection<string>? illisibles = null) =>
        Connecter() is { } service ? Lister(((dynamic)service).GetFolder("\\"), illisibles) : [];

    internal static IReadOnlyList<ElementDemarrage> Lister(dynamic racine, ICollection<string>? illisibles)
    {
        var elements = new List<ElementDemarrage>();
        Parcourir(racine, (Action<object>)(t =>
        {
            if (Lire(t, false) is ElementDemarrage element)
                elements.Add(element);
        }), illisibles);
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
        Parcourir(t => actions[((string)t.Path).TrimStart('\\')] = Commande(t.Definition));
        return actions;
    }

    /// <param name="chemin">Tel que <see cref="Actions"/> le rend. Nul si la tâche n'existe plus ou ne se lit pas.</param>
    internal static bool? EstActive(string chemin)
    {
        try
        {
            int separateur = chemin.LastIndexOf('\\');
            return Connecter() is { } service ? (bool)((dynamic)service).GetFolder(separateur <= 0 ? "\\" : "\\" + chemin[..separateur]).GetTask(chemin[(separateur + 1)..]).Enabled : null;
        }
        catch (Exception e) when (ErreurWindows.Est(e)) { return null; }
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

    private static dynamic? Connecter() => Hygie.Coeur.Systeme.ComposantsWindows.Planificateur();

    /// <summary>Une tâche que Windows ne sait plus lire est passée, et les suivantes sont lues quand même.</summary>
    internal static void Parcourir(dynamic dossier, Action<object> recevoir, ICollection<string>? illisibles = null)
    {
        try
        {
            if (EstDeWindows((string)dossier.Path))
                return;
            foreach (dynamic tache in dossier.GetTasks(AvecTachesMasquees))
                try { recevoir(tache); }
                // Réservée à un autre compte ou à l'administrateur : rien d'anormal.
                catch (UnauthorizedAccessException) { }
                catch (Exception e) when (ErreurWindows.Est(e)) { NoterIllisible(tache, e, illisibles); }
        }
        catch (Exception e) when (ErreurWindows.Est(e)) { }  // Dossier réservé, de même.

        try
        {
            foreach (dynamic sousDossier in dossier.GetFolders(0))
                Parcourir(sousDossier, recevoir, illisibles);
        }
        catch (Exception e) when (ErreurWindows.Est(e)) { }
    }

    /// <summary>\Microsoft et ce qu'il contient ; pas \MicrosoftQuelqueChose, que n'importe quel logiciel peut créer.</summary>
    internal static bool EstDeWindows(string dossier) => (dossier + '\\').StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase);

    /// <summary>La supervision relit les tâches sans arrêt : chaque défaut n'entre qu'une fois dans le suivi.</summary>
    private static readonly ConcurrentDictionary<string, bool> Dites = new(StringComparer.OrdinalIgnoreCase);

    private static void NoterIllisible(dynamic tache, Exception e, ICollection<string>? illisibles)
    {
        string nom;
        try { nom = ((string)tache.Path).TrimStart('\\'); }
        catch (Exception autre) when (ErreurWindows.Est(autre)) { nom = "tâche sans nom"; }
        illisibles?.Add(nom);
        if (Dites.TryAdd(nom, true))
            Suivi.Noter("planificateur", $"« {nom} » illisible : {e.GetType().Name}, 0x{e.HResult:X8}, {e.Message.Trim()}", Suivi.Absorbee);
    }

    /// <param name="toutes">Faux pour ne garder que celles du démarrage et de l'ouverture de session.</param>
    private static ElementDemarrage? Lire(dynamic tache, bool toutes)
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
        if (!element.CibleIntrouvable)
            return element;
        // Seule la première action est lue : si la tâche en a d'autres, elle sert peut-être encore. Et le profil d'un autre
        // compte n'est pas celui-ci : %LocalAppData% y mène ailleurs, où le programme existe sans doute.
        bool incertain = (int)definition.Actions.Count > 1 || DependDuProfil(commande) && !EstCeCompte((string?)definition.Principal.UserId);
        return incertain ? element with { CibleIntrouvable = false } : element;
    }

    private static readonly string[] VariablesDeProfil = ["%localappdata%", "%appdata%", "%userprofile%", "%homepath%", "%temp%", "%tmp%", "%username%", "%onedrive"];

    internal static bool DependDuProfil(string commande) => VariablesDeProfil.Any(v => commande.Contains(v, StringComparison.OrdinalIgnoreCase));

    private static bool EstCeCompte(string? compte)
    {
        using var moi = WindowsIdentity.GetCurrent();
        return compte is not null && (compte.Equals(moi.Name, StringComparison.OrdinalIgnoreCase) || compte.Equals(Environment.UserName, StringComparison.OrdinalIgnoreCase)
            || compte.Equals(moi.User?.Value, StringComparison.OrdinalIgnoreCase));
    }

    private static string Commande(dynamic definition)
    {
        foreach (dynamic action in definition.Actions)
        {
            int type = action.Type;
            if (type != ActionExecution)
                continue;
            string programme = ((string?)action.Path ?? "").Trim('"');
            string arguments = action.Arguments ?? "";
            return arguments.Length == 0 ? $"\"{programme}\"" : $"\"{programme}\" {arguments}";
        }
        return "";
    }
}
