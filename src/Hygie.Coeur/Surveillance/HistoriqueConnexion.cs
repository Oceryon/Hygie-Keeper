using System.Net.NetworkInformation;
using System.Text.Json;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Surveillance;

/// <summary>Une coupure passée.</summary>
/// <param name="Cause">Vide si personne ne l'a donnée : seule une antenne Starlink la connaît, et seulement pendant qu'Hygie tourne.</param>
/// <param name="Relais">Connexion qui a pris la suite ; vide, plus rien ne passait.</param>
/// <param name="Lieu">Un de ceux de <see cref="LieuPanne"/> ; vide si Hygie ne tournait pas, ou n'a pas eu le temps de regarder.</param>
public sealed record CoupurePassee(DateTime Debut, DateTime Fin, string Nom, string Cause = "", string Relais = "", string Lieu = "")
{
    public TimeSpan Duree => Fin - Debut;
}

/// <param name="Debut">Premier jour, première semaine ou premier mois de la tranche.</param>
public sealed record TrancheConnexion(DateTime Debut, int Nombre, TimeSpan Duree);

/// <summary>
/// Les coupures d'Internet, deux ans en arrière. Windows garde la trace de plus d'un an de passages, puis l'efface par
/// la fin : Hygie en recopie les coupures dans connexion.jsonl, avec la cause et le relais de celles qu'elle a vues.
/// </summary>
public static class HistoriqueConnexion
{
    private static readonly Lock Verrou = new();
    private static readonly TimeSpan Conservation = TimeSpan.FromDays(730);

    /// <summary>Au-delà, le PC était éteint ou débranché : Windows n'a simplement pas pu noter la fin.</summary>
    internal static readonly TimeSpan Plausible = TimeSpan.FromHours(12);

    /// <summary>Le temps de redémarrer une box ou de rebrancher un câble : la panne continue.</summary>
    private static readonly TimeSpan Rebranchement = TimeSpan.FromMinutes(15);

    /// <summary>Même coupure, vue par Windows et notée par Hygie : leurs heures peuvent différer d'un souffle.</summary>
    private static readonly TimeSpan Souffle = TimeSpan.FromSeconds(2);

    private static readonly JsonSerializerOptions EnClair = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Fichier { get; set; } = Path.Combine(Produit.Donnees, "connexion.jsonl");

    /// <summary>De la plus ancienne à la plus récente.</summary>
    public static IReadOnlyList<CoupurePassee> Lire()
    {
        lock (Verrou)
            return LireSansVerrou();
    }

    private static List<CoupurePassee> LireSansVerrou()
    {
        if (!File.Exists(Fichier))
            return [];
        return File.ReadAllLines(Fichier).Select(Interpreter).OfType<CoupurePassee>().OrderBy(c => c.Debut).ToList();
    }

    private static CoupurePassee? Interpreter(string ligne)
    {
        // Une ligne écrite avant que le lieu existe n'en dit rien.
        try { return JsonSerializer.Deserialize<CoupurePassee>(ligne) is { } c ? c with { Lieu = c.Lieu ?? "" } : null; }
        catch (JsonException) { return null; }
    }

    public static void Noter(CoupurePassee coupure) => Ajouter([coupure]);

    /// <summary>Complète avec tout ce que Windows a encore en mémoire, et rend l'ensemble.</summary>
    public static IReadOnlyList<CoupurePassee> Completer(IEnumerable<PassageReseau> passages)
    {
        var noms = NetworkInterface.GetAllNetworkInterfaces().GroupBy(c => JournalConnexions.Cle(c.Id)).ToDictionary(g => g.Key, g => g.First().Name);
        return Ajouter(Reconstituer(passages, carte => noms.GetValueOrDefault(carte, "Carte retirée depuis")));
    }

