using Hygie.Coeur.Entretien;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Suggestions;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Supervision;

/// <summary>Tout ce dont le rapport se sert, déjà noté sur ce PC.</summary>
/// <param name="Disques">Place libre du moment ; vide pour un mois passé.</param>
/// <param name="Verification">Le dernier « Tout vérifier » : c'est de lui que vient la chose à faire.</param>
public sealed record SourcesRapport(IReadOnlyList<Evenement> Evenements, IReadOnlyList<EntreeHistorique> Nettoyages, IReadOnlyList<CoupurePassee> Coupures,
    IReadOnlyList<Releve> Releves, IReadOnlyList<Plantage> Plantages, IReadOnlyList<DisquePlein> Disques, IReadOnlyList<ReglageSauvegarde> Sauvegardes, DerniereVerification? Verification);

/// <summary>
/// Le mois du PC sur une page : la place, les logiciels, les pannes, les sauvegardes, et la seule chose à faire s'il y en a
/// une. Une seule, exprès : une liste de dix conseils n'est suivie par personne.
/// </summary>
/// <param name="AFaire">Nulle quand rien ne presse, ou pour un mois trop ancien pour que la question ait un sens.</param>
public sealed record RapportMois(DateTime Mois, LigneBilan? AFaire, IReadOnlyList<PartieBilan> Parties)
{
    /// <summary>Dans les premiers jours, c'est le mois qui vient de finir qu'on veut lire.</summary>
    public const int JoursDuPasse = 7;

    public static DateTime Premier(DateTime jour) => new(jour.Year, jour.Month, 1);

    public static DateTime ParDefaut(DateTime jour) => Premier(jour).AddMonths(jour.Day <= JoursDuPasse ? -1 : 0);

    /// <summary>Le rapport à annoncer aujourd'hui, une seule fois par mois ; nul s'il n'y en a pas.</summary>
    /// <param name="annonce">Le dernier annoncé ; nul, Hygie vient d'arriver et n'a pas encore un mois à raconter.</param>
    public static DateTime? AAnnoncer(DateTime jour, DateTime? annonce) =>
        jour.Day <= JoursDuPasse && annonce is { } a && a < ParDefaut(jour) ? ParDefaut(jour) : null;

    public static RapportMois Etablir(DateTime mois, SourcesRapport s, DateTime maintenant)
    {
        var (debut, fin) = (Premier(mois), Premier(mois).AddMonths(1));
        bool Dedans(DateTime d) => d >= debut && d < fin;
        bool enCours = Dedans(maintenant);
        var evenements = s.Evenements.Where(e => Dedans(e.Date)).OrderBy(e => e.Date).ToList();
        return new(debut, enCours || debut == Premier(maintenant).AddMonths(-1) ? Choisir(s, maintenant) : null, BilanSemaine.Remplies(
            new("La place", [.. Place(s, debut, fin, enCours), .. BilanSemaine.Disque(s.Releves, debut, fin)]),
            new("Les logiciels", BilanSemaine.Changements(evenements).ToList()),
            new("Les pannes", [.. Pannes(s.Plantages.Where(p => Dedans(p.Date))), .. BilanSemaine.Connexion(s.Coupures.Where(c => Dedans(c.Debut)).ToList())]),
            new("Les sauvegardes", s.Sauvegardes.Where(r => r.EstChoisie).Select(r => Sauvegarde(r, debut, maintenant < fin ? maintenant : fin.AddDays(-1))).OfType<LigneBilan>().ToList()),
            // Les plantages viennent d'être dits, avec leur nombre.
            new("À regarder", BilanSemaine.ARegarder(evenements.Where(e => e.Veilleur != "plantages").ToList()).ToList()),
            new("Ce qu'Hygie a fait", BilanSemaine.Hygie(evenements, s.Nettoyages.Where(n => Dedans(n.Date)).ToList()).ToList())));
    }

    private static IEnumerable<LigneBilan> Place(SourcesRapport s, DateTime debut, DateTime fin, bool enCours)
    {
        var releves = s.Releves.Where(r => r.Libres is { Count: > 0 } && r.Date >= debut.AddDays(-3) && r.Date < fin.AddDays(1)).OrderBy(r => r.Date).ToList();
        var disques = enCours ? s.Disques.Select(d => (d.Nom, d.Libre, d.Total)).ToList()
            : releves.LastOrDefault()?.Libres!.Select(l => (Nom: l.Key, Libre: l.Value, Total: 0L)).ToList() ?? [];
        foreach (var d in disques)
        {
            var avant = releves.FirstOrDefault(r => r.Libres!.ContainsKey(d.Nom));
            long ecart = avant is null ? 0 : d.Libre - avant.Libres![d.Nom];
            // Quelques centaines de mégaoctets vont et viennent sans rien vouloir dire.
            var detail = avant is null || (enCours ? DateTime.Now : releves[^1].Date) - avant.Date < TimeSpan.FromDays(2) ? ""
                : Math.Abs(ecart) < RelevesEspace.GainMinimal ? $"Comme le {avant.Date:dd/MM}."
                : ecart < 0 ? $"{FormatTaille.Texte(-ecart)} de moins que le {avant.Date:dd/MM}." : $"{FormatTaille.Texte(ecart)} de plus que le {avant.Date:dd/MM}.";
            yield return new(d.Total > 0 ? $"{d.Nom} {FormatTaille.Texte(d.Libre)} libres sur {FormatTaille.Texte(d.Total)}" : $"{d.Nom} {FormatTaille.Texte(d.Libre)} libres à la fin du mois", detail);
        }
    }

