using Hygie.Coeur.Entretien;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Supervision;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Securite;

/// <summary>Ce qui s'est passé, avec les mots de celui à qui c'est arrivé.</summary>
[Flags]
public enum CasArnaque
{
    Aucun = 0,

    /// <summary>Quelqu'un a pris la main sur le PC.</summary>
    Main = 1,

    /// <summary>Un mot de passe ou un code a été donné, ou tapé sur une fausse page.</summary>
    Secret = 2,

    /// <summary>Un paiement, un virement, un numéro de carte.</summary>
    Argent = 4,

    /// <summary>Une pièce jointe ouverte, un programme installé, une commande collée.</summary>
    Fichier = 8,

    /// <summary>Seulement une page ou un message qui fait peur.</summary>
    Page = 16,
}

/// <summary>Une chose arrivée sur le PC, que seul l'utilisateur peut dire voulue ou non.</summary>
/// <param name="Lignes">Le détail, une chose par ligne.</param>
/// <param name="Lien">Une page d'Hygie ou une adresse de Windows ; vide sans.</param>
/// <param name="Chemin">Un fichier à montrer dans l'Explorateur, à la place du lien.</param>
public sealed record TraceArnaque(string Titre, string Detail, Niveau Niveau, IReadOnlyList<string> Lignes, string Lien = "", string Bouton = "", string? Chemin = null);

/// <param name="Outils">Noms des logiciels de prise en main trouvés, pour le geste qui les retire.</param>
public sealed record BilanArnaque(IReadOnlyList<TraceArnaque> Traces, IReadOnlyList<string> NonLus, IReadOnlyList<string> Outils);

/// <summary>Tout ce qui a été lu, avant de choisir quoi en dire.</summary>
public sealed record RelevesArnaque
{
    public IReadOnlyList<OutilPriseEnMain> Outils { get; init; } = [];
    public bool BureauOuvert { get; init; }
    public IReadOnlyList<(string Nom, DateTime? Date)> Programmes { get; init; } = [];
    public IReadOnlyList<(string Chemin, DateTime Date, string Origine)> Fichiers { get; init; } = [];
    public IReadOnlyList<(string Nom, string Navigateur, DateTime? Date)> Extensions { get; init; } = [];
    public IReadOnlyList<SiteNotifiant> Sites { get; init; } = [];
    public IReadOnlyList<Inconnu> Inconnus { get; init; } = [];
    public IReadOnlyList<Evenement> Journal { get; init; } = [];
}

/// <summary>
/// « Je crois que je me suis fait avoir » : les gestes utiles, dans l'ordre où ils comptent, et ce qui est arrivé sur le PC
/// depuis ce jour-là. Hygie ne juge personne et n'efface rien : elle montre, et mène là où cela se retire.
/// </summary>
public static class Arnaque
{
    public const string Page = "Une arnaque ?";
    private const int LignesMontrees = 8;

    /// <summary>Ce qui peut s'ouvrir d'un double clic et agir, ou en contenir un.</summary>
    private static readonly string[] Dangereux =
        [".exe", ".msi", ".msix", ".appx", ".bat", ".cmd", ".ps1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".hta", ".scr", ".pif", ".com", ".lnk", ".url", ".iso", ".img", ".vhd", ".vhdx", ".reg", ".jar", ".one", ".xll", ".docm", ".xlsm"];

    /// <summary>Ce que les veilleurs ont pu voir d'un intrus. Le reste du journal, mises à jour comprises, n'y ressemble pas.</summary>
    private static readonly string[] Veilleurs = ["demarrage", "taches", "services", "comptes", "racines", "accroches", "distance", "effacement", "protections", "defender", "exploitation", "rafale"];

    // --- Ce qui est arrivé sur le PC ---

    public static BilanArnaque Examiner(DateTime depuis)
    {
        var lectures = new Lectures("arnaque");
        var navigateurs = new List<string>();
        var preferences = Preferences.Lire();
        var releves = new RelevesArnaque
        {
            Outils = lectures.Essayer("les logiciels de prise en main", PriseEnMain.Chercher, []),
            BureauOuvert = lectures.Essayer("le Bureau à distance", PriseEnMain.BureauOuvert, false),
            Programmes = lectures.Essayer("les programmes installés", () => new InventaireProgrammes(SourcesProgrammes.Systeme()).Lister().Select(p => (p.Nom, p.DateInstallation)).ToList(), []),
            Fichiers = lectures.Essayer("les téléchargements", () => FichiersArrives(PriseEnMain.LieuxDArrivee(), depuis), []),
            Extensions = lectures.Essayer("les extensions des navigateurs", () => ExtensionsNavigateur.Lister().Where(e => e.Origine != OrigineExtension.Navigateur).Select(e => (e.Nom, e.Navigateur, e.Date)).ToList(), []),
            Sites = lectures.Essayer("les notifications des sites", () => NotificationsSites.Lister(navigateurs), []),
            Inconnus = lectures.Essayer("les programmes lancés tout seuls", () => ARecognaitre.Examiner().Inconnus.Where(i => !EcartsSecurite.Contient(preferences, EcartsSecurite.Inconnu, i.Cle)).ToList(), []),
            Journal = lectures.Essayer("le journal de la supervision", () => new JournalSupervision(JournalSupervision.DossierParDefaut).Lire(depuis), []),
        };
        return new(Rediger(releves, depuis), [.. lectures.Manquees, .. navigateurs.Select(n => $"les notifications dans {n}")], releves.Outils.Select(o => o.Nom).ToList());
    }

    internal static IReadOnlyList<(string Chemin, DateTime Date, string Origine)> FichiersArrives(IEnumerable<string> dossiers, DateTime depuis) => dossiers.Where(Directory.Exists)
        .SelectMany(d => new DirectoryInfo(d).EnumerateFiles("*", new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, MaxRecursionDepth = 2 }))
        .Where(f => f.CreationTime >= depuis && Dangereux.Contains(f.Extension, StringComparer.OrdinalIgnoreCase))
        .OrderByDescending(f => f.CreationTime).Take(50).Select(f => (f.FullName, f.CreationTime, Origine(f.FullName))).ToList();

