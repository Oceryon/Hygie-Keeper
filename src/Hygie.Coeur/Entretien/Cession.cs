using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Entretien;

/// <param name="Cle">Pour retenir qu'elle est cochée.</param>
/// <param name="Niveau">Nul quand seul l'utilisateur sait si c'est fait.</param>
/// <param name="Lien">Une page d'Hygie (« Sauvegarde › Copier ») ou une adresse de Windows ou d'un site ; vide sans.</param>
public sealed record EtapeCession(string Cle, string Nom, string Detail, Niveau? Niveau = null, string Lien = "", string Bouton = "");

/// <param name="Copie">La dernière sauvegarde complète ; nulle, il n'y en a pas.</param>
/// <param name="EnLigne">Fichiers que la sauvegarde n'a pas pu prendre.</param>
/// <param name="Chiffre">Nul si Windows ne le dit pas.</param>
/// <param name="AutresDisques">Lettres des disques internes en plus de celui de Windows.</param>
public sealed record EtatCession(DateTime? Copie, bool CopieIncomplete, int EnLigne, IReadOnlyList<string> Licences, bool? Chiffre, IReadOnlyList<string> AutresDisques)
{
    /// <summary>Parties de jeux, courriels et autres trouvés hors des dossiers sauvegardés.</summary>
    public IReadOnlyList<string> Oublies { get; init; } = [];
}

/// <summary>
/// Donner, vendre ou jeter ce PC : dans l'ordre, ce qui se perd si on l'oublie, puis l'effacement. C'est Windows qui
/// efface, à la demande de l'utilisateur et sur sa propre page : Hygie prépare et n'y touche pas.
/// </summary>
public static class Cession
{
    internal const string Effacer = "effacer";

    /// <summary>Des logiciels dont la licence se compte par PC, et s'y perd si on ne la libère pas avant.</summary>
    private static readonly (string Debut, string Nom)[] ALiberer =
    [
        ("Adobe", "Adobe"), ("Microsoft 365", "Microsoft 365"), ("Microsoft Office", "Microsoft Office"), ("Autodesk", "Autodesk"), ("AutoCAD", "Autodesk"), ("Antidote", "Antidote"),
        ("iTunes", "iTunes (autorisation de l'ordinateur)"), ("Ableton", "Ableton Live"), ("FL Studio", "FL Studio"), ("Cubase", "Cubase"), ("Native Instruments", "Native Instruments"),
        ("DxO", "DxO"), ("Capture One", "Capture One"), ("Affinity", "Affinity"), ("CorelDRAW", "CorelDRAW"), ("VMware Workstation", "VMware Workstation"), ("Parallels", "Parallels"),
        ("JetBrains", "JetBrains"), ("MATLAB", "MATLAB"), ("SOLIDWORKS", "SOLIDWORKS"), ("Kobo", "Kobo"), ("Audible", "Audible"),
    ];

    /// <summary>Par le début du nom : « Lecteur pour Adobe » n'a pas de licence à rendre.</summary>
    internal static IReadOnlyList<string> Licences(IEnumerable<string> programmes) => programmes
        // Gratuits, donc sans licence à rendre.
        .Where(p => !p.Contains("Reader", StringComparison.OrdinalIgnoreCase) && !p.Contains("Acrobat (64-bit)", StringComparison.OrdinalIgnoreCase) && !p.Contains("Refresh Manager", StringComparison.OrdinalIgnoreCase))
        .SelectMany(p => ALiberer.Where(l => p.StartsWith(l.Debut, StringComparison.OrdinalIgnoreCase)).Select(l => l.Nom)).Distinct().Order(StringComparer.CurrentCultureIgnoreCase).ToList();

    public static EtatCession Lire(CancellationToken jeton)
    {
        var p = Preferences.Lire();
        var regles = new[] { p.Sauvegarde, p.SecondeSauvegarde }.OfType<ReglageSauvegarde>().Where(r => r.Derniere is not null).ToList();
        var derniere = regles.MaxBy(r => r.Derniere);
        var racine = Path.GetPathRoot(Environment.SystemDirectory)!;
        return new(derniere?.Derniere, derniere?.Incomplete == true, derniere is null ? 0 : EnLigne.Lister(derniere.Dossiers, jeton).Count,
            Licences(new InventaireProgrammes(SourcesProgrammes.Systeme()).Lister().Select(x => x.Nom)), Volumes.EstChiffre(racine),
            Volumes.Lister().Where(l => !l.Externe && !l.Racine.Equals(racine, StringComparison.OrdinalIgnoreCase)).Select(l => l.Lettre).ToList())
        {
            Oublies = HorsDesDossiers.Chercher(derniere?.Dossiers ?? ReglageSauvegarde.DossiersDOrigine(), jeton).Select(o => o.Nom).ToList(),
        };
    }

