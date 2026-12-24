using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Suggestions;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Supervision;

/// <param name="Page">Page d'Hygie où agir ; vide s'il n'y en a pas.</param>
public sealed record LigneBilan(string Titre, string Detail = "", Gravite Gravite = Gravite.Information, string Page = "");

public sealed record PartieBilan(string Titre, IReadOnlyList<LigneBilan> Lignes);

/// <summary>
/// Une semaine en quelques lignes : ce qui mérite un regard, ce qui a changé, ce qu'Hygie a fait. Tout vient de ce qui est
/// déjà noté sur ce PC ; ni note ni score, qui ne diraient rien de ce qu'il faut faire.
/// </summary>
public static class BilanSemaine
{
    private const int NomsCites = 6, LignesParVeilleur = 3;

    public static DateTime Lundi(DateTime jour) => jour.Date.AddDays(-(((int)jour.DayOfWeek + 6) % 7));

    public static IReadOnlyList<PartieBilan> Etablir(DateTime lundi, IEnumerable<Evenement> evenements, IEnumerable<EntreeHistorique> nettoyages,
        IEnumerable<CoupurePassee> coupures, IReadOnlyList<Releve> releves)
    {
        var fin = lundi.AddDays(7);
        bool Dedans(DateTime d) => d >= lundi && d < fin;
        var semaine = evenements.Where(e => Dedans(e.Date)).OrderBy(e => e.Date).ToList();
        return Remplies(
            new("À regarder", ARegarder(semaine).ToList()),
            new("Ce qui a changé", Changements(semaine).ToList()),
            new("Connexion", Connexion(coupures.Where(c => Dedans(c.Debut)).ToList()).ToList()),
            new("Disque système", Disque(releves, lundi, fin).ToList()),
            new("Ce qu'Hygie a fait", Hygie(semaine, nettoyages.Where(n => Dedans(n.Date)).ToList()).ToList()));
    }

    internal static IReadOnlyList<PartieBilan> Remplies(params PartieBilan[] parties) => parties.Where(p => p.Lignes.Count > 0).ToList();

    // Ceux-là ont leur partie à eux.
    private static readonly string[] Ailleurs = ["programmes", "internet", "gonflement"];

    internal static IEnumerable<LigneBilan> ARegarder(IReadOnlyList<Evenement> semaine)
    {
        var noms = CatalogueSupervision.Tous.ToDictionary(v => v.Id);
        foreach (var groupe in semaine.Where(e => e.Gravite != Gravite.Information && !Ailleurs.Contains(e.Veilleur)).GroupBy(e => e.Veilleur)
            .OrderByDescending(g => g.Max(e => e.Gravite)).ThenBy(g => g.Max(e => e.Date)))
        {
            var veilleur = noms.GetValueOrDefault(groupe.Key);
            var titres = groupe.GroupBy(e => e.Titre).ToList();
            // Une alerte ne se fond jamais dans un total.
            var seuls = titres.Where(t => titres.Count <= LignesParVeilleur || t.Any(e => e.Gravite == Gravite.Alerte)).ToList();
            foreach (var t in seuls)
                yield return new(t.Key, $"{Quand(t.ToList())}. {t.Last().Detail}".Trim(), t.Max(e => e.Gravite), veilleur?.Page ?? "");
            var reste = titres.Except(seuls).ToList();
            if (reste.Count > 0)
                yield return new($"{veilleur?.Nom ?? groupe.Key} : {Mots.Nombre(reste.Count, "signalement")}", Citer(reste.Select(t => t.Key).ToList()), Gravite.Attention, veilleur?.Page ?? "");
        }
    }

    private static string Quand(IReadOnlyList<Evenement> vus) => vus.Count == 1
        ? Majuscule(vus[0].Date.ToString("dddd d à HH:mm", Francais)) : $"{vus.Count} fois, la dernière {vus[^1].Date.ToString("dddd d à HH:mm", Francais)}";

    internal static IEnumerable<LigneBilan> Changements(IReadOnlyList<Evenement> semaine)
    {
        var arrives = Noms(semaine, "programmes", "Installé : ");
        var partis = Noms(semaine, "programmes", "Désinstallé : ");
        // « Outil 1.2 » retiré et « Outil 1.3 » posé la même semaine : une mise à jour, quoi qu'en dise l'installateur.
        var remplaces = arrives.Where(a => partis.Any(p => Releves.AVersionPres(a, p))).ToList();
        var majs = Noms(semaine, "programmes", "Mis à jour : ").Concat(remplaces.Select(Releves.SansVersion));
        foreach (var (verbe, noms) in new[]
        {
            ("programme installé", arrives.Except(remplaces)),
            ("programme désinstallé", partis.Where(p => !remplaces.Any(r => Releves.AVersionPres(p, r)))),
            ("programme mis à jour", majs),
            ("logiciel débarrassé de ses failles connues", Noms(semaine, "failles", "", CatalogueSupervision.PlusDeFaille)),
            ("mise à jour de Windows posée", Noms(semaine, "misesajour", "Mise à jour posée : ")),
            ("nouvelle version de Windows ou d'un pilote", Noms(semaine, "versions", "", " : nouvelle version")),
        })
        {
            var liste = noms.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
            if (liste.Count > 0)
                yield return new(Mots.Nombre(liste.Count, verbe, verbe switch
                {
                    "programme mis à jour" => "programmes mis à jour",
                    "logiciel débarrassé de ses failles connues" => "logiciels débarrassés de leurs failles connues",
                    "mise à jour de Windows posée" => "mises à jour de Windows posées",
                    "nouvelle version de Windows ou d'un pilote" => "nouvelles versions de Windows ou de pilotes",
                    _ => null,
                }), Citer(liste));
        }
    }

