using System.Text.Json;
using Hygie.Coeur.Securite;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Sauvegarde;

/// <param name="Titre">Ce que le proche lit sur le bouton, et ce que l'on choisit pour lui.</param>
/// <param name="Lieu">La page d'Hygie qui s'ouvre ; vide quand le geste se fait ailleurs.</param>
public sealed record GesteAide(string Id, string Titre, string Detail, string Lieu = "");

/// <summary>Les gestes proposés à un PC de la famille, tels qu'ils passent par le dossier partagé.</summary>
/// <param name="Vers">Le PC à qui ils s'adressent : un fichier recopié sous un autre nom ne parle à personne.</param>
public sealed record ProposAide(string Vers, string De, DateTime Date, IReadOnlyList<string> Gestes);

/// <summary>
/// Aider quelqu'un qui n'est pas là. Il dit, d'un choix, ce qui ne va pas ; on lui répond par quelques gestes, qu'il trouve
/// en gros boutons. Les gestes sont écrits ici et nulle part ailleurs : le dossier partagé n'en porte que le nom, si bien
/// que personne ne peut y glisser une phrase, une adresse ou un ordre. Un geste ouvre une page, il ne fait rien d'autre.
/// </summary>
public static class AideFamille
{
    private const string SousDossier = "Aide";
    public const int GestesMaximum = 6;

    /// <summary>Passé ce délai, la réponse d'hier embrouille plus qu'elle n'aide.</summary>
    internal static readonly TimeSpan Duree = TimeSpan.FromDays(14);

    /// <summary>Ce que l'on peut dire ne pas aller.</summary>
    public static IReadOnlyList<(string Id, string Texte)> Sujets { get; } =
    [
        ("lent", "Il est lent"), ("internet", "Internet ne marche pas"), ("son", "Le son ou la caméra"), ("imprimante", "L'imprimante"), ("fichier", "J'ai perdu un fichier"),
        ("message", "Un message bizarre est apparu"), ("arnaque", "On m'a peut-être arnaqué"), ("autre", "Autre chose"),
    ];

    public static IReadOnlyList<GesteAide> Gestes { get; } =
    [
        new("appeler", "Appelle-moi", "Au numéro que tu as déjà, jamais à celui qu'un message affiche à l'écran."),
        new("redemarrer", "Redémarre le PC", "Menu Démarrer, le bouton Marche/Arrêt, puis « Redémarrer ». Enregistre d'abord ce que tu fais."),
        new("verifier", "Fais vérifier le PC", "Le bouton « Tout vérifier » regarde tout et ne change rien.", "Accueil"),
        new("panne", "Choisis ce qui ne marche pas", "Hygie cherche la cause et te dit quoi faire.", "Ça ne marche pas"),
        new("materiel", "Essaie le son, le micro et la caméra", "Chaque essai se fait d'un bouton.", "Ça ne marche pas › Essayer le matériel"),
        new("imprimante", "Regarde l'imprimante", "Tu peux y vider la file d'attente quand un document reste coincé.", "Optimisation › Imprimantes"),
        new("fichier", "Cherche ton fichier", "Tape un mot de son nom.", "Ça ne marche pas › Un fichier perdu"),
        new("arnaque", "Suis les étapes après une arnaque", "Ne paie rien et ne rappelle personne avant de les avoir lues.", Arnaque.Page),
        new("sauvegarder", "Fais une sauvegarde", "Branche ton disque, puis « Sauvegarder ».", "Sauvegarde › Copier"),
        new("place", "Fais de la place", "Garde ce qui est déjà coché.", "Nettoyage › Fichiers"),
        new("logiciels", "Mets tes logiciels à jour", "« Tout cocher », puis « Mettre à jour ».", "Mises à jour › Logiciels"),
        new("windows", "Regarde Windows Update", "Lance ce qui attend, puis laisse le PC redémarrer.", "Mises à jour › Windows Update"),
        new("protections", "Regarde les protections", "Ce qui manque est en tête, avec un bouton à côté.", "Sécurité › Protections"),
        new("lancements", "Allège le démarrage", "Coupe ce que tu ne reconnais pas : rien n'est désinstallé.", "Programmes › Démarrage"),
    ];