    public static IReadOnlyList<EtapeCession> Etapes(EtatCession e, DateTime maintenant)
    {
        var etapes = new List<EtapeCession> { Copie(e, maintenant) };
        if (e.EnLigne > 0)
            etapes.Add(new("ligne", "Fichiers restés en ligne", $"{Mots.Nombre(e.EnLigne, "fichier")} de tes dossiers {Mots.Accorder(e.EnLigne, "n'est", "ne sont")} que chez ton service en ligne, et la sauvegarde ne les a pas. "
                + "Tu les retrouveras avec ton compte ; pour en avoir aussi une copie chez toi, fais-les revenir.", Niveau.Information, "Sauvegarde › En ligne", "Voir"));
        if (e.Oublies.Count > 0)
            etapes.Add(new("autres", "Ce qui n'est pas dans tes dossiers", $"Trouvé sur ce PC, et absent de ta sauvegarde : {string.Join(", ", e.Oublies)}. Ajoute ce que tu veux garder, puis ouvre une dernière fois les programmes que tu emploies : un autre range peut-être ses fichiers ailleurs.",
                Niveau.Alerte, "Sauvegarde › Copier", "Les ajouter"));
        else
            etapes.Add(new("autres", "Ce qui n'est pas dans tes dossiers", "Les sauvegardes de jeux, les bases de comptes, les courriels d'un logiciel de messagerie : ouvre une dernière fois les programmes que tu emploies, et vois où ils rangent leurs fichiers."));
        etapes.Add(new("programmes", "Programmes et réglages", "Hygie en écrit la liste sur ton disque de sauvegarde, et le PC suivant la reprendra. Aucun mot de passe n'y est : note celui de ton Wi-Fi.", null, "Sauvegarde › PC neuf", "Préparer"));
        etapes.Add(new("mots", "Mots de passe et favoris", "Vérifie sur ton téléphone ou un autre PC que ton navigateur ou ton gestionnaire de mots de passe les a bien synchronisés."));
        etapes.Add(new("double", "Codes de connexion", "Si ce PC te sert à confirmer tes connexions (Windows Hello, clés d'accès, application de codes), ajoute un autre moyen à tes comptes avant de l'effacer. Sinon, tu pourrais rester dehors."));
        if (e.Licences.Count > 0)
            etapes.Add(new("licences", "Licences à libérer", $"Déconnecte ce PC dans : {string.Join(", ", e.Licences)}. Leur licence se compte par ordinateur, et resterait prise par celui-ci."));
        etapes.Add(new("peripheriques", "Clés, cartes et appareils", "Une clé USB dans la façade, une carte mémoire, le récepteur d'une souris : regarde les prises avant de le laisser partir."));
        etapes.Add(new(Effacer, "Effacer le PC", Effacement(e), null, "ms-settings:recovery", "Ouvrir la page de Windows"));
        etapes.Add(new("compte", "Retirer le PC de ton compte", "Une fois le PC effacé, depuis un autre appareil : retire-le de la liste de ton compte Microsoft, sinon il reste lié à toi.", null, "https://account.microsoft.com/devices", "Ouvrir mon compte"));
        return etapes;
    }

    private static EtapeCession Copie(EtatCession e, DateTime maintenant)
    {
        const string Nom = "Une copie de tes fichiers", Page = "Sauvegarde › Copier";
        if (e.Copie is not { } d)
            return new("copie", Nom, "Hygie n'en a fait aucune. Après l'effacement, rien ne se récupère : c'est l'étape qui compte le plus.", Niveau.Alerte, Page, "Sauvegarder");
        if (e.CopieIncomplete)
            return new("copie", Nom, $"La dernière, du {d:dd/MM/yyyy}, n'est pas complète. Relance-la avant d'aller plus loin.", Niveau.Alerte, Page, "Sauvegarder");
        return maintenant - d > TimeSpan.FromHours(24)
            ? new("copie", Nom, $"La dernière est du {d:dd/MM/yyyy}. Refais-en une aujourd'hui : elle ne copiera que ce qui a changé.", Niveau.Alerte, Page, "Sauvegarder")
            : new("copie", Nom, $"Faite le {d:dd/MM/yyyy à HH:mm}. Vérifie sur un autre appareil qu'elle s'ouvre.", Niveau.Bon, "Sauvegarde › Essayer", "Essayer");
    }

    /// <summary>Le bon choix dépend du disque : chiffré, la clé détruite suffit ; en clair, il faut réécrire par-dessus.</summary>
    private static string Effacement(EtatCession e) =>
        "Sur la page de Windows, « Réinitialiser ce PC », puis « Supprimer tout ». Ouvre ensuite « Modifier les paramètres »"
        + (e.Chiffre == true ? " : ton disque est chiffré, l'effacement ordinaire suffit donc à le rendre illisible."
            : " et allume « Nettoyer les données » : sans cela, ce que tu as effacé se retrouve avec un logiciel ordinaire. Compte plusieurs heures, PC branché.")
        + (e.AutresDisques.Count > 0 ? $" Allume aussi l'effacement de tous les lecteurs : {string.Join(", ", e.AutresDisques)} {Mots.Accorder(e.AutresDisques.Count, "n'est pas touché", "ne sont pas touchés")} sinon." : "");
}