    /// <summary>
    /// Lit des mois de passages sans prendre les nuits pour des pannes : quand le PC s'éteint, la carte n'est plus
    /// reliée à rien ; en panne, elle le reste, sans Internet. Seul ce second cas ouvre une coupure.
    /// </summary>
    internal static List<CoupurePassee> Reconstituer(IEnumerable<PassageReseau> passages, Func<string, string> nom)
    {
        var fil = new FilDesCoupures();
        var avecInternet = new HashSet<string>();
        var liste = new List<CoupurePassee>();
        DateTime? debranchee = null;
        void Finir(CoupureCarte finie)
        {
            if (finie.Fin > finie.Debut)
                liste.Add(new(finie.Debut, finie.Fin, nom(finie.Carte), Relais: finie.Relais is { } r ? nom(r) : ""));
        }
        foreach (var p in passages)
        {
            // Une carte déjà connectée qui se connecte : le PC a redémarré sans que Windows note son arrêt.
            bool redemarre = p is { AvaitInternet: false, AInternet: true } && !avecInternet.Add(p.Carte);
            if (!p.AInternet)
                avecInternet.Remove(p.Carte);
            if (redemarre)
            {
                avecInternet.IntersectWith([p.Carte]);
                fil.Reprendre([]);
            }
            if (fil.EnCours is not { } c)
            {
                debranchee = null;
                fil.Suivre(p.Reliee || !p.AvaitInternet ? p : p with { AvaitInternet = false });
                continue;
            }
            if (p.Carte == c.Carte && !p.Reliee)
                debranchee ??= p.Quand;
            // Éteinte pendant la panne : passé ce délai, on ne sait plus rien de la suite. La coupure s'arrête à ce qui est sûr.
            else if ((debranchee ?? c.Debut) is var sure && p.Quand - sure > (debranchee is null ? Plausible : Rebranchement))
            {
                if (debranchee is not null)
                    Finir(new(c.Debut, sure, c.Carte, fil.Relais));
                fil.Reprendre(avecInternet);
                debranchee = null;
                continue;
            }
            if (fil.Suivre(p) is { } finie)
                Finir(finie);
        }
        return liste;
    }

