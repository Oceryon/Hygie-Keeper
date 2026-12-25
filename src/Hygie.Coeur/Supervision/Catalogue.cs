using System.Net.NetworkInformation;
using Hygie.Coeur.Suggestions;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Supervision;

/// <summary>
/// Tout ce qu'Hygie sait surveiller. Jamais, et ce n'est pas un oubli : le clavier, le presse-papiers, l'image de
/// l'écran, le titre des fenêtres, les sites visités, le contenu des fichiers. Rien ne sort du PC.
/// </summary>
public static partial class CatalogueSupervision
{
    public const string Ressources = "Ressources du PC", Changements = "Ce qui change", Securite = "Sécurité et vie privée",
        Pannes = "Pannes et matériel", Fichiers = "Fichiers et habitudes";

    private static readonly TimeSpan Rapide = TimeSpan.FromSeconds(15), DemiMinute = TimeSpan.FromSeconds(30), Minute = TimeSpan.FromMinutes(1),
        Courant = TimeSpan.FromMinutes(5), Lent = TimeSpan.FromMinutes(15), Horaire = TimeSpan.FromHours(1);

    public static IReadOnlyList<Veilleur> Tous { get; } = [.. DesRessources(), .. DesChangements(), .. DeLaSecurite(), .. DesPannes(), .. DesFichiers()];

    private static Veilleur Etat(string id, string groupe, string nom, string description, TimeSpan periode, Func<IReadOnlyDictionary<string, string>> lire, Func<Changement, Vu?> decrire, Func<string, string, bool>? memeValeur = null,
        Func<Changement, IReadOnlyDictionary<string, string>, IReadOnlyDictionary<string, string>, Changement?>? rapprocher = null, bool seSouvenir = false) =>
        new(id, groupe, nom, description, periode, c => new SondeEtat(c, lire, x => EstHygie(x) ? null : decrire(x), memeValeur: memeValeur, rapprocher: rapprocher, seSouvenir: seSouvenir));

