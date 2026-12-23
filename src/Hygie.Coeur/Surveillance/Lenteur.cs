using System.Diagnostics;
using System.Runtime.InteropServices;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Supervision;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Surveillance;

/// <param name="Cpu">Part du processeur entier, en moyenne.</param>
/// <param name="Debit">Octets lus et écrits par seconde.</param>
/// <param name="Description">Le nom que le programme se donne ; celui de son fichier s'il n'en a pas.</param>
public sealed record ProgrammeObserve(string Nom, string Description, double Cpu, double Debit, long Memoire, double Graphique, string? Chemin);

/// <param name="Nom">Le numéro que Windows lui donne, suivi de ses lettres : « 0 C: ».</param>
/// <param name="Occupation">Part du temps où il travaille.</param>
/// <param name="Attente">Temps moyen d'une lecture ou d'une écriture, en millisecondes.</param>
public sealed record DisqueObserve(string Nom, double Occupation, double Attente)
{
    public string Lettres => string.Join(" ", Nom.Split(' ').Skip(1)) is { Length: > 0 } l ? l : $"numéro {Nom}";
}

/// <summary>Trente secondes de la vie du PC, en moyennes.</summary>
public sealed record ObservationLenteur
{
    public double Cpu { get; init; }
    public int Coeurs { get; init; } = Environment.ProcessorCount;
    public long Memoire { get; init; }
    public double MemoireLibre { get; init; } = 100;

    /// <summary>Pages relues sur le disque par seconde, faute de place en mémoire.</summary>
    public double PagesRelues { get; init; }

    /// <summary>Vitesse du processeur rapportée à celle que son fabricant annonce ; nulle si Windows ne la donne pas.</summary>
    public double? Vitesse { get; init; }

    /// <summary>Part du processeur prise par les pilotes, qu'aucun programme ne montre.</summary>
    public double Pilotes { get; init; }
    public IReadOnlyList<ProgrammeObserve> Programmes { get; init; } = [];
    public IReadOnlyList<DisqueObserve> Disques { get; init; } = [];
    public IReadOnlyList<SanteDisque> Sante { get; init; } = [];
    public IReadOnlyList<DisquePlein> Pleins { get; init; } = [];

    /// <summary>Titres des fenêtres que Windows tient pour bloquées.</summary>
    public IReadOnlyList<string> Figees { get; init; } = [];
    public bool Economie { get; init; }
}

/// <param name="Conseil">Quoi faire ; vide s'il n'y a rien à faire.</param>
/// <param name="Page">Où le faire dans Hygie ; vide si ce n'est pas dans Hygie.</param>
public sealed record CauseLenteur(string Titre, string Detail, string Conseil, Niveau Niveau, string Page = "", string? Chemin = null);

/// <summary>
/// « Pourquoi c'est lent, là ? » : observer une demi-minute, puis nommer le coupable. Une cause n'est dite que si une mesure
/// la montre ; quand rien ne dépasse, on le dit aussi, plutôt que d'inventer un réglage à changer.
/// </summary>
public static class Lenteur
{
    public const int Secondes = 30;

