namespace Hygie.Coeur.Demarrage;

/// <param name="Depuis">Le premier allumage de la nouvelle allure ; nul si rien n'a changé.</param>
public sealed record TendanceAllumages(TimeSpan Avant, TimeSpan Maintenant, DateTime? Depuis)
{
    public bool PlusLent => Depuis is not null && Maintenant > Avant;

    public string Texte => Depuis is not { } d ? $"Durée habituelle : {Secondes(Maintenant)}, sans changement net."
        : $"Depuis le {d:dd/MM}, {Secondes(Maintenant)} au lieu de {Secondes(Avant)} : le PC s'allume {(PlusLent ? "moins vite" : "plus vite")} qu'avant.";

    private static string Secondes(TimeSpan t) => $"{t.TotalSeconds:N0} s";
}

/// <summary>
/// Le PC met-il plus de temps à s'allumer qu'avant, et depuis quel jour ? Un allumage isolé ne dit rien : une mise à jour
/// peut en tripler un. On compare donc des médianes, et il faut plusieurs allumages de chaque côté.
/// </summary>
public static class Allumages
{
    public const int Lus = 40;
    internal const int Minimum = 4;
    private const double Ecart = 1.35;
    private static readonly TimeSpan EcartMinimal = TimeSpan.FromSeconds(8);

    /// <param name="durees">Du plus récent au plus ancien, comme Windows les rend.</param>
    /// <returns>Nul s'il y en a trop peu pour conclure.</returns>
    public static TendanceAllumages? Juger(IReadOnlyList<DureeDemarrage> durees)
    {
        var temps = durees.OrderByDescending(d => d.Date).Where(d => d.Total > TimeSpan.Zero).ToList();
        if (temps.Count < 2 * Minimum)
            return null;
        TendanceAllumages? meilleure = null;
        double net = 0;
        for (int k = Minimum; k <= temps.Count - Minimum; k++)
        {
            var (maintenant, avant) = (temps.Take(k).ToList(), temps.Skip(k).ToList());
            var (m, a) = (Mediane(maintenant), Mediane(avant));
            var (grand, petit) = m > a ? (m, a) : (a, m);
            if (grand - petit < EcartMinimal || grand < petit * Ecart)
                continue;
            // La coupure la plus nette est celle qui range le mieux chaque allumage de son côté.
            var seuil = (grand + petit) / 2;
            double ranges = (maintenant.Count(d => d.Total > seuil == m > a) + avant.Count(d => d.Total > seuil != m > a)) / (double)temps.Count;
            if (ranges >= 0.75 && ranges > net)
                (net, meilleure) = (ranges, new(a, m, temps[k - 1].Date));
        }
        return meilleure ?? new(Mediane(temps), Mediane(temps), null);
    }

    private static TimeSpan Mediane(IReadOnlyList<DureeDemarrage> durees)
    {
        var t = durees.Select(d => d.Total).Order().ToList();
        return t.Count % 2 == 1 ? t[t.Count / 2] : (t[t.Count / 2 - 1] + t[t.Count / 2]) / 2;
    }
}