    private static IEnumerable<Veilleur> DesRessources() =>
    [
        new("processeur", Ressources, "Programme qui accapare le processeur",
            "Un programme qui n'est pas devant toi et qui dépasse cette part du processeur pendant dix minutes.", DemiMinute, c =>
            {
                var charge = new ChargeProcesseur();
                return new SondeDepassement(c, TimeSpan.FromMinutes(10), () => HorsPremierPlan(c, charge.Lire(c.Mesures.Processus(), c.Mesures.Instant)),
                    (nom, part) => new(Gravite.Attention, $"{Nom(c, nom)} occupe {part:N0} % du processeur en arrière-plan", "En moyenne sur dix minutes.", Chemin(c, nom)));
            }) { NotifieDOrigine = true, SeuilDOrigine = 25, Seuils = [10, 25, 50, 75], Unite = "%" },
        new("graphique", Ressources, "Programme qui accapare la carte graphique",
            "Même règle pour la carte graphique : rendu oublié, ou minage de cryptomonnaie à ton insu.", DemiMinute,
            c => new SondeDepassement(c, TimeSpan.FromMinutes(10), () => HorsPremierPlan(c, ParNom(c, c.Mesures.Graphique())),
                (nom, part) => new(Gravite.Attention, $"{Nom(c, nom)} occupe {part:N0} % de la carte graphique en arrière-plan", "En moyenne sur dix minutes.", Chemin(c, nom))))
            { NotifieDOrigine = true, SeuilDOrigine = 30, Seuils = [20, 30, 50, 75], Unite = "%" },
        new("memoire", Ressources, "Mémoire presque pleine",
            "La mémoire occupée dépasse cette part pendant deux minutes ; les trois plus gros programmes sont nommés.", DemiMinute,
            c => new SondeDepassement(c, TimeSpan.FromMinutes(2), () => new Dictionary<string, double> { ["mémoire"] = Moniteur.MemoirePart() },
                (_, part) => new(Gravite.Attention, $"Mémoire occupée à {part:N0} %", $"Les plus gros : {PlusGros(c)}.")))
            { NotifieDOrigine = true, SeuilDOrigine = 90, Seuils = [80, 90, 95], Unite = "%" },
        new("fuite", Ressources, "Programme dont la mémoire ne redescend jamais",
            "Quatre heures de hausse sans un seul recul, et au moins cette quantité de plus : une fuite de mémoire.", Courant,
            c => new SondeFuite(c, c.Mesures.Processus)) { NotifieDOrigine = true, SeuilDOrigine = 1000, Seuils = [500, 1000, 2000, 4000], Unite = "Mo" },
        new("ecritures", Ressources, "Programme qui écrit sans arrêt",
            "Plus de cette quantité écrite en une heure par un même programme, sur disque ou ailleurs : de quoi user un SSD.", Minute,
            c => new SondeQuota(c, () => c.Mesures.Processus().ToDictionary(p => (p.Nom, $"{p.Id}-{p.Creation}"), p => p.Ecrit),
                (nom, octets) => new(Gravite.Attention, $"{Nom(c, nom)} a écrit {FormatTaille.Texte(octets)} en une heure", "", Chemin(c, nom))))
            { SeuilDOrigine = 50, Seuils = [10, 25, 50, 100, 200], Unite = "Go" },
        new(Veilleur.Place, Ressources, "Disque presque plein", "Moins de cette part de libre sur un disque du PC. Rappelé une fois par jour.", Lent,
            c => new SondeDisquePlein(c)) { NotifieDOrigine = true, SeuilDOrigine = 10, Seuils = [5, 10, 15, 20], Unite = "%", Page = "Espace disque" },
        new("chute", Ressources, "Disque qui se remplit d'un coup", "Cette quantité perdue en moins d'une heure.", Courant,
            c => new SondeChuteDePlace(c)) { NotifieDOrigine = true, SeuilDOrigine = 50, Seuils = [10, 20, 50, 100], Unite = "Go", Page = "Espace disque" },
        new("gonflement", Ressources, "Dossier qui gonfle", "Un dossier du disque système a pris cette quantité en une semaine : cache qui déborde, journal oublié, sauvegarde cachée. Hygie les pèse une fois par jour.", Horaire,
            c => new SondeGonflement(c, jeton => RelevesEspace.Relever(DateTime.Now, jeton), () => RelevesEspace.Lire().Select(r => (DateTime?)r.Date).Max()))
            { SeuilDOrigine = 10, Seuils = [5, 10, 20, 50], Unite = "Go", Page = "Espace disque" },
        new("envoi", Ressources, "Envoi massif vers le réseau",
            "Plus de cette quantité envoyée en une heure, tous programmes confondus : Windows ne dit pas lequel sans droits d'administrateur.", Minute,
            c => new SondeQuota(c, () => NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                    .ToDictionary(n => (n.Name, n.Id), n => n.GetIPStatistics().BytesSent),
                (carte, octets) => new(Gravite.Attention, $"{FormatTaille.Texte(octets)} envoyés en une heure", $"Par la connexion « {carte} ». Sauvegarde, partage, ou fuite de données.")))
            { SeuilDOrigine = 10, Seuils = [1, 5, 10, 25, 50], Unite = "Go" },
    ];