    /// <summary>Le site d'où vient un téléchargement, que le navigateur note à côté du fichier ; vide s'il ne l'a pas fait.</summary>
    internal static string Origine(string fichier)
    {
        try
        {
            using var lecteur = new StreamReader(fichier + ":Zone.Identifier");
            return DeLaZone(lecteur.ReadToEnd());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { return ""; }
    }

    /// <summary>Le nom du site seul : l'adresse entière porte parfois un jeton qui ouvre un compte.</summary>
    internal static string DeLaZone(string zone) => zone.Split('\n').Select(l => l.Trim())
        .Where(l => l.StartsWith("ReferrerUrl=", StringComparison.OrdinalIgnoreCase) || l.StartsWith("HostUrl=", StringComparison.OrdinalIgnoreCase))
        .Select(l => NotificationsSites.NomDuSite(l[(l.IndexOf('=') + 1)..])).FirstOrDefault(s => s is not null) ?? "";

    public static IReadOnlyList<TraceArnaque> Rediger(RelevesArnaque r, DateTime depuis)
    {
        var traces = new List<TraceArnaque>();
        // Windows ne note que le jour d'une installation : celle du matin compte pour la journée entière.
        bool Depuis(DateTime? date) => date is { } d && d.Date >= depuis.Date;

        foreach (var o in r.Outils)
        {
            bool suspect = o.Ouvert || Depuis(o.Date);
            traces.Add(new($"Prise en main à distance : {o.Nom}", o.Detail + (suspect ? " Si tu ne l'as pas voulu, c'est lui qu'il faut retirer d'abord." : " Si personne de confiance ne s'en sert avec toi, retire-le."),
                suspect ? Niveau.Alerte : Niveau.Information, [], o.Installe ? "Programmes › Programmes" : "", o.Installe ? "Voir les programmes" : o.Chemin is null ? "" : "Montrer le fichier", o.Installe ? null : o.Chemin));
        }
        if (r.BureauOuvert)
            traces.Add(new("Bureau à distance de Windows allumé", "Ce PC accepte qu'on l'ouvre depuis un autre, avec un mot de passe. Utile si tu t'en sers ; sinon, éteins-le.", Niveau.Information, [], "ms-settings:remotedesktop", "Voir dans Windows"));

        var programmes = r.Programmes.Where(p => Depuis(p.Date)).OrderByDescending(p => p.Date).ThenBy(p => p.Nom, StringComparer.CurrentCultureIgnoreCase).Select(p => $"{p.Nom}, le {p.Date:dd/MM/yyyy}").ToList();
        if (programmes.Count > 0)
            traces.Add(new(Mots.Nombre(programmes.Count, "programme installé ou mis à jour", "programmes installés ou mis à jour"), "Une mise à jour porte aussi la date du jour : cherche surtout un nom que tu ne connais pas.", Niveau.Information, Couper(programmes), "Programmes › Programmes", "Voir les programmes"));

        if (r.Fichiers.Count > 0)
            traces.Add(new(Mots.Nombre(r.Fichiers.Count, "fichier capable d'agir est arrivé", "fichiers capables d'agir sont arrivés"), "Dans Téléchargements ou sur le Bureau. Ne les ouvre pas pour voir ; ceux que tu n'as pas voulus partent à la Corbeille.", Niveau.Information,
                Couper(r.Fichiers.Select(f => $"{Path.GetFileName(f.Chemin)}, le {f.Date:dd/MM/yyyy à HH:mm}{(f.Origine.Length == 0 ? "" : $", venu de {f.Origine}")}").ToList()), "", "Montrer le fichier", r.Fichiers[0].Chemin));

        var extensions = r.Extensions.Where(e => Depuis(e.Date)).Select(e => $"{e.Nom}, dans {e.Navigateur}").ToList();
        if (extensions.Count > 0)
            traces.Add(new(Mots.Nombre(extensions.Count, "extension de navigateur ajoutée", "extensions de navigateur ajoutées"), "Une extension peut lire tout ce que tu fais dans le navigateur, mots de passe tapés compris.", Niveau.Alerte, Couper(extensions), "Programmes › Extensions", "Voir les extensions"));

        var sites = r.Sites.Where(s => Depuis(s.Depuis)).Select(s => $"{s.Site}, dans {s.Navigateur}").ToList();
        if (sites.Count > 0)
            traces.Add(new(Mots.Nombre(sites.Count, "site peut t'envoyer des notifications", "sites peuvent t'envoyer des notifications"), "Autorisés depuis ce jour-là. Une fausse alerte de virus en bas de l'écran vient souvent de là.", Niveau.Alerte, Couper(sites), "Programmes › Notifications", "Voir les sites"));

        if (r.Inconnus.Count > 0)
            traces.Add(new(Mots.Nombre(r.Inconnus.Count, "chose agit sans qu'on la lance", "choses agissent sans qu'on les lance"), "Que Windows ne sait pas attribuer, quelle que soit leur date.",
                r.Inconnus.Any(i => i.Niveau == Niveau.Alerte) ? Niveau.Alerte : Niveau.Information, Couper(r.Inconnus.Select(i => i.Titre).ToList()), "Sécurité › À reconnaître", "Les reconnaître"));

        var journal = r.Journal.Where(e => Veilleurs.Contains(e.Veilleur) && e.Gravite != Gravite.Information).OrderByDescending(e => e.Date).ToList();
        if (journal.Count > 0)
            traces.Add(new(Mots.Nombre(journal.Count, "changement vu par la supervision", "changements vus par la supervision"), "Ce que les veilleurs d'Hygie ont noté sur le démarrage, les services, les comptes et les protections.",
                journal.Any(e => e.Gravite == Gravite.Alerte) ? Niveau.Alerte : Niveau.Information, Couper(journal.Select(e => $"{e.Titre}, le {e.Date:dd/MM/yyyy à HH:mm}").ToList()), "Supervision › Événements", "Voir le journal"));

        return [.. traces.OrderByDescending(t => t.Niveau == Niveau.Alerte)];
    }

    private static List<string> Couper(List<string> lignes) => lignes.Count <= LignesMontrees ? lignes : [.. lignes.Take(LignesMontrees), $"et {Mots.Nombre(lignes.Count - LignesMontrees, "autre")}"];

    // --- Les gestes ---

    /// <param name="outils">Noms des logiciels de prise en main trouvés sur le PC.</param>
    public static IReadOnlyList<EtapeCession> Gestes(CasArnaque cas, IReadOnlyList<string> outils)
    {
        bool main = cas.HasFlag(CasArnaque.Main), secret = cas.HasFlag(CasArnaque.Secret), argent = cas.HasFlag(CasArnaque.Argent), fichier = cas.HasFlag(CasArnaque.Fichier), page = cas.HasFlag(CasArnaque.Page);
        var gestes = new List<EtapeCession>();
        if (cas == CasArnaque.Aucun)
            return gestes;
        if (argent)
            gestes.Add(new("banque", "Appeler ta banque, tout de suite", "Son numéro est au dos de ta carte. Dis ce qui s'est passé, fais opposition, et demande le rappel des virements partis : les premières heures comptent. "
                + "En France, le 0 892 705 705 prend les oppositions jour et nuit (appel payant). Confirme ensuite par écrit.", Niveau.Alerte));
        if (main || fichier)
            gestes.Add(new("couper", "Couper Internet", "Débranche le câble ou coupe le Wi-Fi : plus personne ne peut agir sur ce PC. Hygie marche sans Internet, tu peux continuer cette liste.", Niveau.Alerte, "ms-settings:network-airplanemode", "Mode avion"));
        if (page)
            gestes.Add(new("fermer", "Fermer la page", "Une page qui remplit l'écran, sonne ou affiche un numéro n'a rien trouvé sur ton PC : elle ne sait pas y regarder. Échap ou F11, puis Alt + F4. "
                + "Si elle résiste : Ctrl + Maj + Échap, choisis le navigateur, « Fin de tâche ». S'il propose ensuite de rouvrir les onglets, refuse."));
        if (main || argent || page)
            gestes.Add(new("repondre", "Ne plus répondre", "Raccroche, et ne rappelle pas le numéro affiché. Ni Microsoft ni ta banque n'appellent pour réparer un PC ou mettre ton argent à l'abri. "
                + "On te rappellera peut-être pour te rembourser : c'est la suite de la même arnaque."));
        if (page)
            gestes.Add(new("sites", "Regarder quels sites peuvent t'alerter", "Si des alertes reviennent en bas à droite de l'écran, un site a reçu ce droit un jour, d'un clic sur « Autoriser ». Retire-le-lui.", null, "Programmes › Notifications", "Voir les sites"));
        if (main)
            gestes.Add(outils.Count > 0
                ? new("outil", "Retirer la prise en main à distance", $"Trouvé sur ce PC : {string.Join(", ", outils)}. Désinstalle-le, ou jette son fichier s'il ne s'installe pas, sauf si tu l'avais mis toi-même pour quelqu'un de confiance.", Niveau.Alerte, "Programmes › Programmes", "Voir les programmes")
                : new("outil", "Retirer la prise en main à distance", "Hygie n'en trouve pas sur ce PC. Certaines s'ouvrent sans s'installer : redémarre, puis jette le fichier qu'on t'a fait télécharger."));
        if (main || fichier)
            gestes.Add(new("analyse", "Faire analyser le PC", "Dans Sécurité Windows, « Options d'analyse » : d'abord « Analyse complète », puis « Antivirus Microsoft Defender (analyse hors connexion) », qui redémarre le PC pour chercher ce qui se cache. "
                + "Avec un autre antivirus, lance son analyse complète.", null, "windowsdefender://threat", "Sécurité Windows"));
        if (main && !argent)
            gestes.Add(new("comptes", "Regarder tes comptes bancaires", "Depuis ton téléphone ou un autre PC. Si ta banque était ouverte pendant la prise en main, ou si un montant t'étonne, appelle-la aussitôt."));
        if (main || secret || fichier)
            gestes.Add(new("mots", "Changer tes mots de passe", "Depuis un autre appareil tant que l'analyse n'est pas finie. D'abord celui de ta messagerie, qui sert à changer tous les autres ; puis la banque ; puis ceux que tu as tapés ou que le navigateur gardait. "
                + "Allume partout la connexion en deux étapes."));
        if (main || secret)
            gestes.Add(new("sessions", "Fermer les sessions ouvertes", "Changer le mot de passe ne met pas toujours dehors celui qui est déjà entré. Dans la sécurité de chaque compte : déconnecte tous les appareils, puis vérifie le numéro et l'adresse de secours, et les règles de transfert du courrier."));
        if (cas != CasArnaque.Page)
        {
            gestes.Add(new("preuves", "Garder les preuves", "Numéros, adresses, messages, captures d'écran, relevés : ne jette rien. Note l'heure et ce qu'on t'a fait faire, tant que c'est frais."));
            gestes.Add(new("aide", "Te faire aider et porter plainte", "En France, 17cyber.gouv.fr est gratuit et ouvert jour et nuit : quelques questions, des conseils pour ton cas et, s'il le faut, un policier ou un gendarme. Ta plainte aidera aussi auprès de ta banque.", null, "https://17cyber.gouv.fr", "Ouvrir 17Cyber"));
        }
        if (main || fichier)
            gestes.Add(new("reinstaller", "S'il reste un doute, réinstaller Windows", "Aucun antivirus ne peut jurer qu'il ne reste rien. Copie d'abord tes fichiers, puis « Réinitialiser ce PC », « Supprimer tout ».", null, "ms-settings:recovery", "Ouvrir la page de Windows"));
        if (secret || main)
            gestes.Add(new("proches", "Prévenir tes proches", "On peut leur écrire en ton nom pour leur demander de l'argent ou un code. Cela arrive à des gens prudents : le dire leur évite d'y passer."));
        return gestes;
    }
}
