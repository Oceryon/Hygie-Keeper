using System.IO;
using Hygie.App.VuesModeles;
using Hygie.Coeur.Espace;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Pilotes;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Demarrage;
using Hygie.Coeur.Securite;
using Hygie.Coeur.Suggestions;
using Hygie.Coeur.Supervision;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;

namespace Hygie.App;

/// <summary>
/// Un PC inventé, pour les images de la documentation : aucune ne doit montrer les programmes, les fichiers ou
/// les disques de quelqu'un. Sert seulement avec <c>--captures … --demo</c>, et refuse de toucher aux vraies données.
/// </summary>
internal static class Demonstration
{
    /// <summary>« --arret » et « --otage » montrent une sauvegarde qui attend une réponse.</summary>
    private static bool Otage => Environment.GetCommandLineArgs().Contains("--otage");

    public const string Argument = "--demo";

    private const long Mo = 1L << 20, Go = 1L << 30;

    /// <summary>Vrai tant que ces images se font : aucune page ne doit alors lire la vraie connexion ni les vrais dossiers.</summary>
    public static bool Active { get; } = Environment.GetCommandLineArgs().Contains(Argument);

    private const string VolumeExterne = @"\\?\Volume{0d3c6a52-demo-0000-0000-000000000002}\";

    public static IReadOnlyList<Hygie.Coeur.Sauvegarde.Lecteur> Lecteurs() =>
    [
        new(@"C:\", "", @"\\?\Volume{0d3c6a52-demo-0000-0000-000000000001}\", 212 * Go, 931 * Go, false, 0),
        new(@"E:\", "Sauvegarde", VolumeExterne, 1310 * Go, 1863 * Go, true, 1),
    ];

    public static IReadOnlyList<Hygie.Coeur.Reseau.MesureWiFi> PiecesWiFi()
    {
        Hygie.Coeur.Reseau.MesureWiFi Une(string piece, int minutes, int force, string bande, int canal, int debit, int voisins) => new(Langue.T(piece), DateTime.Today.AddHours(18).AddMinutes(minutes), "Maison", force, bande, canal, debit, voisins, 0);
        return
        [
            Une("Salon", 2, -43, "5 GHz", 44, 1200, 0), Une("Cuisine", 4, -56, "5 GHz", 44, 866, 1), Une("Couloir", 6, -65, "5 GHz", 44, 400, 1),
            Une("Grenier", 9, -58, "2,4 GHz", 6, 144, 4), Une("Chambre", 12, -79, "5 GHz", 44, 54, 2),
        ];
    }

    public static IReadOnlyList<Hygie.Coeur.Reseau.ResultatDebit> Debits()
    {
        var jour = DateTime.Today;
        (int Jours, int Heure, double D, double M, double L)[] tests = [(9, 21, 212, 24, 38), (6, 13, 268, 31, 31), (4, 20, 147, 19, 44), (2, 9, 281, 33, 29), (0, 8, 254, 28, 33)];
        return tests.Select(t => new Hygie.Coeur.Reseau.ResultatDebit(jour.AddDays(-t.Jours).AddHours(t.Heure).AddMinutes(12), t.D, t.M, t.L, 6, t.L + 22, "CDG", "câble", 380 * Mo)).ToList();
    }

    public static IReadOnlyList<Hygie.Coeur.Reseau.Consommation> Consommations(int jours) =>
    [
        new("Steam", @"C:\Program Files (x86)\Steam\steam.exe", 41 * Go * jours / 30, 2 * Go * jours / 30),
        new(Hygie.Coeur.Reseau.ConsommationReseau.NomWindows, "", 9 * Go * jours / 30, 300 * Mo * jours / 30),
        new("Microsoft Edge", @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", 6 * Go * jours / 30, 800 * Mo * jours / 30),
        new("Microsoft OneDrive", @"C:\Users\moi\AppData\Local\Microsoft\OneDrive\OneDrive.exe", 2 * Go * jours / 30, 3 * Go * jours / 30),
        new("Discord", @"C:\Users\moi\AppData\Local\Discord\app\Discord.exe", 2 * Go * jours / 30, 400 * Mo * jours / 30),
        new("Spotify", "SpotifyAB.SpotifyMusic_zpdnekdrzrea0", 1 * Go * jours / 30, 40 * Mo * jours / 30),
    ];

    public static Hygie.Coeur.Reseau.EtatDistribution Distribution() => new(3, false, 4 * Go + 300 * Mo, 0, 2 * Go);

    public static Hygie.Coeur.Surveillance.EtatAntenne Antenne() => new(new(12, 64), null, true, false, [], 0.02, 31, 0.001);

    public static List<string> DossiersPersonnels() => [@"C:\Users\moi\Documents", @"C:\Users\moi\Pictures", @"C:\Users\moi\Videos", @"C:\Users\moi\Desktop"];

    public static (IReadOnlyList<Hygie.Coeur.Sauvegarde.DisqueChiffre>, Hygie.Coeur.Sauvegarde.CleNotee) Cles()
    {
        const string Portable = "7C10B2E4-3F6A-4D18-9E55-0A1B2C3D4E5F";
        return ([new("C:", "c", Hygie.Coeur.Sauvegarde.EtatChiffrement.Protege, ["4F2A91C7-0D3B-4E6F-8A11-22B3C4D5E6F7"], true),
            new("E:", "e", Hygie.Coeur.Sauvegarde.EtatChiffrement.Protege, [Portable], false)], new() { Identifiant = Portable, Date = DateTime.Today.AddDays(-40) });
    }

    public static IReadOnlyList<VuesModeles.FichierAPreparerVM> APreparer(VuesModeles.PreparationVM page)
    {
        var photo = new VuesModeles.FichierAPreparerVM(@"C:\Exemple\IMG_2041.heic", (long)(3.1 * Mo), page);
        photo.Dire($"IMG_2041.jpg, {FormatTaille.Texte((long)(4.4 * Mo))}");
        return [photo, new(@"C:\Exemple\" + Langue.T("Bail page 1.jpg"), (long)(5.2 * Mo), page), new(@"C:\Exemple\" + Langue.T("Bail page 2.jpg"), (long)(4.9 * Mo), page), new(@"C:\Exemple\" + Langue.T("État des lieux.pdf"), (long)(1.8 * Mo), page)];
    }

    public static Hygie.Coeur.Sauvegarde.EtatDuPc PourLaFiche()
    {
        var (disques, notee) = Cles();
        return new("SALON", "Dell XPS 8960", ("Dell", "https://www.dell.com/support/home"), Hygie.Coeur.Sauvegarde.EtatReparation.EnPlace, DateTime.Today.AddDays(-95), disques,
            new Dictionary<string, Hygie.Coeur.Sauvegarde.CleNotee> { ["c"] = new() { Identifiant = disques[0].Cles[0], Date = notee.Date } },
            [new() { Volume = "e", Description = "le disque E: Sauvegarde", Derniere = DateTime.Today.AddDays(-1) }]);
    }

    public static IReadOnlyList<Hygie.Coeur.Sauvegarde.FichierEnLigne> EnLigne()
    {
        IEnumerable<Hygie.Coeur.Sauvegarde.FichierEnLigne> Serie(string groupe, string nom, int nombre, double taille) =>
            Enumerable.Range(1, nombre).Select(i => new Hygie.Coeur.Sauvegarde.FichierEnLigne($@"C:\Users\moi\{nom} {i:000}", (long)(taille * Mo * (0.7 + i % 7 / 10.0)), groupe));
        return [.. Serie("Images › Été", "plage", 412, 6.1), .. Serie("Documents › Impôts", "avis", 38, 0.4), .. Serie("Vidéos", "anniversaire", 6, 480), .. Serie("Documents", "lettre", 17, 0.1)];
    }

    public static Hygie.Coeur.Telephone.Appareil Telephone { get; } = new("Téléphone de Claire", "");

    public static IReadOnlyList<(string Mois, IReadOnlyList<Hygie.Coeur.Telephone.PhotoAPrendre> Photos)> PhotosDuTelephone() =>
        [.. new[] { (0, 64), (1, 118), (2, 37) }.Select(m => (DateTime.Today.AddMonths(-m.Item1).ToString("yyyy-MM"),
            (IReadOnlyList<Hygie.Coeur.Telephone.PhotoAPrendre>)Enumerable.Range(1, m.Item2).Select(i => Hygie.Coeur.Telephone.PhotoAPrendre.Exemple($"IMG_{i:0000}.HEIC", (long)(3.4 * Mo), DateTime.Today.AddMonths(-m.Item1))).ToList()))];

    public static Hygie.Coeur.Entretien.EtatVersion VersionWindows()
    {
        Hygie.Coeur.Entretien.EcartWindows E(Hygie.Coeur.Entretien.GenreEcart genre, string nom, string detail, string reglage = "") => new(genre, nom, detail, reglage);
        var reglages = CatalogueReglages.Tous.Where(r => r.Id is "pub-conseils" or "pub-parametres").Select(r => E(Hygie.Coeur.Entretien.GenreEcart.Reglage, r.Nom, "En place avant, plus maintenant.", r.Id));
        return new(new("Windows 11", "25H2", "26200.7462", new(2027, 10, 12)), new("26H2", [], false), 214L << 30, DateTime.Now.AddHours(-20), false, true, false, false, [])
        {
            Precedente = "24H2", NoteLe = DateTime.Today.AddDays(-6), Retour = DateTime.Today.AddDays(7).AddHours(21.5),
            Ecarts = [E(Hygie.Coeur.Entretien.GenreEcart.Protection, "Restauration du système", "En ordre avant, à revoir maintenant."), .. reglages, E(Hygie.Coeur.Entretien.GenreEcart.Ajoute, "Installé : Copilot", "")],
        };
    }

    public static Hygie.Coeur.Sauvegarde.Enquete FichiersPerdus() => Hygie.Coeur.Sauvegarde.FichierPerdu.Reunir(
    [
        new(Hygie.Coeur.Sauvegarde.LieuPerdu.SurLePc, "budget vacances.xlsx", @"C:\Users\moi\Pictures\Été\budget vacances.xlsx", @"C:\Users\moi\Pictures\Été\budget vacances.xlsx", DateTime.Today.AddDays(-160).AddHours(18.2), 24 * 1024),
        new(Hygie.Coeur.Sauvegarde.LieuPerdu.Corbeille, "budget 2026.xlsx", @"C:\$Recycle.Bin\exemple\$R1.xlsx", @"C:\Users\moi\Documents\Maison\budget 2026.xlsx", DateTime.Today.AddDays(-2).AddHours(21.4), 88 * 1024),
        new(Hygie.Coeur.Sauvegarde.LieuPerdu.Sauvegarde, "budget 2026.xlsx", @"E:\Hygie\Documents\Maison\budget 2026.xlsx", @"C:\Users\moi\Documents\Maison\budget 2026.xlsx", DateTime.Today.AddDays(-3).AddHours(19), 86 * 1024),
        new(Hygie.Coeur.Sauvegarde.LieuPerdu.Recuperation, "Classeur1.xlsb", @"C:\Users\moi\AppData\Local\Microsoft\Office\UnsavedFiles\Classeur1.xlsb", "", DateTime.Today.AddDays(-1).AddHours(11.7), 31 * 1024, "Office, jamais enregistré"),
    ], []);

    public static IReadOnlyList<Hygie.Coeur.Depannage.Changement> Changements()
    {
        var hier = DateTime.Today.AddDays(-1);
        return
        [
            new(hier.AddHours(18.6), Hygie.Coeur.Depannage.GenreChangement.Pilote, "Pilote du son Exemple Audio", "version 6.0.9411 remplacée par 6.0.9502", Hygie.Coeur.Depannage.Souci.Son),
            new(hier.AddHours(9.2), Hygie.Coeur.Depannage.GenreChangement.Windows, "2026-12 Mise à jour cumulative pour Windows 11 (KB5000001)"),
            new(hier.AddDays(-1).AddHours(20.1), Hygie.Coeur.Depannage.GenreChangement.MisAJour, "Atelier Vidéo 9.4.1", "Studio Exemple"),
            new(hier.AddDays(-2), Hygie.Coeur.Depannage.GenreChangement.Installe, "Jeu des Îles", "Exemple SA", JourSeul: true),
        ];
    }

    public static IReadOnlyList<DureeDemarrage> Allumages() =>
        ((int[])[52, 49, 55, 51, 58, 50, 33, 31, 35, 30, 32, 34, 29, 31, 36, 30, 33, 31, 32, 30]).Select((s, i) => new DureeDemarrage(DateTime.Today.AddDays(-i).AddHours(8.1 + i % 3 * 0.2), TimeSpan.FromSeconds(s), TimeSpan.FromSeconds(s * 0.4))).ToList();

    public static IReadOnlyList<ACompresser> Compressibles() =>
    [
        new("Jeu des Îles", @"C:\Program Files\Jeu des Îles", 62 * Go, 62 * Go, 18_420, 19 * Go),
        new("Atelier Vidéo", @"C:\Program Files\Atelier Vidéo", 9 * Go, 5 * Go, 12_310, 0),
        new("Course de nuit", @"D:\Jeux\Course de nuit", 38 * Go, 38 * Go, 940, 2 * Go),
    ];

    public static IReadOnlyList<Hygie.Coeur.Sauvegarde.Lecteur> DisquesInternes() => [new(@"D:\", "Données", @"\\?\Volume{0d3c6a52-demo-0000-0000-000000000003}\", 1480 * Go, 1863 * Go, false, 2)];

    public static List<(DossierPersonnel, string?)> DossiersDeWindows()
    {
        DossierPersonnel Un(string nom, string ici, string origine) => new(nom, Guid.Empty, ici, $@"C:\Users\moi\{origine}");
        return
        [
            (Un("Documents", @"C:\Users\moi\OneDrive\Documents", "Documents"), "OneDrive s'en occupe déjà. Arrête d'abord sa sauvegarde dans les réglages de OneDrive, sinon il le remettrait à sa place."),
            (Un("Images", @"C:\Users\moi\Pictures", "Pictures"), null), (Un("Vidéos", @"D:\Videos", "Videos"), null),
            (Un("Musique", @"C:\Users\moi\Music", "Music"), null), (Un("Téléchargements", @"C:\Users\moi\Downloads", "Downloads"), null),
        ];
    }

    public static IReadOnlyList<DossierMisDeCote> DossiersMisDeCote() =>
        [new(@"C:\Users\moi\Videos\Films de famille 2019", VolumeExterne, "le disque E: Sauvegarde", @"Hygie-Mis-de-cote\Films de famille 2019", DateTime.Today.AddDays(-12), 48 * Go, 214)];

    public static (Hygie.Coeur.Sauvegarde.BilanAbimes, IReadOnlyDictionary<string, Hygie.Coeur.Sauvegarde.VersionSauvee>) Abimes()
    {
        Hygie.Coeur.Sauvegarde.FichierAbime Un(string relatif, int jours, long taille, Hygie.Coeur.Sauvegarde.Degat degat) => new($@"C:\Users\moi\{relatif}", taille, DateTime.Today.AddDays(-jours).AddHours(17.5), degat);
        var abimes = new[]
        {
            Un(@"Documents\Lettres\assurance.docx", 46, 88 * 1024, Hygie.Coeur.Sauvegarde.Degat.Zeros), Un(@"Pictures\Été\plage au soir.jpg", 160, 5 * Mo, Hygie.Coeur.Sauvegarde.Degat.Coupe), Un(@"Videos\anniversaire.mp4", 210, 640 * Mo, Hygie.Coeur.Sauvegarde.Degat.Coupe),
        };
        return (new(abimes, 12_480, 31), abimes.Take(2).ToDictionary(a => a.Chemin, a => new Hygie.Coeur.Sauvegarde.VersionSauvee(@"E:\exemple", a.Date.AddDays(-1), a.Taille, DateTime.Today.AddDays(-9))));
    }

    public static Hygie.Coeur.Depannage.EtatResistance Resistance() => new(@"C:\Users\moi\Documents\Maison\devis cuisine.pdf",
        [
            new(Hygie.Coeur.Depannage.ObstacleFichier.Tenu, @"C:\Users\moi\Documents\Maison\devis cuisine.pdf", ""),
            new(Hygie.Coeur.Depannage.ObstacleFichier.MauvaisNom, @"C:\Users\moi\Documents\Maison\devis cuisine.pdf", "Son nom finit par « .pdf », mais c'est un document Word. Avec la bonne fin de nom, il s'ouvrira.", "devis cuisine.docx"),
        ],
        [new(4120, DateTime.Today, "Lecteur Exemple", Hygie.Coeur.Depannage.GenreTeneur.Fenetre), new(2816, DateTime.Today, "Synchronisation Exemple", Hygie.Coeur.Depannage.GenreTeneur.SansFenetre)]);

    public static Hygie.Coeur.Sauvegarde.Lecteur VieuxDisque { get; } = new(@"F:\", "Ancien PC", @"\\?\Volume{exemple}\", 120 * Go, 500 * Go, true, 2);

    public static BilanDisque DisqueAVider()
    {
        FichierSeul Un(string relatif, int jours, long taille, bool enLigne = false) => new($@"F:\{relatif}", taille, DateTime.Today.AddDays(-jours), enLigne);
        return new(@"F:\",
            [
                Un(@"Photos\2014 Bretagne\port.jpg", 4300, 4 * Mo), Un(@"Photos\2014 Bretagne\plage.jpg", 4300, 5 * Mo), Un(@"Photos\2014 Bretagne\phare.mp4", 4299, 380 * Mo),
                Un(@"Documents\Mémoire\mémoire final.docx", 3900, 6 * Mo), Un(@"Documents\Mémoire\annexes.pdf", 3901, 18 * Mo, true), Un(@"Musique\Enregistrements\répétition.wav", 3500, 96 * Mo),
            ], 18_240, 312, [], [@"F:\Windows", @"F:\Program Files"], AvecSauvegarde: true);
    }

    public static IReadOnlyList<Hygie.Coeur.Confidentialite.FichierAEnvoyer> AEnvoyer()
    {
        Hygie.Coeur.Confidentialite.InfoCachee I(Hygie.Coeur.Confidentialite.GenreCache genre, string quoi, string valeur, string reste = "") => new(genre, quoi, valeur, reste);
        return
        [
            new(@"C:\Users\moi\Pictures\vélo à vendre.jpg",
                [I(Hygie.Coeur.Confidentialite.GenreCache.Lieu, "Lieu de la photo", "48.8584, 2.2945, à quelques mètres près"), I(Hygie.Coeur.Confidentialite.GenreCache.Appareil, "Appareil", "Exemple Phone 12"), I(Hygie.Coeur.Confidentialite.GenreCache.Date, "Prise le", $"{DateTime.Today.AddDays(-3).AddHours(15.4):dd/MM/yyyy à HH:mm}")], true),
            new(@"C:\Users\moi\Documents\candidature.docx",
                [I(Hygie.Coeur.Confidentialite.GenreCache.Personne, "Auteur", "Camille Exemple"), I(Hygie.Coeur.Confidentialite.GenreCache.Travail, "Entreprise", "Société Exemple"), I(Hygie.Coeur.Confidentialite.GenreCache.Autre, "Modifications suivies", "le texte d'avant y est encore", "Dans Word, onglet Révision, accepte ou refuse toutes les modifications.")], true),
            new(@"C:\Users\moi\Pictures\capture.png", [], false),
        ];
    }

    public static Hygie.Coeur.Sauvegarde.BilanEcrits Ecrits() => new(
        [
            new(@"C:\Users\moi\Documents\Maison\scan0041.pdf", "… facture n° 2025-118 entretien annuel de la chaudière à gaz, remplacement du joint …", DateTime.Today.AddDays(-96), 1 * Mo),
            new(@"C:\Users\moi\Pictures\Screenshots\Capture 12.png", "… rendez-vous chaudière mardi à 9 h, prévoir l'accès …", DateTime.Today.AddDays(-210), 420 * 1024),
        ], 386, 2, 0, false);

    public static IReadOnlyList<Hygie.Coeur.Sauvegarde.FavorisNavigateur> FavorisDesNavigateurs()
    {
        IReadOnlyList<Hygie.Coeur.Sauvegarde.Favori> N(int n) => [new("Barre", null, Enumerable.Range(1, n).Select(i => new Hygie.Coeur.Sauvegarde.Favori($"Site {i}", $"https://exemple{i}.test/", [])).ToList())];
        return [new("Chrome", "", DateTime.Today.AddDays(-1).AddHours(20.6), N(214)), new("Firefox", "", DateTime.Today.AddHours(8.2), N(63))];
    }

    public const string DernierAllumage = "Dernier démarrage : 52 s, dont 21 s jusqu'au bureau ; 38 s en moyenne sur 20. Aucun programme signalé comme lent par Windows.";

    public static (IReadOnlyList<Hygie.Coeur.Reseau.AppareilReseau> Vus, IReadOnlyList<Hygie.Coeur.Reseau.AppareilConnu> Connus, string Nouveau) AppareilsMaison()
    {
        (int Fin, string Adresse, string Annonce, string Nom)[] tous =
        [
            (1, "00:11:22:00:00:01", "box", ""), (20, "00:11:22:00:00:14", "PC-SALON", ""), (24, "00:11:22:00:00:18", "tele-salon", "Télévision"), (31, "00:11:22:00:00:1F", "imprimante", ""),
            (42, "A6:11:22:00:00:2A", "", "Téléphone de Claire"), (57, "00:11:22:00:00:39", "", ""),
        ];
        return (tous.Select(a => new Hygie.Coeur.Reseau.AppareilReseau($"192.168.1.{a.Fin}", a.Adresse, a.Annonce, a.Fin == 1, a.Fin == 20)).ToList(),
            tous.Select(a => new Hygie.Coeur.Reseau.AppareilConnu { Adresse = a.Adresse, Nom = Langue.T(a.Nom), Premier = DateTime.Today.AddDays(a.Fin == 57 ? 0 : -64) }).ToList(), tous[^1].Adresse);
    }

    public static IReadOnlyList<Hygie.Coeur.Developpement.Projet> ProjetsDeCode()
    {
        static Hygie.Coeur.Developpement.DossierRefait R(string projet, string dossier, Hygie.Coeur.Developpement.GenreRefait genre, long taille, string? donnees = null) => new($@"D:\Projets\{projet}\{dossier}", genre, taille, donnees);
        return
        [
            new(@"D:\Projets\recettes-de-famille", true, false, DateTime.Today.AddMonths(-7), 14 * Mo, [R("recettes-de-famille", "node_modules", Hygie.Coeur.Developpement.GenreRefait.Node, 1_140 * Mo), R("recettes-de-famille", ".next", Hygie.Coeur.Developpement.GenreRefait.Web, 212 * Mo)])
                { Git = new("main", 0, 0, 0, 0, false) },
            new(@"D:\Projets\Atelier", true, false, DateTime.Today.AddMonths(-5), 32 * Mo, [R("Atelier", @"Atelier.Appli\bin", Hygie.Coeur.Developpement.GenreRefait.DotNet, 486 * Mo), R("Atelier", @"Atelier.Essais\bin", Hygie.Coeur.Developpement.GenreRefait.DotNet, 96 * Mo, "essais.sqlite")])
                { Git = new("export", 3, 1, 2, 0, false) },
            new(@"D:\Projets\meteo-du-jardin", false, false, DateTime.Today.AddMonths(-16), 2 * Mo, [R("meteo-du-jardin", ".venv", Hygie.Coeur.Developpement.GenreRefait.Python, 318 * Mo)]),
            new(@"D:\Projets\Atelier\arbres\nouvel-export", true, true, DateTime.Today.AddDays(-41), 118 * Mo, []) { Git = new("nouvel-export", 0, 0, 1, 0, false) },
        ];
    }

    public static IReadOnlyList<Hygie.Coeur.Developpement.DisqueVirtuel> DisquesDeCode() =>
    [
        new("Docker", @"C:\Users\moi\AppData\Local\Docker\wsl\disk\docker_data.vhdx", 38 * Go, false, true),
        new("Ubuntu", @"C:\Users\moi\AppData\Local\wsl\ubuntu\ext4.vhdx", 11 * Go, false, false),
    ];

    /// <summary>Une panne ordinaire par problème.</summary>
    public static Hygie.Coeur.Depannage.Verdict Depannage(Hygie.Coeur.Depannage.Symptome symptome) => Hygie.Coeur.Depannage.Exemples.De(symptome);

    public static (string, bool) Epreuve() => Hygie.Coeur.Entretien.EpreuveDisque.Phrase(new Hygie.Coeur.Entretien.Capacite(1310 * Go, 1310 * Go, false, new(128e6, 141e6)));

    public static Hygie.Coeur.Entretien.EtatCession Cession() => new(DateTime.Today.AddDays(-3).AddHours(8.8), false, 473, ["Adobe", "Antidote"], false, ["D:"]) { Oublies = Oublies().Select(o => o.Nom).ToList() };

    public static IReadOnlyList<Hygie.Coeur.Sauvegarde.DossierOublie> Oublies() =>
    [
        new(Hygie.Coeur.Sauvegarde.GenreOublie.Courriel, "Thunderbird", @"C:\Users\moi\AppData\Roaming\Thunderbird\Profiles", 1_840 * Mo, DateTime.Today.AddHours(8), "Les mots de passe que ce logiciel retient s'y trouvent aussi : préfère un disque chiffré."),
        new(Hygie.Coeur.Sauvegarde.GenreOublie.Jeu, "Jeu des Îles", @"C:\Users\moi\AppData\Local\JeuDesIles\Saved\SaveGames", 46 * Mo, DateTime.Today.AddDays(-4)),
    ];

    public static ObservationLenteur PcLent() => new()
    {
        Cpu = 91, Coeurs = 8, Memoire = 16 * Go, MemoireLibre = 34, Vitesse = 98, Pilotes = 1.2,
        Programmes = [new("MsMpEng", "Antivirus Microsoft Defender", 58, 74 * Mo, 412 * Mo, 0, null), new("navigateur", "Navigateur Libre", 14, 1 * Mo, 2 * Go, 6, null),
            new("messagerie", "Messagerie Claire", 6, 0, 640 * Mo, 1, null), new("explorer", "Explorateur Windows", 3, 0, 210 * Mo, 0, null), new("atelier", "Atelier Vidéo", 2, 0, 890 * Mo, 2, null)],
        Disques = [new("0 C:", 93, 38), new("1 D:", 2, 4)],
    };

    public static Hygie.Coeur.Sauvegarde.SauvegardeTrouvee AncienPc() => new("PC-SALON", null, new()
    {
        Machine = "PC-SALON", Date = DateTime.Today.AddHours(8), Reglages = [.. CatalogueReglages.Tous.Select(r => r.Id)], Hygie = [],
        Logiciels =
        [
            new("7-Zip", "7zip.7zip", "26.06", "winget"), new("Audacity", "Audacity.Audacity", "3.8", "winget"), new("Firefox", "Mozilla.Firefox.fr", "152.0", "winget"),
            new("GIMP", "GIMP.GIMP.3", "3.2", "winget"), new("LibreOffice", "TheDocumentFoundation.LibreOffice", "26.8", "winget"), new("Notepad++", "Notepad++.Notepad++", "8.9", "winget"),
            new("Spotify", "9NCBCSZSJRSB", "1.3", "msstore"), new("Thunderbird", "Mozilla.Thunderbird.fr", "152.0", "winget"), new("VLC", "VideoLAN.VLC", "3.0.23", "winget"),
            new("Visual C++ 2015-2026 (x64)", "Microsoft.VCRedist.2015+.x64", "14.50", "winget"), new("Atelier Vidéo", "", "4.2", ""), new("Pilote de l'imprimante", "", "2.1", ""),
        ],
    });

    public static IReadOnlyList<Hygie.Coeur.Sauvegarde.LogicielCarnet> DejaInstalles() =>
        [new("7-Zip", "7zip.7zip", "26.06", "winget"), new("Firefox", "Mozilla.Firefox.fr", "152.0", "winget")];

    public static IReadOnlyList<Hygie.Coeur.Sauvegarde.DossierARendre> DossiersDeLAncienPc() =>
        [.. DossiersPersonnels().Select(d => new Hygie.Coeur.Sauvegarde.DossierARendre($@"E:\Hygie-Sauvegarde\PC-SALON\{Path.GetFileName(d)}", d))];

    public static Hygie.Coeur.Sauvegarde.TrouvailleSauvegarde Retrouves()
    {
        var jour = DateTime.Today;
        const string Racine = @"E:\Hygie-Sauvegarde\PC";
        Hygie.Coeur.Sauvegarde.VersionSauvee Version(string relatif, double modifie, double taille, double? cote) =>
            new($@"{Racine}\{relatif}", jour.AddDays(-modifie), (long)(taille * Mo), cote is { } c ? jour.AddDays(-c) : null);
        Hygie.Coeur.Sauvegarde.FichierSauve Fichier(string relatif, bool present, params Hygie.Coeur.Sauvegarde.VersionSauvee[] versions) =>
            new(relatif, $@"C:\Users\moi\{relatif}", versions, present);
        return new(
        [
            Fichier(@"Documents\Roman\chapitre 12.docx", false, Version(@"Documents\Roman\chapitre 12.docx", 1.4, 0.4, 0.6), Version(@"Documents\Roman\chapitre 12.docx", 4.3, 0.4, 1.6), Version(@"Documents\Roman\chapitre 12.docx", 9.4, 0.3, 4.6)),
            Fichier(@"Pictures\Été\plage au soir.jpg", false, Version(@"Pictures\Été\plage au soir.jpg", 160.3, 7.2, 2.6)),
            Fichier(@"Documents\budget maison.xlsx", true, Version(@"Documents\budget maison.xlsx", 0.5, 0.1, null), Version(@"Documents\budget maison.xlsx", 6.4, 0.1, 1.6)),
            Fichier(@"Documents\Lettres\assurance.docx", true, Version(@"Documents\Lettres\assurance.docx", 3.4, 0.1, null), Version(@"Documents\Lettres\assurance.docx", 12.3, 0.1, 3.6)),
            Fichier(@"Desktop\recettes.txt", true, Version(@"Desktop\recettes.txt", 5.2, 0.1, null), Version(@"Desktop\recettes.txt", 40.2, 0.1, 5.6)),
        ], 5);
    }

    /// <summary>Écrit l'historique, la dernière vérification, l'examen et le journal. À appeler avant d'ouvrir la fenêtre.</summary>
    public static void Preparer()
    {
        if (!Produit.DonneesDEssai)
            throw new InvalidOperationException($"La démonstration exige la variable {Produit.VariableDonnees}.");
        Directory.CreateDirectory(Produit.Donnees);
        var maintenant = DateTime.Now;

        File.Delete(Historique.Fichier);
        double[] semaines = [3.1, 1.4, 0.8, 5.6, 1.1, 0, 2.2, 1.9, 0.7, 4.3, 1.2, 1.6];
        File.WriteAllLines(Historique.Fichier, semaines.Select((go, i) => (Date: maintenant.Date.AddDays(-7 * (semaines.Length - 1 - i)).AddDays(-1).AddHours(12), Go: go))
            .Where(p => p.Go > 0).Select(p => $"{p.Date:s}\tNettoyage planifié\t{(long)(p.Go * Go)}\t{(int)(p.Go * 1840)}"));

        new DerniereVerification(maintenant.Date.AddHours(9).AddMinutes(12),
        [
            new("Santé des disques", "2 disques en bon état.", Niveau.Bon, "Accueil"),
            new("Mémoire", "2 barrettes, à la vitesse prévue.", Niveau.Bon, "Optimisation"),
            new("Pilote graphique", "À jour.", Niveau.Bon, "Mises à jour"),
            new("TRIM des SSD", "Actif.", Niveau.Bon, "Optimisation"),
            new("Protections", "Antivirus, pare-feu et défenses de Windows en place.", Niveau.Bon, "Sécurité › Protections"),
            new("Démarrage", "Aucune entrée orpheline.", Niveau.Bon, "Démarrage"),
            new("Mises à jour", "3 logiciels ont une version plus récente.", Niveau.Information, "Mises à jour"),
            new("Nettoyage", "2,4 Go récupérables parmi les catégories cochées.", Niveau.Information, "Nettoyage"),
        ]).Enregistrer();

        File.WriteAllText(Examen.Fichier, System.Text.Json.JsonSerializer.Serialize(new ResultatExamen(maintenant, Suggestions(maintenant), [])));

        Ronde.Journal.Effacer();
        Ronde.Journal.Ajouter(Evenements(maintenant.Date));
        Preferences.Modifier(p =>
        {
            p.EvenementsVus = maintenant.Date.AddDays(-2);
            p.Sauvegarde = new() { Dossiers = DossiersPersonnels(), Volume = VolumeExterne, Description = "le disque E: Sauvegarde", Heures = 24, JoursVersions = 30, Reussies = [.. Enumerable.Range(0, 60).Where(j => j is not (>= 8 and < 19)).Select(j => maintenant.Date.AddDays(-j)).Reverse()],
                Attente = Otage ? "312 fichiers ont reçu une seconde fin de nom, par exemple budget.xlsx.fermé : c'est la trace d'un logiciel qui prend les fichiers en otage."
                    : Environment.GetCommandLineArgs().Contains("--arret") ? "1 240 fichiers ont disparu depuis la dernière copie, surtout dans Pictures (1 180), Documents (60)." : "",
                AttenteOtage = Otage,
                Derniere = maintenant.Date.AddHours(8).AddMinutes(47), DernierBilan = $"{maintenant:dd/MM} à 08:47 : 37 fichiers ajoutés, 4 modifiés (812 Mo copiés).",
                DernierControle = maintenant.Date.AddDays(-6), BilanControle = $"{maintenant.AddDays(-6):dd/MM} à 08:51 : 214 copies relues au hasard (512 Mo), dont 209 comparées à l'original : tout est bon." };
        });
        var ici = Version.Parse(Produit.Version);
        VeilleVersion.Montrer(new($"{ici.Major}.{ici.Minor + 1}.0", $"{DateTime.Today:dd/MM/yyyy}", "Un exemple de nouvelle version.\n\n### Ajouté\n\n- Ce que la version apporte, en quelques lignes.\n- Une autre nouveauté.", "Hygie.exe", 8 * Mo, ""));
    }

    private static List<Suggestion> Suggestions(DateTime maintenant) =>
    [
        new("telechargements", "Vieux téléchargements", "Arrivés il y a plus de six mois et pas modifiés depuis. Range ailleurs ce qui compte, le reste peut partir.", 3, null,
        [
            new(TypeElement.Information, "film-de-vacances-brut.mov", $"Là depuis le {maintenant.AddDays(-240):dd/MM/yyyy}", 9 * Go, @"D:\Téléchargements\film-de-vacances-brut.mov"),
            new(TypeElement.Information, "image-disque-test.iso", $"Là depuis le {maintenant.AddDays(-310):dd/MM/yyyy}", 5 * Go, @"D:\Téléchargements\image-disque-test.iso"),
        ]),
        new("programmes", "Programmes que tu n'ouvres plus", "Pas ouverts depuis plus de six mois, d'après Windows et Steam. Windows ne voit pas ceux qu'un autre programme lance : vérifie avant de désinstaller.", 3,
            new("Voir les programmes", TypeSuite.Page, "Programmes"),
        [
            new(TypeElement.Information, "Atelier Vidéo", "Ouvert pour la dernière fois il y a 11 mois", 3 * Go, "Atelier Vidéo", "1"),
            new(TypeElement.Information, "Jeu des Îles", "Dernière partie il y a 14 mois", 38 * Go, "Jeu des Îles", "2"),
        ]),
        new("sauvegarde", "Pas de sauvegarde automatique reconnue", "Hygie ne sait reconnaître que l'Historique des fichiers de Windows. Si tu copies déjà tes fichiers ailleurs, réponds « Ne plus proposer ».", 2,
            new("Ouvrir l'Historique des fichiers", TypeSuite.Parametres), []),
    ];

    private static List<Evenement> Evenements(DateTime jour) =>
    [
        new(jour.AddHours(9.4), "demarrage", Gravite.Attention, "Lecteur Photo se lance maintenant au démarrage", @"C:\Program Files\Lecteur Photo\lecteur.exe --reduit"),
        new(jour.AddHours(9.35), "programmes", Gravite.Attention, "Installé : Lecteur Photo", "Version 5.2."),
        new(jour.AddHours(8.2), "programmes", Gravite.Information, "Mis à jour : Navigateur Libre", "128.0 → 129.1"),
        new(jour.AddHours(8.1), "marche", Gravite.Information, "PC allumé", "Arrêt propre la veille à 23:41."),
        new(jour.AddDays(-1).AddHours(21.5), "chute", Gravite.Attention, "Le disque D: a perdu 52 Go en une heure", "Reste 76 Go libres."),
        new(jour.AddDays(-1).AddHours(18.1), "reseau", Gravite.Attention, "Fichier hosts : modifié", "Ce fichier peut détourner un site vers un autre. À vérifier si ce n'est pas toi."),
        new(jour.AddDays(-1).AddHours(14.7), "appareils", Gravite.Information, "Clé USB branchée", "Déjà vue sur ce PC."),
        new(jour.AddDays(-3).AddHours(20), "versions", Gravite.Information, "Pilote graphique : nouvelle version", "32.0.15 → 32.0.16"),
        new(jour.AddDays(-3).AddHours(11.2), "taches", Gravite.Attention, "Nouvelle tâche planifiée : Lecteur Photo, mise à jour", @"C:\Program Files\Lecteur Photo\maj.exe"),
        new(jour.AddDays(-4).AddHours(16.9), "plantages", Gravite.Attention, "Atelier Vidéo a planté", "Deuxième fois en un mois."),
    ];

    /// <summary>Ce que « Tout régler » trouverait sur ce PC inventé.</summary>
    internal static IReadOnlyList<LigneReglageVM> ARegler()
    {
        Func<Task<string>> rien = () => Task.FromResult("");
        return
        [
            new("Nettoyage", "1,8 Go à supprimer définitivement (3 214 éléments) : Fichiers temporaires de l'utilisateur, Navigateur Libre - cache, Miniatures. Laissé de côté : Messagerie Claire - cache (messagerie ouvert).", "Nettoyage", rien),
            new("Registre", "12 entrées orphelines à retirer, après une sauvegarde qui se restaure depuis l'Historique.", "Registre", rien),
            new("Logiciels", $"{Mots.Nombre(Logiciels.Count, "mise à jour", "mises à jour")} par winget : {string.Join(", ", Logiciels.Select(l => l.Nom))}. Ferme-les d'abord : leur installation peut les fermer sans prévenir.", VerificationGenerale.PageLogiciels, rien),
        ];
    }

    /// <summary>Remplace ce que la page vient de lire sur le vrai PC.</summary>
    public static async Task RemplirAsync(Section section)
    {
        switch (section)
        {
            case AccueilVM accueil:
                accueil.Lecteurs.Clear();
                accueil.Lecteurs.Add(new LecteurVM(@"C:\", "C: Système", "214 Go libres sur 476 Go", 55, false));
                accueil.Lecteurs.Add(new LecteurVM(@"D:\", "D: Données", "76 Go libres sur 931 Go", 92, true));
                accueil.LecteurSysteme = accueil.Lecteurs[0];
                break;
            case MisesAJourVM majs:
                while (majs.Occupe)
                    await Task.Delay(100);
                majs.Ranger([.. Logiciels, new("Microsoft Edge", "Microsoft.Edge", "128.0", "128.1", "winget")], Securite().Failles!.Touches);
                majs.Pilotes.MontrerMateriel(PilotesMateriel(), Pannes());
                MontrerVersions(majs.Pilotes);
                majs.AnciensPilotes.Montrer(AnciensPilotes());
                break;
            case ProgrammesVM programmes:
                while (programmes.Occupe)
                    await Task.Delay(100);
                programmes.Programmes.Clear();
                foreach (var p in Programmes())
                    programmes.Programmes.Add(p);
                programmes.Resume = "11 programmes installés, 58 Go. 3 à revoir.";
                break;
            case DemarrageVM demarrage:
                while (demarrage.Chargement)
                    await Task.Delay(100);
                demarrage.Elements.Clear();
                demarrage.Elements.Add(new(new("Messagerie Claire", "messagerie", @"C:\Program Files\Messagerie Claire\messagerie.exe --reduit", null, "Pli", OrigineDemarrage.RegistreUtilisateur, true, false), demarrage));
                demarrage.Elements.Add(new(new("Lecteur Photo", "lecteur", @"C:\Program Files\Lecteur Photo\lecteur.exe", null, "Exemple SA", OrigineDemarrage.RegistreUtilisateur, false, false), demarrage));
                demarrage.Services.Clear();
                demarrage.Montrer(
                [
                    new(GenreLanceur.Service, "EclairageClavier", "Éclairage du clavier", @"C:\Program Files (x86)\Exemple\Éclairage\service.exe"),
                    new(GenreLanceur.Pilote, "ventilo64", "ventilo64", @"C:\Program Files (x86)\Exemple\Ventilateurs\ventilo64.sys"),
                    new(GenreLanceur.Tache, @"\Exemple\Mise à jour", "Mise à jour", @"C:\Program Files (x86)\Exemple\maj.exe"),
                ]);
                break;
            case SecuriteVM securite:
                securite.Montrer(Securite(), Paquets, Inconnus());
                securite.Touches[0].EstOuvert = true;
                break;
            case DepannageVM depannage:
                await depannage.RegarderAsync(Hygie.Coeur.Depannage.Symptome.Son);
                break;
            case SupervisionVM supervision:
                supervision.EnDirect.Lenteur.Montrer(PcLent());
                break;
            case EspaceVM espace:
                espace.Racine = @"D:\";
                espace.Montrer(Disque());
                break;
        }
    }


    private static readonly IReadOnlyList<MiseAJour> Paquets =
        [new("Navigateur Libre", "Boussole.Navigateur", "128.0", "129.1", "winget"), new("Atelier Vidéo", "StudioExemple.Atelier", "9.4.1", "9.5", "winget")];

    internal static IReadOnlyList<MiseAJour> Logiciels { get; } =
        [.. Paquets, new("Carnet de notes", "PetitsOutils.Carnet", "2.8", "2.9", "winget"), new("Messagerie Claire", "Pli.Messagerie", "3.0.7", "3.1.0", "winget")];

    private static IReadOnlyList<Inconnu> Inconnus() =>
    [
        new("a", "Script lancé tout seul : agenda.ps1", @"Par la tâche Sauvegarde de l'agenda. C:\Outils\agenda.ps1",
            "Ouvre-le dans le Bloc-notes pour voir ce qu'il fait. S'il n'est pas de toi ni d'un logiciel que tu connais, désactive-le dans le Planificateur de tâches de Windows.", Chemin: @"C:\Outils\agenda.ps1"),
        new("b", "Sans signature : service.exe", @"Se lance avec tous les droits. Par le service Tableau de bord clavier. Il se dit de « Exemple SA », sans preuve. C:\Program Files\Tableau de bord clavier\service.exe",
            "Beaucoup de petits logiciels honnêtes ne signent pas. Si le nom ne te dit rien, cherche-le sur Internet avant de le garder.", Chemin: @"C:\Program Files\Tableau de bord clavier\service.exe"),
        new("c", "1 adresse détournée par le fichier hosts", "serveur-maison.exemple vers 192.168.1.20.",
            "Normal pour un serveur à toi ou un outil de développement. Un site connu dans cette liste mène à une copie piégée.", Chemin: @"C:\Windows\System32\drivers\etc\hosts"),
    ];

    internal static IReadOnlyList<LogicielTouche> Touches => Securite().Failles!.Touches;

    private static ExamenSecurite Securite()
    {
        var jour = DateTime.Today;
        Faille Une(int numero, double gravite, int jours, string correction, bool exploitee = false, bool rancon = false) => new($"CVE-{jour.Year}-{numero}", gravite, jour.AddDays(-jours), exploitee, rancon, correction);
        return new(new(jour.AddDays(-20), jour.AddHours(8), 62076, 1850),
            new([
                    new("Navigateur Libre", "128.0", false, [Une(90001, 8.8, 6, "129.1", exploitee: true), Une(90002, 8.1, 6, "129.1"), Une(90003, 6.5, 12, "129.0")], "129.1"),
                    new("Atelier Vidéo", "9.4.1", false, [Une(90004, 7.8, 41, "9.5")], "9.5"),
                ],
                Enumerable.Range(1, 12).Select(i => $"Logiciel {i}").ToList(), ["Jeu des Îles", "Lecteur Photo", "Tableau de bord clavier"]),
            [new("Suite Bureautique 2016", new(2025, 10, 14), "Passe à une version encore corrigée. En attendant, n'ouvre pas de document reçu d'un inconnu."),
             new(".NET 6.0.36", new(2024, 11, 12), UsagesDotNet.Conseil(["Atelier Vidéo"]))],
            [
                new("Antivirus", Niveau.Bon, "Antivirus Exemple veille, signatures à jour. Microsoft Defender s'est mis en retrait, c'est normal."),
                new("Pare-feu", Niveau.Bon, "Celui de Windows est actif sur tous les réseaux."),
                new("Mises à jour de Windows", Niveau.Bon, "Dernier correctif le 9 décembre."),
                new("Contrôle de compte", Niveau.Alerte, "Affaibli : un programme peut devenir administrateur sans que tu le voies.", Reglage: "sec-autorisation"),
                new("Chiffrement du disque", Niveau.Information, "C: n'est pas chiffré : qui emporte le PC ou son disque lit tout. Utile d'abord sur un portable ; la clé de récupération se garde ailleurs.", "ms-settings:deviceencryption", "Voir dans Windows"),
                new("Démarrage sécurisé", Niveau.Bon, "Le PC refuse de démarrer sur un système trafiqué."),
                Bios.Juger(new("Exemple SA", "Station Exemple", "Exemple SA", "Carte Exemple", "1.20", jour.AddMonths(-26)), jour)!,
            ],
            [new("Service remplaçable : Tableau de bord clavier", @"C:\Program Files\Tableau de bord clavier\service.exe tourne avec les droits du système, et n'importe quel programme peut le remplacer.",
                "« Réparer » rend ces fichiers aux seuls administrateurs. Le logiciel marche comme avant ; sa prochaine mise à jour peut rouvrir la porte.", @"C:\Program Files\Tableau de bord clavier\service.exe") { Reparable = true },
             new("Service sans programme : Éclairage du clavier", @"C:\Exemple\Éclairage\service.exe n'existe plus, et n'importe quel programme peut prendre sa place. Windows le lancera : il tourne avec les droits du système.",
                "Reste d'une désinstallation : retire-le dans l'onglet Démarrage de la page Programmes.") { Disparu = true }],
            [new(Gravite.Attention, "Adresse dangereuse bloquée : cadeau-gratuit.exemple", "Demandée par navigateur.exe.", null, jour.AddDays(-3).AddHours(21.2)),
             new(Gravite.Alerte, "Menace détectée : Exemple/Essai", "facture.zip, mis en quarantaine.", null, jour.AddDays(-19).AddHours(14.5))],
            "Antivirus Exemple veille.", new Dictionary<string, bool> { ["pua"] = true });
    }

    public static IReadOnlyList<Constat> Constats() =>
    [
        new("Mémoire", "2 barrettes de 16 Go, 3200 MT/s en service, la vitesse prévue.", Niveau.Bon),
        new("Pilote graphique", $"Carte graphique Exemple 3000 : Panneau Exemple 24.3, du {DateTime.Today.AddDays(-20):dd/MM/yyyy}.", Niveau.Bon),
        new("TRIM des SSD", $"C: actif, dernier passage complet le {DateTime.Today.AddDays(-2):dd/MM/yyyy}.", Niveau.Bon),
        new("Écran 1", "2560 × 1440 à 60 Hz, alors qu'il peut aller jusqu'à 144 Hz.", Niveau.Alerte,
            "Paramètres, Système, Affichage, Affichage avancé : choisis la fréquence d'actualisation la plus haute."),
        new("Câble réseau", "Branché à 1 Gb/s.", Niveau.Bon),
    ];

    public static IReadOnlyList<Hygie.Coeur.Programmes.EntreeClicDroit> ClicDroit() =>
    [
        new("Ancien archiveur", "{00000000-0000-0000-0000-0000000000A1}", ["Fichiers", "Dossiers"], @"C:\Program Files\Ancien archiveur\menu64.dll", true, false),
        new("Archiveur Exemple", "{00000000-0000-0000-0000-0000000000A2}", ["Fichiers", "Dossiers", "Lecteurs"], @"C:\Program Files\Archiveur Exemple\menu.dll", false, false),
        new("Partage Exemple", "{00000000-0000-0000-0000-0000000000A3}", ["Fichiers"], @"C:\Program Files\Partage Exemple\extension.dll", false, true),
        new("Éditeur Exemple", "{00000000-0000-0000-0000-0000000000A4}", ["Fichiers", "Fond des dossiers"], null, false, false),
    ];

    public static (IReadOnlyList<string>, IReadOnlyList<Hygie.Coeur.Optimisation.Reveil>) Reveils()
    {
        var jour = DateTime.Today;
        return (["Souris Exemple", "Clavier Exemple", "Carte réseau Exemple"],
        [
            new(jour.AddDays(-1).AddHours(3).AddMinutes(12), "Carte réseau Exemple"),
            new(jour.AddDays(-2).AddHours(8), "Bouton d'alimentation"),
            new(jour.AddDays(-4).AddHours(2).AddMinutes(40), "Souris Exemple"),
            new(jour.AddDays(-6).AddHours(9), "Bouton d'alimentation"),
        ]);
    }

    public static IReadOnlyList<Constat> ExamenDuPc() => Hygie.Coeur.Entretien.ExamenMateriel.Juger(new([new("Batterie Exemple", 52_000, 38_400, 412)],
        [new("SSD Exemple 512", "SSD", 512 * Go, "Bon", false, 38, 7, 4_210, null)], true, "", [], [], DateTime.Today.AddDays(-3)), DateTime.Now);

    public static IReadOnlyList<ThemeFiche> Fiche() =>
    [
        new("Processeur", [new("Modèle", "Processeur Exemple 8 cœurs"), new("Cœurs", "8 cœurs, 16 fils")]),
        new("Mémoire", [new("Installée", "32 Go"), new("Barrettes", "2 × 16 Go, 3200 MT/s")]),
        new("Carte graphique", [new("Modèle", "Carte graphique Exemple 3000"), new("Pilote", "Panneau Exemple 24.3")]),
        new("Carte mère", [new("Modèle", "Exemple SA, Carte Exemple"), new("BIOS", "1.20")]),
    ];

    public static IReadOnlyList<PiloteMateriel> PilotesMateriel()
    {
        var jour = DateTime.Today;
        return
        [
            new(FamillePilote.Graphique, "Carte graphique Exemple 3000", "Exemple", "31.0.100.1", "Panneau Exemple 24.3", jour.AddDays(-20), @"PCI\VEN_FFFF&DEV_0001", new("Page d'Exemple", "https://example.com/pilotes")),
            new(FamillePilote.Chipset, "Chipset Exemple", "Exemple", "5.2.0.14", "Logiciel du chipset", jour.AddMonths(-2), null, new("Page d'Exemple", "https://example.com/chipset")),
            new(FamillePilote.Son, "Son haute définition Exemple", "Exemple Audio", "6.0.100.1", null, jour.AddMonths(-14), @"HDAUDIO\FUNC_01&VEN_FFFF&DEV_0002", new("Site de Exemple SA", "https://example.com/support")),
            new(FamillePilote.WiFi, "Wi-Fi Exemple AX", "Exemple Réseau", "22.40.0.4", null, jour.AddMonths(-8), @"PCI\VEN_FFFF&DEV_0003", new("Page d'Exemple", "https://example.com/wifi")),
        ];
    }

    public static (IReadOnlyList<Hygie.Coeur.Entretien.MiseAJourWindows>, IReadOnlyList<Hygie.Coeur.Entretien.AttenteWindowsUpdate>) WindowsUpdate()
    {
        var jour = DateTime.Today;
        Hygie.Coeur.Entretien.MiseAJourWindows M(string titre, int jours, Hygie.Coeur.Entretien.IssueMiseAJour issue, uint code = 0) =>
            new(titre, jour.AddDays(-jours).AddHours(3), issue, unchecked((int)code));
        return (
        [
            M("Mise à jour cumulative pour Windows 11 (KB9900001)", 1, Hygie.Coeur.Entretien.IssueMiseAJour.Echouee, 0x800F0922),
            M("Mise à jour cumulative pour Windows 11 (KB9900001)", 3, Hygie.Coeur.Entretien.IssueMiseAJour.Echouee, 0x800F0922),
            M("Mise à jour de l'environnement de récupération (KB9900002)", 6, Hygie.Coeur.Entretien.IssueMiseAJour.Echouee, 0x80070643),
            M("Mise à jour cumulative de .NET (KB9900003)", 6, Hygie.Coeur.Entretien.IssueMiseAJour.Reussie),
            M("Outil de suppression de logiciels malveillants (KB9900004)", 12, Hygie.Coeur.Entretien.IssueMiseAJour.Reussie),
            M("Mise à jour cumulative pour Windows 11 (KB9900005)", 33, Hygie.Coeur.Entretien.IssueMiseAJour.Reussie),
        ],
        [
            new("Mise à jour cumulative pour Windows 11 (KB9900001)", "KB9900001", 820 * Mo, true),
        ]);
    }

    public static IReadOnlyList<Hygie.Coeur.Entretien.Plantage> Plantages()
    {
        var maintenant = DateTime.Now;
        var liste = new List<Hygie.Coeur.Entretien.Plantage>();
        for (int i = 0; i < 6; i++)
            liste.Add(new(maintenant.AddDays(-i * 3).AddHours(-2), Hygie.Coeur.Entretien.NaturePlantage.Plantage, "JeuExemple.exe", "amdxx64.dll", @"C:\Jeux\JeuExemple.exe"));
        liste.Add(new(maintenant.AddDays(-2), Hygie.Coeur.Entretien.NaturePlantage.Plantage, "Editeur.exe", "KERNELBASE.dll", @"C:\Programmes\Editeur.exe", "System.IO.IOException"));
        liste.Add(new(maintenant.AddDays(-9), Hygie.Coeur.Entretien.NaturePlantage.Plantage, "Editeur.exe", "KERNELBASE.dll", @"C:\Programmes\Editeur.exe", "System.IO.IOException"));
        liste.Add(new(maintenant.AddDays(-5), Hygie.Coeur.Entretien.NaturePlantage.NeRepondPlus, "Lecteur.exe"));
        liste.Add(new(maintenant.AddDays(-11), Hygie.Coeur.Entretien.NaturePlantage.EcranBleu, "Windows", "0x9F"));
        liste.Add(new(maintenant.AddDays(-20), Hygie.Coeur.Entretien.NaturePlantage.CoupureBrutale, "Windows"));
        return liste;
    }

    /// <summary>Le journal d'avant ces plantages.</summary>
    public static IReadOnlyList<Evenement> JournalPlantages()
    {
        var debut = DateTime.Now.AddDays(-15).AddHours(-2);
        return
        [
            new(debut.AddHours(-20), "versions", Gravite.Information, "Pilote graphique : nouvelle version", "32.0.14 → 32.0.15"),
            new(debut.AddDays(-20), "marche", Gravite.Information, "PC allumé"),
        ];
    }

    public static IReadOnlyList<Hygie.Coeur.Entretien.ServiceEnEchec> Services()
    {
        var jour = DateTime.Today;
        return
        [
            new("Éclairage du clavier", "EclairageClavier", 24, 24, jour.AddDays(-19), jour, 7009, null, false, false),
            new("Gestionnaire des cartes téléchargées", "MapsBroker", 41, 46, jour.AddDays(-40), jour, 7023, 50, true, false),
        ];
    }

    public static (Hygie.Coeur.Reseau.OuverturesReseau, IReadOnlyList<Hygie.Coeur.Reseau.WiFiEnregistre>) Reseau()
    {
        var jour = DateTime.Today;
        return (new([new("Photos", @"D:\Photos", "", false)], 3, true),
        [
            new("Box-Exemple", "WPA3SAE", "AES", true, jour, true, Guid.Empty),
            new("Gare-WiFi-Gratuit", "open", "none", true, jour.AddMonths(-2), false, Guid.Empty),
            new("Hotel-Exemple", "WPA2PSK", "AES", true, jour.AddYears(-2), false, Guid.Empty),
            new("Vieux-Routeur", "WPAPSK", "TKIP", false, jour.AddMonths(-7), false, Guid.Empty),
        ]);
    }

    public static IReadOnlyList<Hygie.Coeur.Entretien.Imprimante> Imprimantes() =>
    [
        new("Imprimante Exemple 2000", "Pilote Exemple", "USB001", true, false, false, false, 2, 1, DateTime.Now.AddHours(-5)),
        new("Ancienne imprimante du bureau", "Pilote Exemple", "WSD-0001", false, true, false, true, 0, 0, null),
        new("Microsoft Print to PDF", "Microsoft Print To PDF", "PORTPROMPT:", false, false, true, false, 0, 0, null),
    ];

    public static IReadOnlyList<Hygie.Coeur.Entretien.EtatBatterie> Batteries() => [new("Batterie Exemple", 54_000, 41_500, 412)];

    public static IReadOnlyList<PeripheriqueEnPanne> Pannes() =>
    [
        new("Lecteur de cartes Exemple", "Unknown", 28, @"USB\VID_FFFF&PID_0004"),
    ];

    /// <summary>Ce que « Chercher les dernières versions » afficherait pour la liste de démonstration.</summary>
    public static void MontrerVersions(PilotesVM pilotes)
    {
        var jour = DateTime.Today;
        VersionConnue?[] connues =
        [
            new("31.0.100.1", jour.AddDays(-20), "Catalogue Microsoft Update", null, false),
            null,
            new("6.0.120.1", jour.AddMonths(-3), "Catalogue Microsoft Update", null, true, "00000000-0000-0000-0000-000000000001", 13 * Mo),
            new("22.40.0.4", jour.AddMonths(-8), "Catalogue Microsoft Update", null, false),
            new("3.1.0.7", jour.AddMonths(-30), "Catalogue Microsoft Update", null, true, "00000000-0000-0000-0000-000000000002", 1 * Mo),
        ];
        for (int i = 0; i < Math.Min(connues.Length, pilotes.Materiel.Count); i++)
            pilotes.Materiel[i].Montrer(connues[i]);
    }

    public static IReadOnlyList<AncienPilote> AnciensPilotes()
    {
        var jour = DateTime.Today;
        PaquetPilote Paquet(string publie, string origine, int build, int mois) => new(publie, origine, "Exemple SA", "SoftwareComponent", new Version(31, 0, build, 1), jour.AddMonths(-mois));
        return
        [
            new(Paquet("oem37.inf", "exemple-graphique.inf", 90, 9), Paquet("oem62.inf", "exemple-graphique.inf", 100, 1), 412 * Mo),
            new(Paquet("oem46.inf", "exemple-graphique.inf", 95, 4), Paquet("oem62.inf", "exemple-graphique.inf", 100, 1), 430 * Mo),
            new(Paquet("oem7.inf", "exemple-securite.inf", 12, 7), Paquet("oem33.inf", "exemple-securite.inf", 14, 1), 1 * Mo),
        ];
    }

    public static IReadOnlyList<CoupurePassee> Coupures()
    {
        const string Obstacle = "obstacle devant l'antenne", Satellite = "aucun satellite en vue";
        CoupurePassee Une(int jours, double heure, int secondes, string cause = "", string relais = "", string lieu = Hygie.Coeur.Surveillance.LieuPanne.Ligne)
        {
            var debut = DateTime.Today.AddDays(-jours).AddHours(heure);
            return new(debut, debut.AddSeconds(secondes), "Box du salon", cause, relais, jours > 30 ? "" : lieu);
        }
        return
        [
            Une(290, 20.3, 1580), Une(204, 3.1, 5400), Une(151, 14.2, 42), Une(97, 22.8, 310), Une(63, 6.4, 900), Une(24, 18.6, 95, lieu: Hygie.Coeur.Surveillance.LieuPanne.Box), Une(17, 21.1, 38, Satellite),
            Une(9, 13.2, 214, Obstacle), Une(9, 13.4, 71, Obstacle), Une(4, 19.7, 480, Obstacle, "« Téléphone »"), Une(4, 19.95, 126, Obstacle), Une(3, 7.8, 41, lieu: Hygie.Coeur.Surveillance.LieuPanne.SansFil), Une(2, 8.3, 24, Satellite), Une(1, 22.15, 57, Obstacle),
        ];
    }

    private static readonly (string Dossier, double Avant, double Apres)[] Pesees =
    [
        (@"C:\Users\moi\AppData\Local\Atelier Vidéo", 4.2, 17.9), (@"C:\Program Files\Jeu des Îles", 0, 38), (@"C:\Users\moi\Téléchargements", 11.4, 14.1), (@"C:\ProgramData\Messagerie Claire", 1.1, 2.3),
        (@"C:\Users\moi\AppData\Local\Navigateur Libre", 2.9, 1.6), (@"C:\Users\moi\Machines virtuelles", 46, 22), (@"C:\Users\moi\Documents", 14, 14.02),
    ];

    public static (IReadOnlyList<Releve> Avant, Dictionary<string, long> Tailles) Pesee() =>
        ([new(DateTime.Today.AddDays(-7).AddHours(12), Pesees.ToDictionary(p => p.Dossier, p => (long)(p.Avant * Go)))], Pesees.ToDictionary(p => p.Dossier, p => (long)(p.Apres * Go)));

    /// <summary>Au lundi et à maintenant, pour que le bilan de la semaine ait de quoi comparer.</summary>
    public static List<Releve> Releves() => [Pesee().Avant[0] with { Date = RapportMois.ParDefaut(DateTime.Today).AddHours(12), Libres = new() { ["C:"] = 242 * Go, ["D:"] = 128 * Go } },
        Pesee().Avant[0] with { Date = BilanSemaine.Lundi(DateTime.Today).AddDays(-1) }, new(DateTime.Now, Pesee().Tailles)];

    public static (EtatPc Avant, IReadOnlyList<Ajout> Ajouts) AvantApres()
    {
        const string Dossier = @"C:\Program Files\Lecteur Photo\";
        return (new(DateTime.Today.AddHours(9.2), false, []),
        [
            new(GenreAjout.Demarrage, NatureChangement.Apparu, "RegistreUtilisateur | Lecteur Photo", "", $"\"{Dossier}lecteur.exe\" --reduit"),
            new(GenreAjout.Tache, NatureChangement.Apparu, @"Exemple\Lecteur Photo, mise à jour", "", $"\"{Dossier}maj.exe\""),
            new(GenreAjout.Service, NatureChangement.Apparu, "LecteurPhotoSvc", "", $"\"{Dossier}service.exe\""),
            new(GenreAjout.Programme, NatureChangement.Apparu, "Lecteur Photo", "", "5.2"),
            new(GenreAjout.Programme, NatureChangement.Apparu, "Barre d'achats malins", "", "1.0"),
            new(GenreAjout.Extension, NatureChangement.Apparu, "Navigateur Libre | Default | exemple", "", "Barre d'achats malins"),
            new(GenreAjout.Association, NatureChangement.Modifie, "Images JPEG", "Photos", "Lecteur Photo"),
        ]);
    }

    public static IReadOnlyList<PhotoAPlacer> PhotosEnVrac()
    {
        var debut = new DateTime(DateTime.Today.Year - 2, 7, 14, 18, 20, 0);
        return [.. Enumerable.Range(0, 640).Select(i => new PhotoAPlacer($@"C:\Exemple\Images\IMG_{1200 + i}.jpg", (3L << 20) + i * 1900, debut.AddHours(i * 26.0), SourceDate.Photo)),
            .. Enumerable.Range(1, 18).Select(i => new PhotoAPlacer($@"C:\Exemple\Images\image reçue {i}.jpg", 400_000, DateTime.Today.AddDays(-40 - i), SourceDate.Fichier))];
    }

    public static IReadOnlyList<ARanger> ARanger()
    {
        var jour = DateTime.Today.AddDays(-20);
        return
        [
            new(@"C:\Exemple\musique-libre.zip", "Archives", 190L << 20, jour), new(@"C:\Exemple\photos-mariage.zip", "Archives", 1400L << 20, jour.AddDays(-60)),
            new(@"C:\Exemple\billet-train.pdf", "Documents", 210_000, jour), new(@"C:\Exemple\facture-2026-10.pdf", "Documents", 88_000, jour.AddDays(-30)), new(@"C:\Exemple\recette-tarte.docx", "Documents", 34_000, jour.AddDays(-90)),
            new(@"C:\Exemple\plage.jpg", "Images", 4L << 20, jour), new(@"C:\Exemple\plan-maison.png", "Images", 2L << 20, jour.AddDays(-9)),
            new(@"C:\Exemple\navigateur-libre-setup.exe", Rangement.Programmes, 96L << 20, jour),
            new(@"C:\Exemple\spectacle.mp4", "Vidéos", 780L << 20, jour.AddDays(-15)),
        ];
    }

    public static IReadOnlyList<Hygie.Coeur.Sauvegarde.ObjetAchete> Papiers()
    {
        var jour = DateOnly.FromDateTime(DateTime.Today);
        Hygie.Coeur.Sauvegarde.ObjetAchete O(string nom, DateOnly? achat, int annees, string marchand, string serie, params string[] papiers) => new($@"C:\Users\moi\Documents\Papiers du PC\{nom}", new(nom, achat, annees, marchand, serie), papiers);
        return
        [
            O("Écran du bureau", jour.AddYears(-2).AddDays(24), 2, "Magasin Exemple", "EX-27-004512", "facture écran.pdf", "étiquette au dos.jpg"),
            O("PC du salon", jour.AddMonths(-7), 3, "Magasin Exemple", "EX-PC-88120", "facture.pdf"),
            O("Suite bureautique", jour.AddYears(-1), 0, "", "", "courriel d'achat.eml"),
        ];
    }

    public static Hygie.Coeur.Sauvegarde.ProposAide GestesProposes() => new(Environment.MachineName, "PC de Camille", DateTime.Today.AddHours(9.8), ["redemarrer", "panne", "appeler"]);

    public static IReadOnlyList<Hygie.Coeur.Sauvegarde.ResumePc> Famille()
    {
        var maintenant = DateTime.Now;
        return
        [
            new(Environment.MachineName, "PC du salon", maintenant, Disques, true, maintenant.Date.AddHours(8.8), []),
            new("PC-EXEMPLE-2", "PC de Camille", maintenant.AddHours(-3), [new("C:", 11 * Go, 237 * Go)], true, maintenant.Date.AddDays(-1).AddHours(20), ["Windows Update"]) { Appel = "internet", AppelLe = maintenant.AddHours(-3) },
            new("PC-EXEMPLE-3", "Portable de Sacha", maintenant.AddDays(-2), [new("C:", 301 * Go, 476 * Go)], true, maintenant.Date.AddDays(-39), []),
        ];
    }

    public static IReadOnlyList<DisquePlein> Disques => [new("C:", 214 * Go, 476 * Go), new("D:", 76 * Go, 931 * Go)];

    public static IReadOnlyList<ExtensionNavigateur> Extensions()
    {
        ExtensionNavigateur Une(string nom, string navigateur, int jours, string acces, bool active = true, OrigineExtension origine = OrigineExtension.Boutique) =>
            new(navigateur, "Default", nom, nom, "1.0", active, DateTime.Today.AddDays(-jours), origine, acces, acces == "Toutes les pages");
        return
        [
            Une("Bloqueur de publicités", "Navigateur Libre", 410, "Toutes les pages"), Une("Coffre à mots de passe", "Navigateur Libre", 395, "Toutes les pages"),
            Une("Barre d'achats malins", "Navigateur Libre", 12, "Toutes les pages", origine: OrigineExtension.AutreProgramme),
            Une("Traduction rapide", "Navigateur Libre", 120, "Aucune page"), Une("Cours en vidéo", "Second navigateur", 260, "cours.exemple et 2 autres sites", active: false),
        ];
    }

    public static IReadOnlyList<SiteNotifiant> SitesNotifiants() =>
    [
        new("Navigateur Libre", "Default", "gros-lot.exemple", DateTime.Today.AddDays(-2)), new("Navigateur Libre", "Default", "alerte-pc.exemple", DateTime.Today.AddDays(-2)),
        new("Navigateur Libre", "Default", "messagerie.exemple", DateTime.Today.AddDays(-210)), new("Second navigateur", "Default", "agenda.exemple", DateTime.Today.AddDays(-388)),
    ];

    public static Hygie.Coeur.Securite.BilanArnaque Arnaque()
    {
        var hier = DateTime.Today.AddDays(-1);
        return new(Hygie.Coeur.Securite.Arnaque.Rediger(new()
        {
            Outils = [new("Assistance Exemple", true, hier, true, true)],
            Programmes = [("Assistance Exemple", hier), ("Navigateur Libre", hier)],
            Fichiers = [(@"C:\Users\moi\Downloads\assistance.exe", hier.AddHours(15.4), "aide-securite.exemple")],
            Sites = SitesNotifiants(),
        }, hier.AddDays(-2)), [], ["Assistance Exemple"]);
    }

    public static Hygie.Coeur.Depannage.RelevesAide Aide() => new()
    {
        Fiche = Fiche(),
        Plantages = [new("jeu-des-iles.exe", Hygie.Coeur.Entretien.NaturePlantage.Plantage, 4, DateTime.Today.AddHours(-3), "pilote-graphique.dll", null, "")],
        Programmes = [("Panneau Exemple 24.3", DateTime.Today.AddDays(-1)), ("Navigateur Libre 129.1", DateTime.Today.AddDays(-6))],
        Journal = [new(DateTime.Today.AddDays(-1), "demarrage", Gravite.Information, "Panneau Exemple se lance maintenant au démarrage")],
    };

    public static IReadOnlyList<Hygie.Coeur.Securite.CapteurWindows> Capteurs()
    {
        var maintenant = DateTime.Now;
        Hygie.Coeur.Securite.AccesCapteur Un(string nom, int heures, int minutes, bool enCours = false, bool bureau = true) => new(bureau ? $@"C:\Program Files\{nom}\{nom.Split(' ')[0].ToLowerInvariant()}.exe" : nom, nom, bureau,
            maintenant.AddHours(-heures).AddMinutes(-minutes), enCours ? null : maintenant.AddHours(-heures), enCours, true);
        return
        [
            new("webcam", "Caméra", true, true, [Un("Messagerie Claire", 26, 41), Un("Navigateur Libre", 190, 12)]),
            new("microphone", "Micro", true, true, [Un("Messagerie Claire", 0, 12, enCours: true), Un("Atelier Vidéo", 50, 95), Un("Navigateur Libre", 190, 12), Un("Dictaphone", 700, 3, bureau: false)]),
            new("location", "Position", false, false, []),
        ];
    }

    private static IEnumerable<ProgrammeVM> Programmes()
    {
        var aujourdhui = DateTime.Today;
        ProgrammeVM Un(string nom, string editeur, string version, int installe, long taille, int? ouvert, NiveauAvis niveau = NiveauAvis.Aucun, string avis = "")
        {
            var vm = new ProgrammeVM(new ProgrammeInstalle(nom, editeur, version, aujourdhui.AddDays(-installe), taille, null, "", PorteeInstallation.Machine, nom));
            vm.Completer(new UsageProgramme(ouvert is { } j ? aujourdhui.AddDays(-j) : null, taille), new Avis(niveau, avis, ""));
            return vm;
        }
        return
        [
            Un("Atelier Vidéo", "Studio Exemple", "9.4.1", 820, 3 * Go, 334, NiveauAvis.Conseille, "Pas ouvert depuis 11 mois"),
            Un("Bibliothèques communes 2022", "Exemple SA", "14.40", 400, 42 * Mo, null, NiveauAvis.Composant, "Composant"),
            Un("Carnet de notes", "Les Petits Outils", "2.8", 61, 88 * Mo, 1),
            Un("Dessin Libre", "Association Crayon", "6.1.2", 140, 640 * Mo, 12),
            Un("Grand Nettoyeur Pro", "Exemple SA", "11.0", 300, 210 * Mo, 95, NiveauAvis.PeutEtre, "Double emploi avec Hygie"),
            Un("Jeu des Îles", "Studio Lagon", "1.9", 610, 38 * Go, 426, NiveauAvis.Conseille, "Pas ouvert depuis 14 mois"),
            Un("Lecteur Photo", "Les Petits Outils", "5.2", 0, 190 * Mo, 0),
            Un("Messagerie Claire", "Coopérative Pli", "3.0.7", 210, 410 * Mo, 0),
            Un("Navigateur Libre", "Fondation Boussole", "129.1", 1, 560 * Mo, 0),
            Un("Suite Bureautique", "Fondation Plume", "25.2", 190, 1 * Go, 3),
            Un("Tableau de bord clavier", "Exemple SA", "1.4", 500, 14 * Go, 2),
        ];
    }

    private static ResultatEspace Disque()
    {
        (string Nom, double Go, int Fichiers)[] dossiers =
        [
            ("Vidéos", 312, 840), ("Jeux", 208, 61200), ("Photos", 146, 48300), ("Machines virtuelles", 82, 14), ("Musique", 41, 6100), ("Sauvegardes", 28, 2200),
            ("Documents", 14, 18400), ("Téléchargements", 11, 260), ("Projets", 7.5, 93000), ("Enregistrements", 3.1, 48), ("Livres", 1.6, 910), ("Polices", 0.4, 1300),
        ];
        PoidsType Type(string nom, double go, int fichiers, params string[] extensions) => new(nom, (long)(go * Go), fichiers, extensions);
        return new ResultatEspace(@"D:\", (long)(dossiers.Sum(d => d.Go) * Go), dossiers.Sum(d => d.Fichiers),
            dossiers.Select(d => new PoidsDossier(@"D:\" + d.Nom, (long)(d.Go * Go), d.Fichiers)).ToList(),
            [new(@"D:\Machines virtuelles\essai.vhdx", 46 * Go, DateTime.Today.AddDays(-30)), new(@"D:\Vidéos\Mariage\montage-final.mkv", 22 * Go, DateTime.Today.AddDays(-400))],
            [Type("Vidéos", 331, 910, ".mkv", ".mp4", ".mov"), Type("Données de jeux", 190, 41000, ".pak", ".bin"), Type("Images et photos", 144, 47900, ".jpg", ".raw")]);
    }
}