    private static IEnumerable<Veilleur> DesChangements() =>
    [
        Etat("demarrage", Changements, "Démarrage", "Un programme s'ajoute, se retire ou change dans la liste de ce qui se lance avec Windows.",
            Courant, Releves.Demarrage, Demarrage, Releves.AVersionPres) with { NotifieDOrigine = true, Page = "Démarrage" },
        Etat("taches", Changements, "Tâches planifiées", "Une tâche apparaît, disparaît ou change de programme dans le Planificateur de Windows. Celles de Windows lui-même sont laissées de côté.",
            Lent, Releves.Taches, Tache, Releves.AVersionPres, seSouvenir: true) with { Page = "Démarrage" },
        Etat("services", Changements, "Services et pilotes", "Un service ou un pilote s'installe, disparaît ou change de fichier : le code le plus profond du système.",
            Lent, Releves.Services, c =>
            {
                var genre = Releves.Parties(c.Nature == NatureChangement.Disparu ? c.Avant : c.Apres)[0];
                var fichier = c.Apres.Length == 0 ? "" : Releves.Parties(c.Apres)[^1];
                return c.Nature switch
                {
                    NatureChangement.Apparu => new(Gravite.Attention, $"Nouveau {genre} : {c.Cle}", Signe(Hygie.Coeur.Demarrage.LigneCommande.DeService(fichier, genre == "pilote"))),
                    NatureChangement.Disparu => new(Gravite.Information, $"{Majuscule(genre)} retiré : {c.Cle}"),
                    NatureChangement.Revenu => new(Gravite.Information, $"{Majuscule(genre)} de retour : {c.Cle}", fichier),
                    _ => new(Gravite.Information, $"{Majuscule(genre)} modifié : {c.Cle}", fichier),
                };
            }, Releves.AVersionPres, RemplacerPilote, seSouvenir: true),
        new("programmes", Changements, "Programmes installés", "Installations, désinstallations et mises à jour. Celles du Microsoft Store se suivent dans « Mises à jour de Windows ».",
            Courant, contexte => new SondeEtat(contexte, Releves.Programmes, c => c.Nature switch
            {
                // Hygie a changé de nom : ni l'ancien ni le nouveau n'apprennent quoi que ce soit.
                NatureChangement.Apparu when c.Cle == Produit.Nom && c.Apres == Produit.Version => null,
                NatureChangement.Disparu when Produit.AnciensNoms.Contains(c.Cle) => null,
                NatureChangement.Apparu => new(Gravite.Attention, $"Installé : {c.Cle}", c.Apres.Length == 0 ? "" : $"Version {c.Apres}."),
                NatureChangement.Disparu when c.Apres.Length > 0 => new(Gravite.Information, $"Ancienne version retirée : {c.Cle}", $"La version {c.Apres} est en place."),
                NatureChangement.Disparu => new(Gravite.Information, $"Désinstallé : {c.Cle}"),
                _ => new(Gravite.Information, $"Mis à jour : {c.Cle}", Passage(c)),
            }, rapprocher: new Versions().Rapprocher)) { Page = "Programmes" },
        Etat("extensions", Changements, "Extensions de navigateur", "Une extension peut lire tout ce que tu fais dans le navigateur : une inconnue mérite un regard. Chrome, Edge, Brave, Vivaldi, Thorium, Opera et Firefox.",
            Lent, Releves.Extensions, c => c.Nature switch
            {
                NatureChangement.Apparu => new(Gravite.Attention, $"Nouvelle extension dans {Releves.Parties(c.Cle)[0]} : {c.Apres}"),
                NatureChangement.Disparu => new(Gravite.Information, $"Extension retirée de {Releves.Parties(c.Cle)[0]} : {c.Avant}"),
                _ => new(Gravite.Attention, $"Extension renommée dans {Releves.Parties(c.Cle)[0]} : {c.Apres}", $"S'appelait {c.Avant}. Une extension revendue change souvent de nom."),
            }) with { NotifieDOrigine = true },
        Etat("defaut", Changements, "Applications par défaut", "Ce qui ouvre tes liens, ton courrier, tes PDF, tes images et tes vidéos.",
            Courant, Releves.Associations, c => new(Gravite.Attention, $"{c.Cle} : application par défaut changée", Passage(c))) with { NotifieDOrigine = true },
        Etat("reseau", Changements, "Réglages du réseau", "Fichier hosts, proxy et serveurs DNS : par là, on détourne une connexion sans que rien ne se voie.",
            Courant, Releves.Reseau, DecrireReseau, seSouvenir: true) with { NotifieDOrigine = true },
        Etat("accroches", Changements, "Accroches profondes de Windows", "Dossiers du PATH, ouverture de session, lancements détournés, modules d'authentification : les cachettes classiques des logiciels malveillants.",
            Lent, Releves.Accroches, c => c.Cle.StartsWith("PATH", StringComparison.Ordinal)
                ? new(Gravite.Information, $"{(c.Nature == NatureChangement.Disparu ? "Retiré du" : "Ajouté au")} {c.Cle}")
                : new(Gravite.Alerte, $"{c.Cle} : modifié", Passage(c))) with { NotifieDOrigine = true },
        Etat("reglages", Changements, "Réglages de Windows défaits", "Un réglage que tu avais appliqué dans la page Optimisation n'est plus en place, souvent après une mise à jour.",
            Lent, Releves.ReglagesAppliques, c => c is { Nature: NatureChangement.Modifie, Apres: "défait" }
                ? new(Gravite.Attention, $"Réglage défait : {c.Cle}", "À réappliquer dans la page Optimisation si ce n'est pas toi.") : null) with { NotifieDOrigine = true, Page = "Optimisation" },
        Etat("versions", Changements, "Windows, BIOS et pilotes", "Nouvelle version de Windows, du BIOS, ou d'un pilote graphique, réseau ou audio : la première chose à regarder quand un problème commence.",
            Lent, Releves.Versions, c => c.Nature switch
            {
                NatureChangement.Apparu => new(Gravite.Information, $"{c.Cle} : {c.Apres}"),
                NatureChangement.Disparu => new(Gravite.Information, $"{c.Cle} : retiré"),
                _ => new(Gravite.Information, $"{c.Cle} : nouvelle version", Passage(c)),
            }),
        Etat("alimentation", Changements, "Mode d'alimentation", "Un jeu ou un utilitaire de fabricant bascule parfois ce mode sans le remettre.",
            Courant, Releves.ModeAlimentation, c => new(Gravite.Information, $"Mode d'alimentation : {c.Apres}", $"Avant : {c.Avant}.")) with { Page = "Optimisation" },
        Etat("redemarrage", Changements, "Redémarrage attendu", "Windows a posé des mises à jour qui ne s'appliqueront qu'au prochain redémarrage.",
            Lent, Releves.Redemarrage, c => c.Apres == "attendu" ? new(Gravite.Attention, "Windows attend un redémarrage", "« Redémarrer » dans le menu Démarrer, pas « Arrêter ».") : null),
    ];