    public static async Task<ObservationLenteur> ObserverAsync(IProgress<int>? avance, CancellationToken jeton)
    {
        using var compteurs = new CompteursWindows();
        ChargeGraphique? graphique = null;
        try { graphique = new(); }
        // Pas de mesure de la carte graphique sur ce PC : le reste se mesure quand même.
        catch (InvalidOperationException) { }
        using var _ = graphique;
        var moniteur = new Moniteur();
        moniteur.Mesurer();
        var debut = TableProcessus.Lire().ToDictionary(p => (p.Id, p.Creation));
        long depart = Stopwatch.GetTimestamp();
        List<double> cpu = [], libre = [], relues = [], vitesse = [], pilotes = [];
        var disques = new Dictionary<string, List<(double Repos, double Attente)>>();
        var parts = new Dictionary<int, double>();
        var figees = new Dictionary<string, int>();
        for (int i = 1; i <= Secondes; i++)
        {
            await Task.Delay(1000, jeton);
            var etat = moniteur.Mesurer();
            cpu.Add(etat.Cpu);
            libre.Add(etat.MemoireTotale == 0 ? 100 : 100.0 * (etat.MemoireTotale - etat.MemoireUtilisee) / etat.MemoireTotale);
            compteurs.Relever();
            relues.Add(compteurs.Total(CompteursWindows.PagesRelues) ?? 0);
            // Au repos, un processeur ralentit exprès : sa vitesse ne compte que lorsqu'on lui demande quelque chose.
            if (etat.Cpu > 40 && compteurs.Total(CompteursWindows.Vitesse) is { } v)
                vitesse.Add(v);
            pilotes.Add((compteurs.Total(CompteursWindows.Differes) ?? 0) + (compteurs.Total(CompteursWindows.Interruptions) ?? 0));
            var attentes = compteurs.ParNom(CompteursWindows.Attente);
            foreach (var (nom, repos) in compteurs.ParNom(CompteursWindows.Repos))
                (disques.TryGetValue(nom, out var l) ? l : disques[nom] = []).Add((repos, attentes.GetValueOrDefault(nom)));
            foreach (var (id, part) in graphique?.Lire() ?? new Dictionary<int, double>())
                parts[id] = parts.GetValueOrDefault(id) + part / Secondes;
            foreach (var titre in FenetresFigees())
                figees[titre] = figees.GetValueOrDefault(titre) + 1;
            avance?.Report(i);
        }
        double ecoule = Stopwatch.GetElapsedTime(depart).TotalSeconds;
        var identites = new IdentitesProgrammes();
        var programmes = TableProcessus.Lire().Select(p =>
            {
                debut.TryGetValue((p.Id, p.Creation), out var avant);
                return (Vu: p, Cpu: (p.Cpu - (avant?.Cpu ?? TimeSpan.Zero)).TotalSeconds / ecoule / Environment.ProcessorCount * 100,
                    Debit: (p.Lu + p.Ecrit - (avant?.Lu ?? 0) - (avant?.Ecrit ?? 0)) / ecoule, Graphique: parts.GetValueOrDefault(p.Id));
            })
            .GroupBy(p => p.Vu.Nom, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Nom: g.Key, Cpu: Math.Max(0, g.Sum(p => p.Cpu)), Debit: Math.Max(0, g.Sum(p => p.Debit)), Memoire: g.Sum(p => p.Vu.MemoirePrivee), Graphique: g.Max(p => p.Graphique), g.First().Vu.Id))
            .ToList();
        // Seuls ceux qui comptent sont nommés : lire l'identité de trois cents processus prendrait plus longtemps que la mesure.
        var retenus = programmes.OrderByDescending(p => p.Cpu).Take(6).Concat(programmes.OrderByDescending(p => p.Debit).Take(4))
            .Concat(programmes.OrderByDescending(p => p.Memoire).Take(4)).Concat(programmes.OrderByDescending(p => p.Graphique).Take(2)).DistinctBy(p => p.Nom)
            .Select(p => identites.Lire(new(p.Nom, p.Cpu, p.Memoire, 1, p.Id)) is var i ? new ProgrammeObserve(p.Nom, i.Description, p.Cpu, p.Debit, p.Memoire, p.Graphique, i.Chemin) : null!).ToList();
        IReadOnlyList<SanteDisque> sante = [];
        try { sante = SanteDisques.Lire(); }
        catch (Exception e) when (ErreurWindows.Est(e)) { Suivi.NoterErreur("lenteur", e); }
        var systeme = Path.GetPathRoot(Environment.SystemDirectory)![..2];
        return new()
        {
            Cpu = cpu.Average(), Memoire = moniteur.Mesurer().MemoireTotale, MemoireLibre = libre.Average(), PagesRelues = relues.Average(),
            // Trop peu de secondes chargées pour en juger.
            Vitesse = vitesse.Count >= 5 ? vitesse.Average() : null,
            Pilotes = pilotes.Average(), Programmes = retenus,
            Disques = disques.Select(d => new DisqueObserve(d.Key, 100 - d.Value.Average(m => Math.Min(100, m.Repos)), d.Value.Average(m => m.Attente) * 1000)).OrderByDescending(d => d.Occupation).ToList(),
            Sante = sante,
            Pleins = DisquesPleins.Chercher(5).Where(d => d.Nom.StartsWith(systeme, StringComparison.OrdinalIgnoreCase)).ToList(),
            // Une fenêtre qui charge se fige un instant ; plusieurs secondes de suite, elle est bloquée.
            Figees = figees.Where(f => f.Value >= 5).Select(f => f.Key).ToList(),
            Economie = GetSystemPowerStatus(out var courant) && courant.EconomieActive == 1,
        };
    }

    // --- Juger ---

    private const double Mo = 1 << 20;

    /// <summary>Les causes, la plus lourde d'abord ; vide si rien ne dépasse.</summary>
    public static IReadOnlyList<CauseLenteur> Juger(ObservationLenteur o)
    {
        var causes = new List<CauseLenteur>();
        foreach (var titre in o.Figees)
            causes.Add(new($"« {titre} » est bloqué", "Windows attend une réponse de cette fenêtre depuis plusieurs secondes. Le PC, lui, continue.",
                "Laisse-lui une minute : il travaille peut-être. Sinon, ferme-le par le Gestionnaire des tâches ; ce qui n'était pas enregistré est perdu.", Niveau.Alerte));

        foreach (var d in o.Sante.Where(d => d.Alerte))
            causes.Add(new($"Le disque {d.Nom} est en mauvaise santé", $"Windows le dit : {d.Sante.ToLowerInvariant()}. Un disque qui fatigue relit plusieurs fois avant de rendre un fichier.",
                "Copie d'abord ce à quoi tu tiens, puis remplace-le.", Niveau.Alerte, "Sauvegarde"));

        if (o.Cpu >= 75)
            causes.AddRange(Coupables(o));
        // Un programme qui n'utilise qu'un cœur ne ralentit que lui-même, sauf sur un petit processeur.
        else if (o.Programmes.FirstOrDefault(p => p.Cpu * o.Coeurs >= 90) is { } seul)
            causes.Add(new($"{seul.Description} travaille sans arrêt", $"Il occupe {seul.Cpu * o.Coeurs / 100:N1} des {o.Coeurs} cœurs du processeur ; le reste du PC est libre.",
                Particulier(seul.Nom) ?? "S'il est lent, c'est lui, pas le PC. S'il n'est pas censé travailler, ferme-le et rouvre-le.", Niveau.Information, Chemin: seul.Chemin));

        if (o.MemoireLibre < 12 && o.PagesRelues > 100 || o.MemoireLibre < 5)
        {
            var gros = o.Programmes.OrderByDescending(p => p.Memoire).Take(3).ToList();
            causes.Add(new("La mémoire est pleine", $"Il ne reste que {o.MemoireLibre:N0} % des {FormatTaille.Texte(o.Memoire)}" + (o.PagesRelues > 100 ? ", et Windows relit sans cesse sur le disque ce qu'il n'a pas pu garder" : "") + "."
                + (gros.Count == 0 ? "" : $" Les plus gros : {string.Join(", ", gros.Select(p => $"{p.Description} ({FormatTaille.Texte(p.Memoire)})"))}."),
                $"Ferme {(gros.Count == 0 ? "ce dont tu ne te sers pas" : gros[0].Description)}, ou des onglets du navigateur. Si c'est chaque jour ainsi, une barrette de plus change vraiment les choses.", Niveau.Alerte, "Supervision › En direct"));
        }

        foreach (var d in o.Disques.Where(d => d.Occupation >= 80 || d.Attente >= 60 && d.Occupation >= 30))
            causes.Add(Disque(d, o));

        if (o.Vitesse is < 65 and { } vitesse)
            causes.Add(o.Economie
                ? new("L'économie d'énergie bride le processeur", $"Il tourne à {vitesse:N0} % de sa vitesse annoncée, alors qu'il a du travail.", "Branche le PC, ou coupe l'économie d'énergie dans les paramètres rapides de Windows.", Niveau.Alerte, "Optimisation › Veille")
                : new("Le processeur ralentit", $"Il tourne à {vitesse:N0} % de sa vitesse annoncée, alors qu'il a du travail. C'est ce qu'il fait quand il a trop chaud, ou quand un portable manque de courant.",
                    "Écoute les ventilateurs, dégage les aérations, dépoussière. Sur un portable, essaie avec son chargeur d'origine.", Niveau.Alerte));

        foreach (var d in o.Sante.Where(d => d.Temperature is { } t && t >= (d.Limite ?? 70)))
            causes.Add(new($"Le disque {d.Nom} a trop chaud", $"{d.Temperature} °C{(d.Limite is { } l ? $", sa limite est de {l} °C" : "")} : il ralentit pour se protéger.", "Aère le boîtier, ou pose un dissipateur sur ce disque.", Niveau.Alerte, "Supervision › En direct"));

        if (o.Pilotes >= 10)
            causes.Add(new("Un pilote occupe le processeur", $"{o.Pilotes:N0} % du processeur part dans les pilotes, qu'aucun programme ne montre. Le son qui craque et la souris qui saute viennent souvent de là.",
                "Débranche un à un les appareils USB, puis mets à jour les pilotes du réseau et du son.", Niveau.Alerte, "Mises à jour › Pilotes"));

        if (o.Programmes.MaxBy(p => p.Graphique) is { Graphique: >= 85 } g)
            causes.Add(new($"{g.Description} occupe la carte graphique", $"{g.Graphique:N0} % en moyenne. Normal pour un jeu ou un montage vidéo.", "Si ce programme n'est qu'en fond, ferme-le : les autres fenêtres attendent leur tour.", Niveau.Information, Chemin: g.Chemin));

        foreach (var d in o.Pleins)
            causes.Add(new($"Le disque de Windows est presque plein", $"Il reste {FormatTaille.Texte(d.Libre)} sur {FormatTaille.Texte(d.Total)}. Windows n'a plus la place de travailler, ni de se mettre à jour.", "Commence par le nettoyage.", Niveau.Alerte, "Nettoyage"));

        return causes.OrderByDescending(c => c.Niveau == Niveau.Alerte).ToList();
    }

    private static IEnumerable<CauseLenteur> Coupables(ObservationLenteur o)
    {
        // Ceux qui pèsent vraiment : au moins un quart de ce qui est consommé.
        var lourds = o.Programmes.Where(p => p.Cpu >= o.Cpu / 4).OrderByDescending(p => p.Cpu).Take(3).ToList();
        if (lourds.Count == 0)
            return [new("Le processeur est occupé par beaucoup de programmes à la fois", $"{o.Cpu:N0} % en moyenne, sans qu'aucun ne domine. Les premiers : {string.Join(", ", o.Programmes.OrderByDescending(p => p.Cpu).Take(3).Select(p => $"{p.Description} ({p.Cpu:N0} %)"))}.",
                "Ferme ce dont tu ne te sers pas, et regarde ce qui se lance avec Windows.", Niveau.Alerte, "Démarrage")];
        return lourds.Select(p => new CauseLenteur($"{p.Description} occupe le processeur", $"{p.Cpu:N0} % à lui seul, sur {o.Cpu:N0} % utilisés.",
            Particulier(p.Nom) ?? "S'il travaille pour toi (jeu, vidéo, compression), attends la fin. Sinon, ferme-le et rouvre-le.", Niveau.Alerte, Chemin: p.Chemin));
    }

    private static CauseLenteur Disque(DisqueObserve d, ObservationLenteur o)
    {
        var premier = o.Programmes.MaxBy(p => p.Debit);
        double debit = o.Programmes.Sum(p => p.Debit);
        var mesure = $"Occupé {d.Occupation:N0} % du temps, {d.Attente:N0} ms d'attente à chaque lecture ou écriture.";
        // Beaucoup d'attente pour presque rien de lu : ce n'est pas la charge, c'est le disque.
        if (d.Attente >= 60 && debit < 5 * Mo)
            return new($"Le disque {d.Lettres} répond mal", $"{mesure} Il n'a pourtant presque rien à faire.",
                "Un disque dur à plateaux vieillissant se comporte ainsi. Vérifie que ta sauvegarde est à jour et regarde sa santé ; passer à un SSD transforme un PC.", Niveau.Alerte, "Supervision › En direct");
        return new($"Le disque {d.Lettres} est débordé", mesure + (premier is { Debit: > 1 * Mo } p ? $" Le plus gourmand : {p.Description}, {FormatTaille.Texte((long)p.Debit)} par seconde." : ""),
            (premier is { Debit: > 1 * Mo } ? Particulier(premier.Nom) : null) ?? "Laisse finir ce qui copie ou s'installe. Si c'est ainsi chaque jour sur un disque dur à plateaux, un SSD change tout.", Niveau.Alerte, Chemin: premier?.Chemin);
    }

    /// <summary>Ceux qu'on accuse souvent à tort, ou qu'il ne faut pas fermer ; nul pour les autres.</summary>
    internal static string? Particulier(string processus) => processus.ToLowerInvariant() switch
    {
        "msmpeng" or "mpdefendercoreservice" => "C'est l'antivirus de Windows, en pleine analyse : elle finit seule, en général en moins d'une heure. Il ne faut pas l'arrêter.",
        "tiworker" or "trustedinstaller" or "wuauclt" or "usoclient" or "mousocoreworker" => "Windows installe une mise à jour. Laisse-le finir sans éteindre, puis redémarre.",
        "searchindexer" or "searchprotocolhost" or "searchfilterhost" => "Windows range tes fichiers pour la recherche. Cela arrive après beaucoup de copies, et s'arrête tout seul.",
        "ngen" or "mscorsvw" => "Windows prépare des programmes après une mise à jour de .NET. Quelques minutes, une fois.",
        "onedrive" or "dropbox" or "googledrivefs" => "Il synchronise tes fichiers. Tu peux le mettre en pause depuis son icône, près de l'horloge.",
        "wmiprvse" => "Un programme interroge Windows sans arrêt, souvent un outil du fabricant du PC. Redémarrer règle la plupart des cas ; sinon, cherche-le dans l'onglet Démarrage de la page Programmes.",
        "system" or "registry" => "C'est Windows lui-même, le plus souvent pour un pilote. Redémarre ; si cela revient, mets les pilotes à jour.",
        "memory compression" or "memcompression" => "Windows tasse la mémoire, faute de place : ferme de gros programmes.",
        "dwm" => "Il dessine les fenêtres. Trop occupé, c'est souvent le pilote graphique : mets-le à jour.",
        "hygie" => "C'est Hygie elle-même : une analyse ou une sauvegarde est en cours.",
        _ => null,
    };

    /// <summary>Ce qui a été regardé, en une ligne : « rien ne dépasse » n'a de valeur qu'avec les chiffres.</summary>
    public static string Resume(ObservationLenteur o) => $"Processeur {o.Cpu:N0} %, mémoire libre {o.MemoireLibre:N0} %"
        + (o.Disques.Count == 0 ? "" : $", disque le plus occupé {o.Disques[0].Lettres} à {o.Disques[0].Occupation:N0} %") + $", en moyenne sur {Secondes} secondes.";

    // --- Fenêtres et courant ---

    private static List<string> FenetresFigees()
    {
        var titres = new List<string>();
        EnumWindows((fenetre, _) =>
        {
            if (IsWindowVisible(fenetre) && IsHungAppWindow(fenetre))
            {
                var titre = new char[256];
                // Windows garde ce titre de côté : le demander à une fenêtre bloquée n'attend pas sa réponse.
                if (InternalGetWindowText(fenetre, titre, titre.Length) is > 0 and var n)
                    titres.Add(new string(titre, 0, n));
            }
            return true;
        }, IntPtr.Zero);
        return titres;
    }

    private delegate bool ParFenetre(IntPtr fenetre, IntPtr donnee);

    [StructLayout(LayoutKind.Sequential)]
    private struct Courant { public byte Secteur, Batterie, Pourcentage, EconomieActive; public int Restant, Total; }

    [DllImport("user32.dll")] private static extern bool EnumWindows(ParFenetre parFenetre, IntPtr donnee);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr fenetre);
    [DllImport("user32.dll")] private static extern bool IsHungAppWindow(IntPtr fenetre);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int InternalGetWindowText(IntPtr fenetre, char[] titre, int taille);
    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out Courant courant);
}