    private static IEnumerable<LigneBilan> Pannes(IEnumerable<Plantage> plantages)
    {
        const int Montres = 4;
        const string Page = "Supervision › Plantages";
        var groupes = Entretien.Plantages.Regrouper(plantages).OrderByDescending(g => g.EstWindows).ThenByDescending(g => g.Nombre).ToList();
        foreach (var g in groupes.Take(Montres))
            yield return new(g.Nature switch
            {
                NaturePlantage.EcranBleu => Mots.Nombre(g.Nombre, "écran bleu", "écrans bleus"),
                NaturePlantage.CoupureBrutale => $"{Mots.Nombre(g.Nombre, "arrêt brutal", "arrêts brutaux")} du PC",
                NaturePlantage.NeRepondPlus => $"{g.Programme} s'est figé {g.Nombre} fois",
                _ => $"{g.Programme} a planté {g.Nombre} fois",
            }, $"Le dernier le {g.Dernier:dd/MM à HH:mm}.", g.EstWindows || g.Nombre >= 3 ? Gravite.Attention : Gravite.Information, Page);
        if (groupes.Count > Montres)
            yield return new($"{Mots.Nombre(groupes.Count - Montres, "autre programme a planté", "autres programmes ont planté")}", BilanSemaine.Citer(groupes.Skip(Montres).Select(g => g.Programme).ToList()), Page: Page);
    }

    /// <param name="fin">Dernier jour qui compte : aujourd'hui, ou le dernier du mois.</param>
    internal static LigneBilan? Sauvegarde(ReglageSauvegarde r, DateTime debut, DateTime fin)
    {
        // Ce compte n'existe que depuis la version 1.38 : avant, se taire plutôt que dire « jamais ».
        var jours = r.Reussies.Where(d => d >= debut && d < fin.Date.AddDays(1)).Order().ToList();
        if (jours.Count == 0)
            return r.Reussies.Count > 0 && r.Reussies.Min() < debut ? new($"Aucune sauvegarde vers {r.Description}", r.ARetablir + ".", Gravite.Alerte, CopieSauvegarde.Page) : null;
        // Le temps d'avant la première copie ne compte pas : elle n'était peut-être pas encore réglée.
        var trou = jours.Append(fin.Date).Zip(jours.Prepend(jours[0]), (apres, avant) => (Jours: (apres - avant).Days, Avant: avant)).MaxBy(t => t.Jours);
        bool longue = trou.Jours > Math.Max(7, r.Heures / 24 * 2);
        return new($"{Mots.Nombre(jours.Count, "jour")} avec une sauvegarde vers {r.Description}", $"La dernière le {jours[^1]:dd/MM}." + (longue ? $" Rien pendant {trou.Jours} jours, à partir du {trou.Avant:dd/MM}." : ""),
            longue ? Gravite.Attention : Gravite.Information, CopieSauvegarde.Page);
    }

    // Ce qui peut faire perdre des fichiers passe avant ce qui les expose, puis avant ce qui gêne.
    private static readonly string[] Ordre = ["Santé des disques", "Sauvegarde", "Lancements", "Protections", "Failles connues", "Place libre", "Matériel", "Windows Update"];

    internal static LigneBilan? Choisir(SourcesRapport s, DateTime maintenant)
    {
        // La sauvegarde se juge sur l'instant : la vérification peut dater d'hier.
        var points = (s.Verification?.Points ?? []).Where(p => p.Sujet != "Sauvegarde").Concat(CopieSauvegarde.Point(s.Sauvegardes.FirstOrDefault(), maintenant)).ToList();
        var pire = points.Where(p => p.Niveau == Niveau.Alerte).OrderBy(p => Array.IndexOf(Ordre, p.Sujet) is var rang && rang < 0 ? Ordre.Length : rang).FirstOrDefault();
        if (pire is not null)
            return new($"{pire.Sujet} : {pire.Detail}", "", Gravite.Alerte, pire.Page);
        if (!s.Sauvegardes.Any(r => r.EstChoisie))
            return new("Choisir où sauvegarder tes fichiers.", "Aucune copie n'est réglée dans Hygie. Un disque qui lâche ne prévient pas toujours. Si tes fichiers sont déjà copiés ailleurs, tu es tranquille.", Gravite.Attention, CopieSauvegarde.Page);
        if (s.Verification is not { } v || v.EstAncienne(maintenant))
            return new("Lancer « Tout vérifier ».", "La dernière vérification date de plus d'une semaine, ou n'a jamais été faite : rien ne dit que tout va bien.", Gravite.Attention, "Accueil");
        return null;
    }

    /// <summary>« novembre 2026 »</summary>
    public static string Nommer(DateTime mois) => mois.ToString("MMMM yyyy", BilanSemaine.Francais);

    /// <summary>Le rapport en texte simple, à coller dans un message.</summary>
    public string Texte(DateTime maintenant)
    {
        var lignes = new List<string> { $"Rapport du PC, {Nommer(Mois)}", "" };
        if (AFaire is { } f)
            lignes.AddRange([$"À faire : {f.Titre}" + (f.Detail.Length > 0 ? $" {f.Detail}" : ""), ""]);
        else if (Mois >= Premier(maintenant).AddMonths(-1))
            lignes.AddRange(["Rien à faire.", ""]);
        foreach (var p in Parties)
            lignes.AddRange([p.Titre, .. p.Lignes.Select(l => $"- {l.Titre}{(l.Titre.EndsWith('.') ? "" : ".")}{(l.Detail.Length > 0 ? $" {l.Detail}" : "")}"), ""]);
        return string.Join(Environment.NewLine, lignes).TrimEnd();
    }
}