    private static IEnumerable<Veilleur> DeLaSecurite() =>
    [
        new("protections", Securite, "Protections coupées", "Antivirus, pare-feu, contrôle de compte, SmartScreen et démarrage sécurisé. Ce qui est déjà coupé est dit une fois.", Courant,
            c => new SondeEtat(c, Releves.Securite,
                x => x.Nature == NatureChangement.Disparu ? null
                    : x.Apres == Releves.Actif ? new(Gravite.Information, $"{x.Cle} : de nouveau actif")
                    : new(Gravite.Alerte, $"{x.Cle} : coupé", "Si ce n'est pas toi, rallume-le dans Sécurité Windows."),
                auDepart: (cle, valeur) => valeur == Releves.Coupe ? new(Gravite.Attention, $"{cle} : coupé", "C'était déjà ainsi quand la supervision a commencé.") : null))
            { NotifieDOrigine = true, Page = "Sécurité › Protections" },
        new("defender", Securite, "Menaces vues par l'antivirus", "Ce que Microsoft Defender détecte ou bloque, ce qu'il en fait, et les exclusions qu'on lui ajoute. Sans effet à côté d'un autre antivirus, qui prévient lui-même.", Minute,
            c => new SondeJournal(c, "Microsoft-Windows-Windows Defender/Operational",
                SondeJournal.Filtre(("Microsoft-Windows-Windows Defender", [.. Hygie.Coeur.Securite.AttaquesBloquees.NumerosDefender, 5001, 5007, 5010, 5012])), Defender)) { NotifieDOrigine = true, Page = "Sécurité › Attaques" },
        new("exploitation", Securite, "Failles qu'on essaie d'utiliser", "Windows a arrêté une technique d'exploitation dans un programme, ou refusé un pilote dangereux. Rare : à prendre au sérieux.", Minute,
            c => new SondesReunies(
                new SondeJournal(c, Hygie.Coeur.Securite.AttaquesBloquees.Exploitation, Hygie.Coeur.Securite.AttaquesBloquees.FiltreExploitation, Hygie.Coeur.Securite.AttaquesBloquees.Decrire),
                new SondeJournal(c.Annexe, Hygie.Coeur.Securite.AttaquesBloquees.Pilotes, Hygie.Coeur.Securite.AttaquesBloquees.FiltrePilotes, Hygie.Coeur.Securite.AttaquesBloquees.Decrire)))
            { NotifieDOrigine = true, Page = "Sécurité › Attaques" },
        Etat("failles", Securite, "Failles de tes logiciels", "Une faille connue vient toucher un logiciel installé ici, ou des attaquants se mettent à s'en servir. Demande la base de failles de la page Sécurité, prise une première fois.",
            Horaire, Releves.Failles, Faille, rapprocher: (c, avant, _) => avant.ContainsKey(Releves.BasePresente) ? c : null) with { NotifieDOrigine = true, Page = "Sécurité" },
        new("capteurs", Securite, "Caméra, micro, position, écran", "Quelle application s'en sert, quand et combien de temps. La première fois d'une application est soulignée ; les suivantes font une ligne du journal.", DemiMinute,
            c => new SondeEtat(c, Releves.UsagesDesCapteurs, Capteur)) { NotifieDOrigine = true, Page = "Qui regarde, qui écoute" },
        new("ecoute", Securite, "Programme ouvert au réseau", "Un programme qui n'attendait personne se met à accepter des connexions venues d'ailleurs. Les trois premiers jours servent à connaître les habitués.", Courant,
            c => new SondeNouveaute(c, () => Connexions(c, x => x.Ecoute && !System.Net.IPAddress.IsLoopback(x.Locale.Address), (nom, liens) =>
                new(Gravite.Information, $"{Nom(c, nom)} accepte des connexions du réseau",
                    $"Port {string.Join(", ", liens.Select(x => x.Locale.Port).Distinct().Order().Take(5))}. Le pare-feu peut encore les arrêter.", Chemin(c, nom))))),
        new("connexions", Securite, "Premier accès à Internet d'un programme", "Un programme se connecte à Internet pour la première fois. Son nom, jamais ce qu'il échange. Les trois premiers jours servent à connaître les habitués.", DemiMinute,
            c => new SondeNouveaute(c, () => Connexions(c, x => !x.Ecoute && TableConnexions.SurInternet(x.Distante.Address), (nom, liens) =>
                new(Gravite.Information, $"Premier accès à Internet de {Nom(c, nom)}", $"Vers {liens.First().Distante}.", Chemin(c, nom))))),
        new("lancements", Securite, "Programme jamais vu", "Un programme se lance pour la première fois ; souligné s'il part d'un dossier temporaire ou de Téléchargements. Les trois premiers jours servent à connaître les habitués. Fermé en moins de trente secondes, il peut passer inaperçu.", DemiMinute,
            c =>
            {
                var lancements = new Lancements();
                return new SondeNouveaute(c, () => lancements.Lire(c.Mesures.Processus()), Lancements.Reunir);
            }),
        new("rafale", Securite, "Fichiers modifiés en masse", "Plus de ce nombre de fichiers personnels modifiés, renommés ou supprimés en une minute : un rançongiciel agit ainsi. Bureau, Documents, Images, Musique et Vidéos.", TimeSpan.FromSeconds(10),
            c => new SondeRafale(c, DossiersPersonnels())) { NotifieDOrigine = true, SeuilDOrigine = 500, Seuils = [200, 500, 1000, 3000], Unite = "fichiers" },
        Etat("racines", Securite, "Autorités de confiance", "Un certificat racine de plus permet de lire les connexions chiffrées. Ceux que Windows ajoute de lui-même sont ignorés.",
            Lent, Releves.Racines, c => c.Nature == NatureChangement.Disparu
                ? new(Gravite.Information, $"Autorité de confiance retirée : {c.Avant}")
                : new(Gravite.Alerte, $"Nouvelle autorité de confiance : {c.Apres}", $"Empreinte {c.Cle}. Un antivirus ou un outil de développement en ajoute parfois une ; sinon, à retirer.")) with { NotifieDOrigine = true },
        Etat("comptes", Securite, "Comptes, administrateurs et partages", "Un compte apparaît ou change d'état, un compte devient administrateur, un dossier est partagé sur le réseau.",
            Lent, Releves.Comptes, c => c.Nature switch
            {
                NatureChangement.Apparu => new(Gravite.Alerte, $"Nouveau : {c.Cle}", c.Apres),
                NatureChangement.Disparu => new(Gravite.Information, $"Retiré : {c.Cle}"),
                _ => new(Gravite.Alerte, $"{c.Cle} : {c.Apres}", $"Avant : {Ou(c.Avant)}."),
            }) with { NotifieDOrigine = true },
        Etat("verrouillage", Securite, "Verrouillage du PC", "À quelle heure la session s'est verrouillée et rouverte : de quoi voir si quelqu'un d'autre s'en est servi.",
            Rapide, Releves.Session, c => new(Gravite.Information, $"Session {c.Apres}")),
        new("distance", Securite, "Ouverture à distance", "Une session ouverte sur ce PC depuis une autre machine, par le Bureau à distance.", Minute,
            c => new SondeJournal(c, "Microsoft-Windows-TerminalServices-LocalSessionManager/Operational",
                SondeJournal.Filtre(("Microsoft-Windows-TerminalServices-LocalSessionManager", [21, 25])), OuvertureADistance)) { NotifieDOrigine = true },
        new("echecs", Securite, "Mots de passe refusés", "Tentatives d'ouverture de session ratées sur ce PC.", Minute,
            c => new SondeJournal(c, "Security", SondeJournal.Filtre(("Microsoft-Windows-Security-Auditing", [4625])),
                e => Refus(SondeJournal.Propriete(e, 5), SondeJournal.Propriete(e, 9), SondeJournal.Propriete(e, 10), SondeJournal.Propriete(e, 19),
                    SondeJournal.Propriete(e, 18), VientDOuvrir(SondeJournal.Propriete(e, 17), e.TimeCreated ?? DateTime.Now))))
            { NotifieDOrigine = true, NecessiteAdmin = true },
        new("effacement", Securite, "Journaux de Windows effacés", "Effacer un journal sert à faire de la place, ou à cacher ce qu'il disait.", Courant,
            c => new SondeJournal(c, "System", SondeJournal.Filtre(("Microsoft-Windows-Eventlog", [104])),
                e => new(Gravite.Attention, "Un journal de Windows a été effacé", SondeJournal.Message(e)))),
    ];

