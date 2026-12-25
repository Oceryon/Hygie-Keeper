namespace Hygie.Coeur.Systeme;

/// <summary>
/// Les onglets qu'on n'ouvre jamais se rangent sous « Plus » : la rangée reste courte, et la recherche les trouve
/// toujours. Un onglet neuf a un mois pour se faire remarquer ; un onglet ouvert une fois ne se range plus de lui-même.
/// </summary>
public static class OngletsReplies
{
    /// <summary>Jusque-là, une rangée se lit d'un coup d'œil.</summary>
    public const int RangeeCourte = 6;
    public const int JoursPourSeMontrer = 30;

    public static string Cle(string page, string onglet) => $"{page} › {onglet}";

    /// <param name="attend">Un nombre est posé dessus : il a quelque chose à dire.</param>
    public static bool EstReplie(Preferences p, string page, IReadOnlyList<string> onglets, int rang, bool attend, DateTime maintenant)
    {
        if (rang == 0 || attend || p.TousLesOnglets)
            return false;
        var cle = Cle(page, onglets[rang]);
        return p.OngletsRanges.Contains(cle)
            || onglets.Count > RangeeCourte && p.OngletsVus.TryGetValue(cle, out var depuis) && depuis is { } d && maintenant - d >= TimeSpan.FromDays(JoursPourSeMontrer);
    }

    /// <summary>Note le jour où ces onglets sont apparus. Rend faux si tous étaient déjà connus.</summary>
    public static bool Decouvrir(Preferences p, IEnumerable<(string Page, IReadOnlyList<string> Onglets)> pages, DateTime maintenant)
    {
        bool neufs = false;
        foreach (var (page, onglets) in pages.Where(x => x.Onglets.Count > RangeeCourte))
            foreach (var o in onglets.Skip(1))
                neufs |= p.OngletsVus.TryAdd(Cle(page, o), maintenant.Date);
        return neufs;
    }

    /// <summary>Il a servi : il ne se rangera plus de lui-même. Rend faux si on le savait.</summary>
    public static bool Ouvrir(Preferences p, string page, string onglet)
    {
        if (p.OngletsVus.GetValueOrDefault(Cle(page, onglet)) is null)
            return false;
        p.OngletsVus[Cle(page, onglet)] = null;
        return true;
    }

    public static void Ranger(Preferences p, string page, string onglet, bool range)
    {
        var cle = Cle(page, onglet);
        p.OngletsRanges.Remove(cle);
        if (range)
            p.OngletsRanges.Add(cle);
        else
            p.OngletsVus[cle] = null;
    }
}