    private static List<string> Noms(IEnumerable<Evenement> semaine, string veilleur, string avant, string apres = "") =>
        semaine.Where(e => e.Veilleur == veilleur && e.Titre.StartsWith(avant, StringComparison.Ordinal) && e.Titre.EndsWith(apres, StringComparison.Ordinal))
            .Select(e => e.Titre[avant.Length..^apres.Length]).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    internal static IEnumerable<LigneBilan> Connexion(IReadOnlyList<CoupurePassee> coupures)
    {
        if (coupures.Count == 0)
            yield break;
        var longue = coupures.MaxBy(c => c.Duree)!;
        yield return new($"{Mots.Nombre(coupures.Count, "coupure")} d'Internet, {SondeCoupures.Precise(HistoriqueConnexion.Total(coupures))} au total",
            (coupures.Count == 1 ? $"{Majuscule(longue.Debut.ToString("dddd d à HH:mm", Francais))}." : $"La plus longue : {SondeCoupures.Precise(longue.Duree)}, {longue.Debut.ToString("dddd d à HH:mm", Francais)}.")
            + (HistoriqueConnexion.Causes(coupures) is { Length: > 0 } causes ? $" {causes}" : "")
            + (HistoriqueConnexion.Lieux(coupures) is { Length: > 0 } lieux ? $" {lieux}" : ""));
    }

    internal static IEnumerable<LigneBilan> Disque(IReadOnlyList<Releve> releves, DateTime lundi, DateTime fin)
    {
        // Le relevé le plus proche de chaque bout, à droits égaux, et assez d'écart pour que la comparaison dise quelque chose.
        var (debut, dernier) = releves.GroupBy(r => r.Eleve).Select(g => (
                Debut: g.Where(r => (r.Date - lundi).Duration() < TimeSpan.FromDays(3)).MinBy(r => (r.Date - lundi).Duration()),
                Fin: g.Where(r => r.Date < fin.AddDays(1)).MaxBy(r => r.Date)))
            .Where(p => p.Fin?.Date - p.Debut?.Date >= TimeSpan.FromDays(2)).OrderByDescending(p => p.Fin!.Date - p.Debut!.Date).FirstOrDefault();
        if (debut is null || dernier is null)
            yield break;
        foreach (var c in RelevesEspace.Ecarts(debut, dernier.Tailles, RelevesEspace.GainMinimal).Take(5))
            yield return new($"{Path.GetFileName(c.Dossier)} : {(c.Gain > 0 ? "+" : "-")} {FormatTaille.Texte(Math.Abs(c.Gain))}",
                $"{(c.Avant == 0 ? "Absent" : FormatTaille.Texte(c.Avant))} le {debut.Date:dd/MM}, {(c.Maintenant == 0 ? "disparu" : FormatTaille.Texte(c.Maintenant))} le {dernier.Date:dd/MM}. {c.Dossier}", Page: "Espace disque");
    }

    internal static IEnumerable<LigneBilan> Hygie(IReadOnlyList<Evenement> semaine, IReadOnlyList<EntreeHistorique> nettoyages)
    {
        if (nettoyages.Count > 0)
            yield return new($"{Mots.Nombre(nettoyages.Count, "nettoyage")}, {FormatTaille.Texte(nettoyages.Sum(n => n.Octets))} libérés",
                string.Join(", ", nettoyages.GroupBy(n => n.Origine).Select(g => g.Count() == 1 ? g.Key : $"{g.Key} ({g.Count()})")) + ".", Page: "Historique");
        if (semaine.Count > 0)
            yield return new($"{Mots.Nombre(semaine.Count, "événement noté", "événements notés")} par la supervision", $"Dont {Mots.Nombre(semaine.Count(e => e.Gravite != Gravite.Information), "à regarder", "à regarder")}.");
    }

    /// <summary>« Nouvelle tâche planifiée : A, B, C et 4 autres. » : ce que tous répètent ne se lit qu'une fois.</summary>
    internal static string Citer(IReadOnlyList<string> liste)
    {
        int commun = liste.Count < 2 ? 0 : Enumerable.Range(0, liste.Min(n => n.Length)).TakeWhile(i => liste.All(n => n[i] == liste[0][i])).Count();
        commun = commun == 0 ? 0 : liste[0].LastIndexOf(' ', commun - 1) + 1;
        return liste[0][..commun] + string.Join(", ", liste.Take(NomsCites).Select(n => n[commun..])) + (liste.Count > NomsCites ? $" et {Mots.Nombre(liste.Count - NomsCites, "autre")}." : ".");
    }

    private static string Majuscule(string texte) => texte.Length == 0 ? texte : char.ToUpper(texte[0], Francais) + texte[1..];

    internal static readonly System.Globalization.CultureInfo Francais = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
}