    private static IEnumerable<Veilleur> DesPannes() =>
    [
        new("plantages", Pannes, "Programmes qui plantent", "Fermetures brutales et programmes qui ne répondent plus, tels que Windows les enregistre.", Minute,
            c => new SondeJournal(c, "Application", SondeJournal.Filtre(("Application Error", [1000]), ("Application Hang", [1002])), Plantage)),
        new("erreurs", Pannes, "Erreurs graves de Windows", "Écran bleu, coupure brutale, erreur de disque, de mémoire, de processeur ou de carte graphique.", Minute,
            c => new SondeJournal(c, "System", SondeJournal.Filtre(("Microsoft-Windows-Kernel-Power", [41]), ("Microsoft-Windows-WER-SystemErrorReporting", [1001]),
                ("disk", [7, 11, 51, 153]), ("Microsoft-Windows-Ntfs", [55]), ("Ntfs", [55]), ("Microsoft-Windows-WHEA-Logger", [1, 17, 18, 19, 47]),
                ("Display", [4101]), ("Service Control Manager", [7031, 7034])), ErreurGrave)) { NotifieDOrigine = true },
        new("misesajour", Pannes, "Mises à jour de Windows", "Réussites et échecs. Les signatures quotidiennes de l'antivirus ne sont pas notées.", Courant,
            c => new SondeJournal(c, "System", SondeJournal.Filtre(("Microsoft-Windows-WindowsUpdateClient", [19, 20])), MiseAJour)) { NotifieDOrigine = true },
        Etat("sante", Pannes, "Santé des disques", "Ce que chaque disque dit de lui-même. Un disque qui se dégrade se sauvegarde tout de suite.",
            Horaire, Releves.Sante, c => c.Nature == NatureChangement.Disparu ? new(Gravite.Information, $"Disque absent : {c.Cle}")
                : c.Apres is "Avertissement" or "Défaillant" ? new(Gravite.Alerte, $"Santé de {c.Cle} : {c.Apres}", "Sauvegarde ce qui compte avant toute autre chose.")
                : new(Gravite.Information, $"Disque {c.Cle} : {c.Apres}")) with { NotifieDOrigine = true },
        new("temperature", Pannes, "Température des disques", "Un disque dépasse cette température, ou approche de la limite qu'il annonce. Certains ne la donnent qu'à Hygie administrateur.", Courant,
            c => new SondeTemperature(c, Releves.Temperatures))
            { NotifieDOrigine = true, SeuilDOrigine = 65, Seuils = [50, 55, 60, 65, 70], Unite = "°C" },
        new("appareils", Pannes, "Appareils branchés", "USB et écrans branchés, Bluetooth associé. Un appareil jamais vu se distingue des habitués.", Rapide,
            c => new SondeAppareils(c, Releves.Appareils)),
        new("internet", Pannes, "Coupures d'Internet", "Chaque coupure, sa durée, la connexion qui prend le relais, et sa cause quand l'équipement sait la dire. Une alerte à partir de ce nombre en une heure, puis un bilan. Pendant la panne, Hygie demande à ta box, et à elle seule, si elle répond : rien ne sort de la maison.", Rapide, c =>
            {
                var journal = new JournalConnexions(Releves.Connecte);
                return new SondeCoupures(c, journal.Depuis, JournalConnexions.Actifs,
                    // Seule une antenne déjà reconnue est interrogée : ailleurs, la question n'aurait pas de sens.
                    (debut, fin) => c.Mesures.Antenne.Vue is null ? "" : SondeCoupures.CauseParmi(c.Mesures.Antenne.Coupures(), debut, fin), journal.Compter, Produit.DonneesDEssai ? null : HistoriqueConnexion.Noter, new VigieBox());
            }) { NotifieDOrigine = true, SeuilDOrigine = 3, Seuils = [2, 3, 5, 10], Unite = "coupures" },
        new("antenne", Pannes, "Antenne Starlink déplacée", "L'antenne ne vise plus où elle visait, de plus de cet angle : coup de vent, choc, fixation qui lâche. Hygie lui demande son état sur le réseau local, sans rien régler ni demander où elle se trouve.", Minute,
            c => new SondeAntenne(c, c.Mesures.Antenne.Lire, c.Mesures.Antenne.Oublier)) { NotifieDOrigine = true, SeuilDOrigine = 5, Seuils = [3, 5, 10, 20], Unite = "°", Utile = () => AntenneStarlink.EstConnue },
        new("marche", Pannes, "Marche, arrêt et veille", "À quelle heure le PC s'est allumé, éteint, endormi et réveillé.", Minute,
            c => new SondeJournal(c, "System", SondeJournal.Filtre(("Microsoft-Windows-Kernel-General", [12, 13]), ("Microsoft-Windows-Kernel-Power", [42]), ("Microsoft-Windows-Power-Troubleshooter", [1])),
                e => new(Gravite.Information, e.Id switch { 12 => "PC allumé", 13 => "PC éteint", 42 => "PC mis en veille", _ => "PC sorti de veille" }))),
    ];

    private static IEnumerable<Veilleur> DesFichiers() =>
    [
        new("telechargements", Fichiers, "Téléchargements", "Ce qui arrive dans le dossier Téléchargements ; un programme est souligné.", TimeSpan.FromSeconds(10),
            _ => new SondeTelechargements(Suggestions.Examen.DossierTelechargements)),
        new(Veilleur.Dossiers, Fichiers, "Dossiers de ton choix", "Tout fichier créé, modifié, renommé ou supprimé dans les dossiers que tu ajoutes ici.", TimeSpan.FromSeconds(10),
            c => new SondeDossiersChoisis(c)),
        new("usage", Fichiers, "Temps passé par programme", "Un bilan par jour, par nom de programme, sans titre de fenêtre. Compté tant que la souris ou le clavier servent : un film ne compte pas. Éteint tant que tu ne le demandes pas.", DemiMinute,
            c => new SondeUsage(c, DemiMinute, () => MesuresCommunes.SansGeste() < TimeSpan.FromMinutes(5) && NomDe(c, MesuresCommunes.PremierPlan()) is { Length: > 0 } nom ? Identite(c, nom).Description : null))
            { ActifDOrigine = false },
    ];
}