    /// <summary>Les gestes à cocher d'avance selon ce que le proche a dit.</summary>
    public static IReadOnlyList<string> Conseilles(string sujet) => sujet switch
    {
        "lent" => ["redemarrer", "verifier", "lancements"],
        "internet" => ["redemarrer", "panne"],
        "son" => ["materiel", "panne"],
        "imprimante" => ["imprimante", "panne"],
        "fichier" => ["fichier"],
        "message" or "arnaque" => ["appeler", "arnaque"],
        _ => ["appeler", "verifier"],
    };

    public static string Dire(string sujet) => Sujets.FirstOrDefault(s => s.Id == sujet).Texte ?? "";

    internal static IReadOnlyList<string> Connus(IEnumerable<string>? gestes) => [.. (gestes ?? []).Where(g => Gestes.Any(c => c.Id == g)).Distinct().Take(GestesMaximum)];

    private static string Fichier(string dossier, string machine) => Path.Combine(dossier, PcDeLaFamille.SousDossier, SousDossier, machine + ".json");

    /// <exception cref="IOException">Le dossier ne répond pas, ou refuse l'écriture.</exception>
    public static void Proposer(string dossier, string machine, string de, IEnumerable<string> gestes, DateTime maintenant)
    {
        if (!Volumes.Repond(dossier))
            throw new DirectoryNotFoundException($"{dossier} ne répond pas.");
        // Le nom vient d'un fichier du dossier : il ne choisit pas où l'on écrit.
        if (machine.Length == 0 || machine != Path.GetFileName(machine) || machine.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new IOException($"« {machine} » n'est pas un nom de PC.");
        var fichier = Fichier(dossier, machine);
        using var tenu = DossierTenu.Creer(Path.GetDirectoryName(fichier)!);
        DossierDonnees.Ecrire(fichier, JsonSerializer.Serialize(new ProposAide(machine, PcDeLaFamille.Court(de), maintenant, Connus(gestes)), PcDeLaFamille.Options));
    }

    /// <summary>Ce que quelqu'un propose à ce PC ; nul s'il n'y a rien, ou plus rien de récent.</summary>
    public static ProposAide? Lire(string dossier, string machine, DateTime maintenant) =>
        PcDeLaFamille.LireFichier<ProposAide>(Fichier(dossier, machine)) is { } p ? Propre(p, machine, maintenant) : null;

    internal static ProposAide? Propre(ProposAide p, string machine, DateTime maintenant) =>
        string.Equals(p.Vers, machine, StringComparison.OrdinalIgnoreCase) && p.Date <= maintenant.AddDays(1) && maintenant - p.Date < Duree && Connus(p.Gestes) is { Count: > 0 } gestes
            ? new(machine, PcDeLaFamille.Court(p.De), p.Date, gestes) : null;

    /// <summary>Une réponse arrivée pour ce PC, puis chaque PC qui demande de l'aide ; ce qui a déjà été dit ne se redit pas.</summary>
    /// <returns>« Marque » : à retenir pour ne pas l'annoncer deux fois.</returns>
    public static IReadOnlyList<(string Marque, string Titre, string Texte, bool Recue)> Annoncer(ProposAide? propos, IReadOnlyList<ResumePc> pcs, IReadOnlyCollection<string> dites, DateTime maintenant)
    {
        var liste = new List<(string Marque, string, string, bool)>();
        if (propos is not null)
            liste.Add(($"réponse {propos.Date:O}", "Ta famille t'a répondu", $"{Mots.Nombre(propos.Gestes.Count, "geste à faire", "gestes à faire")}. Clique ici pour les voir.", true));
        liste.AddRange(pcs.Where(r => !r.EstCePc && r.Appel.Length > 0 && EstRecent(r.AppelLe, maintenant)).Select(r => ($"appel {r.Machine} {r.AppelLe:O}", $"{r.Affiche} demande de l'aide", $"{Dire(r.Appel)}. Clique ici pour lui proposer quoi faire.", false)));
        return liste.Where(a => !dites.Contains(a.Marque)).ToList();
    }

    /// <summary>Un appel vieux de deux semaines a trouvé sa réponse, ou n'en attend plus.</summary>
    public static bool EstRecent(DateTime? date, DateTime maintenant) => date is { } d && d <= maintenant.AddDays(1) && maintenant - d < Duree;
}