    private static List<CoupurePassee> Ajouter(IReadOnlyList<CoupurePassee> nouvelles)
    {
        lock (Verrou)
        {
            var gardees = LireSansVerrou();
            var ensemble = Fusionner(gardees, nouvelles, DateTime.Now - Conservation);
            if (!ensemble.SequenceEqual(gardees))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Fichier)!);
                Hygie.Coeur.Systeme.DossierDonnees.EcrireLignes(Fichier + ".tmp", ensemble.Select(c => JsonSerializer.Serialize(c, EnClair)));
                File.Move(Fichier + ".tmp", Fichier, overwrite: true);
            }
            return ensemble;
        }
    }

    /// <summary>De deux récits de la même coupure, garde celui qui en sait le plus.</summary>
    internal static List<CoupurePassee> Fusionner(IEnumerable<CoupurePassee> gardees, IEnumerable<CoupurePassee> nouvelles, DateTime depuis)
    {
        var ensemble = new List<CoupurePassee>();
        // À savoir égal, ce qui était déjà écrit l'emporte : le tri est stable.
        foreach (var c in gardees.Concat(nouvelles).Where(c => c.Debut >= depuis).OrderBy(c => c.Debut))
            if (ensemble.Count == 0 || c.Debut - ensemble[^1].Debut > Souffle)
                ensemble.Add(c);
            else if (Savoir(c) > Savoir(ensemble[^1]))
                ensemble[^1] = c;
        return ensemble;
    }

    // Une ligne sans relais ni cause vient du journal de Windows ; celle d'Hygie porte le vrai nom du réseau.
    private static int Savoir(CoupurePassee c) => (c.Cause.Length > 0 ? 4 : 0) + (c.Lieu.Length > 0 ? 2 : 0) + (c.Relais.StartsWith('«') ? 1 : 0);

    /// <summary>Tranches de même longueur, vides comprises, de la plus ancienne à celle d'aujourd'hui.</summary>
    public static IReadOnlyList<TrancheConnexion> Trancher(IReadOnlyList<CoupurePassee> coupures, IReadOnlyList<DateTime> debuts) =>
        debuts.Select((debut, i) =>
        {
            var dedans = coupures.Where(c => c.Debut >= debut && (i + 1 == debuts.Count || c.Debut < debuts[i + 1])).ToList();
            return new TrancheConnexion(debut, dedans.Count, Total(dedans));
        }).ToList();

    /// <summary>« Causes données par l'antenne : obstacle (12), pas de satellite (3). » ; vide si aucune n'est connue.</summary>
    public static string Causes(IEnumerable<CoupurePassee> coupures)
    {
        var causes = coupures.Where(c => c.Cause.Length > 0).GroupBy(c => c.Cause).OrderByDescending(g => g.Count()).ToList();
        return causes.Count == 0 ? "" : $"Causes données par l'antenne : {string.Join(", ", causes.Select(g => $"{g.Key} ({g.Count()})"))}.";
    }

    /// <summary>« Où : ligne ou fournisseur (8), Wi-Fi (2), inconnu (1). » ; vide si aucun lieu n'est connu.</summary>
    public static string Lieux(IReadOnlyList<CoupurePassee> coupures)
    {
        var connus = coupures.Where(c => c.Lieu.Length > 0).GroupBy(c => c.Lieu).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} ({g.Count()})").ToList();
        int inconnus = coupures.Count(c => c.Lieu.Length == 0);
        return connus.Count == 0 ? "" : $"Où : {string.Join(", ", connus)}{(inconnus > 0 ? $", inconnu ({inconnus})" : "")}.";
    }

    /// <summary>De quoi coller dans une réclamation au fournisseur : la période, le total, puis chaque coupure à la seconde.</summary>
    public static string Releve(IReadOnlyList<CoupurePassee> coupures, DateTime debut, DateTime fin)
    {
        var lignes = new List<string> { $"Coupures d'Internet du {debut:dd/MM/yyyy} au {fin:dd/MM/yyyy}" };
        if (coupures.Count == 0)
            lignes.Add("Aucune.");
        else
        {
            var longue = coupures.MaxBy(c => c.Duree)!;
            lignes.Add($"{Mots.Nombre(coupures.Count, "coupure")}, {Supervision.SondeCoupures.Precise(Total(coupures))} au total. La plus longue : {Supervision.SondeCoupures.Precise(longue.Duree)}, le {longue.Debut:dd/MM/yyyy à HH:mm}.");
            if (Causes(coupures) is { Length: > 0 } causes)
                lignes.Add(causes);
            if (Lieux(coupures) is { Length: > 0 } lieux)
                lignes.Add(lieux);
            lignes.Add("");
            lignes.AddRange(coupures.OrderBy(c => c.Debut).Select(c => $"{c.Debut:dd/MM/yyyy HH:mm:ss} à {c.Fin:HH:mm:ss}, {Supervision.SondeCoupures.Precise(c.Duree)}{(c.Lieu.Length > 0 ? $", {c.Lieu}" : "")}{(c.Cause.Length > 0 ? $", {c.Cause}" : "")}"));
        }
        lignes.Add("");
        lignes.Add("Heures relevées par Windows sur ce PC : la carte réseau était branchée, Internet ne répondait plus.");
        if (coupures.Any(c => c.Lieu == LieuPanne.Ligne))
            lignes.Add("« Ligne ou fournisseur » : pendant la coupure, la box répondait à ce PC. La panne était donc après elle.");
        return string.Join(Environment.NewLine, lignes);
    }

    public static TimeSpan Total(IEnumerable<CoupurePassee> coupures) => TimeSpan.FromTicks(coupures.Sum(c => c.Duree.Ticks));
}
