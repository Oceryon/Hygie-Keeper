namespace Hygie.Coeur.Securite;

/// <param name="Correction">Première version sûre, « plus récente que X », ou vide si la base ne la donne pas.</param>
public sealed record Faille(string Id, double? Gravite, DateTime Date, bool Exploitee, bool Rancon, string Correction);

/// <summary>Un logiciel de ce PC touché par au moins une faille publiée, la plus grave en tête.</summary>
/// <param name="Correction">Version à partir de laquelle plus aucune de ces failles ne le touche.</param>
/// <param name="AutreCopie">Version d'une autre copie du même logiciel, elle sans faille connue ; vide s'il n'y en a pas.</param>
public sealed record LogicielTouche(string Nom, string Version, bool EstWindows, IReadOnlyList<Faille> Failles, string Correction, string AutreCopie = "")
{
    /// <summary>Vrai si la base ne connaît pas de version plus sûre que celle-ci : en chercher une ne servirait à rien.</summary>
    public bool SansCorrectif => Correction.Contains(' ') && Cibles.Numero(Correction[(Correction.LastIndexOf(' ') + 1)..]) is { } borne
        && Cibles.Numero(Version) is { } ici && Cibles.Comparer(ici, borne) == 0;

    public bool Exploite => Failles.Any(f => f.Exploitee);
    public double Pire => Failles.Max(f => f.Gravite ?? 0);

    /// <summary>Combien de ces failles cette version ferme. Celles dont la base ne donne pas la correction n'y sont pas.</summary>
    public int Corrigees(string version) => Cibles.Numero(version) is not { } numero ? 0
        : Failles.Count(f => f.Correction.Length > 0 && Cibles.Numero(f.Correction[(f.Correction.LastIndexOf(' ') + 1)..]) is { } borne
            && Cibles.Comparer(numero, borne) is var ecart && (f.Correction.Contains(' ') ? ecart > 0 : ecart >= 0));
}

/// <param name="Reconnus">Logiciels dont la base parle, touchés ou non.</param>
/// <param name="Ignores">Logiciels dont elle ne dit rien : leur absence de la liste n'apprend rien.</param>
public sealed record BilanFailles(IReadOnlyList<LogicielTouche> Touches, IReadOnlyList<string> Reconnus, IReadOnlyList<string> Ignores);

/// <summary>Compare les logiciels installés à la base. Tout se passe sur ce PC.</summary>
public static class ExamenFailles
{
    public static BilanFailles Examiner(BaseFailles source) => Examiner(source, Cibles.Systeme());

    internal static BilanFailles Examiner(BaseFailles source, IReadOnlyList<Cible> cibles)
    {
        var parProduit = new Dictionary<string, List<Cible>>(StringComparer.Ordinal);
        bool Retenir(string produit)
        {
            if (!produit.Contains(':'))
                return false;
            var touches = cibles.Where(c => Cibles.Correspond(c, produit)).ToList();
            if (touches.Count > 0)
                parProduit[produit] = touches;
            return touches.Count > 0;
        }

        var exploitees = source.LireExploitees();
        var failles = new Dictionary<Cible, List<Faille>>();
        foreach (var publiee in source.Lire(Retenir))
            foreach (var groupe in publiee.Plages.SelectMany(p => parProduit[p.Produit].Select(c => (Cible: c, Plage: p))).GroupBy(x => x.Cible))
            {
                if (groupe.FirstOrDefault(x => Touche(x.Cible, x.Plage)) is not { Plage: { } plage })
                    continue;
                if (!failles.TryGetValue(groupe.Key, out var liste))
                    failles[groupe.Key] = liste = [];
                liste.Add(new(publiee.Id, publiee.Gravite, publiee.Date, exploitees.ContainsKey(publiee.Id), exploitees.GetValueOrDefault(publiee.Id),
                    plage.Avant.Length > 0 ? plage.Avant : plage.Jusqua.Length > 0 ? $"plus récente que {plage.Jusqua}" : ""));
            }

        string AutreCopie(Cible touchee) => parProduit.Values.Where(l => l.Contains(touchee)).SelectMany(l => l)
            .Where(c => !failles.ContainsKey(c) && c.Esr == touchee.Esr && c.Version != touchee.Version && Cibles.Numero(c.Version) is not null)
            .OrderByDescending(c => Cibles.Numero(c.Version)!, Comparer<long[]>.Create(Cibles.Comparer)).FirstOrDefault()?.Version ?? "";

        var reconnus = cibles.Where(c => c.Produits.Count > 0 || parProduit.Values.Any(l => l.Contains(c))).ToList();
        return new(
            failles.Select(f => new LogicielTouche(f.Key.Nom, f.Key.Version, f.Key.EstWindows,
                    f.Value.OrderByDescending(x => x.Exploitee).ThenByDescending(x => x.Gravite ?? 0).ThenByDescending(x => x.Date).ToList(), Correction(f.Value), AutreCopie(f.Key)))
                .OrderByDescending(t => t.Exploite).ThenByDescending(t => t.Pire).ThenBy(t => t.Nom, StringComparer.CurrentCultureIgnoreCase).ToList(),
            reconnus.Select(c => c.Nom).Distinct().ToList(),
            cibles.Except(reconnus).Select(c => c.Nom).Distinct().Order(StringComparer.CurrentCultureIgnoreCase).ToList());
    }

    internal static bool Touche(Cible cible, Plage plage)
    {
        // Firefox ESR et Firefox ont chacun leurs numéros : 140.6 ESR est à jour quand Firefox en est à 146.
        if (cible.Esr != (plage.Esr || plage.Produit.EndsWith("_esr", StringComparison.Ordinal)) || Cibles.Numero(cible.Version) is not { } version)
            return false;
        if (plage.Exacte.Length > 0)
            return Cibles.Numero(plage.Exacte) is { } seule && Cibles.Comparer(version, seule) == 0;
        bool Passe(string borne, Func<int, bool> regle) => borne.Length == 0 || Cibles.Numero(borne) is { } b && Comparables(version, b) && regle(Cibles.Comparer(version, b));
        return Passe(plage.Des, x => x >= 0) && Passe(plage.Apres, x => x > 0) && Passe(plage.Jusqua, x => x <= 0) && Passe(plage.Avant, x => x < 0);
    }

    /// <summary>Quelques éditeurs numérotent par dates : « 2025-01-13 » n'est pas au-dessus de « 9.1 ».</summary>
    private static bool Comparables(long[] a, long[] b) => (a[0] is > 1990 and < 2100) == (b[0] is > 1990 and < 2100);

    /// <summary>La plus haute des corrections ; vide si une seule des failles n'en annonce aucune.</summary>
    private static string Correction(IReadOnlyList<Faille> failles) => failles.Any(f => f.Correction.Length == 0) ? ""
        : failles.Select(f => f.Correction).Distinct()
            .OrderBy(c => Cibles.Numero(c[(c.LastIndexOf(' ') + 1)..]) ?? [], Comparer<long[]>.Create(Cibles.Comparer)).ThenBy(c => c.Contains(' ')).Last();
}
