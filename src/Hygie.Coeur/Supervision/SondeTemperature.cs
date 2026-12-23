using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Supervision;

/// <param name="Limite">Le seuil d'avertissement que le disque annonce lui-même ; nul s'il n'en donne pas.</param>
public sealed record TemperatureDisque(double Degres, int? Limite);

/// <summary>
/// Un disque trop chaud : depuis quand, ce qu'il a d'habitude, la limite qu'il annonce. Puis son retour au calme, et le
/// lendemain son maximum du jour. L'alerte devient grave près de la limite, et ne revient sinon que six heures plus tard.
/// </summary>
public sealed class SondeTemperature(Contexte contexte, Func<IReadOnlyDictionary<string, TemperatureDisque>> mesurer) : Sonde
{
    /// <summary>Après une veille du PC, la durée écoulée ne prouve rien.</summary>
    internal static readonly TimeSpan Veille = TimeSpan.FromMinutes(15);

    /// <summary>Près de la limite, en degrés ; et de combien redescendre pour que ce soit fini, sans quoi 65, 64, 65 ferait trois alertes.</summary>
    private const int Pres = 5, Retour = 3;

    /// <summary>Pour un disque qui n'annonce rien : ce que la plupart des SSD donnent.</summary>
    private const int LimiteCourante = 80;

    /// <summary>Deux heures de mesures avant de parler d'habitude ; au-delà d'une semaine, l'ancien s'efface devant le récent.</summary>
    private const int Assez = 24, Semaine = 2000;

    private sealed record Sommet(DateTime Jour, double Degres);
    private sealed record Habitude(double Degres, int Mesures);
    private sealed record Memoire(Dictionary<string, Sommet> Sommets, Dictionary<string, Habitude> Habitudes);
    private sealed record Chaleur(DateTime Depuis, double Sommet, bool Dite);

    private readonly Dictionary<string, Chaleur> _chauds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (DateTime Quand, bool Pres)> _dits = new(StringComparer.OrdinalIgnoreCase);
    private Memoire? _memoire;
    private DateTime _dernier, _garde;

    public override IEnumerable<Vu> Observer(DateTime maintenant)
    {
        _memoire ??= contexte.Charger<Memoire>() is { Sommets: not null, Habitudes: not null } lue ? lue : new([], []);
        if (maintenant - _dernier > Veille)
            _chauds.Clear();
        _dernier = maintenant;
        var vus = new List<Vu>();
        foreach (var (disque, mesure) in mesurer())
        {
            if (Sommets(disque, mesure.Degres, maintenant.Date) is { } hier)
                vus.Add(hier);
            bool pres = mesure.Degres >= (mesure.Limite ?? LimiteCourante) - Pres;
            if (mesure.Degres >= contexte.Seuil || pres)
            {
                var chaud = _chauds.GetValueOrDefault(disque) ?? new(maintenant, mesure.Degres, false);
                chaud = chaud with { Sommet = Math.Max(chaud.Sommet, mesure.Degres) };
                // Déjà dit il y a peu : seule l'approche de la limite mérite de le redire.
                if (!_dits.TryGetValue(disque, out var dit) || maintenant - dit.Quand >= SondeDepassement.Repos || pres && !dit.Pres)
                {
                    _dits[disque] = (maintenant, pres);
                    chaud = chaud with { Dite = true };
                    vus.Add(new(pres ? Gravite.Alerte : Gravite.Attention, $"{disque} : {mesure.Degres:N0} °C", Detail(disque, mesure, maintenant - chaud.Depuis, pres)));
                }
                _chauds[disque] = chaud;
            }
            else if (!_chauds.TryGetValue(disque, out var chaud))
                Apprendre(disque, mesure.Degres);
            else if (mesure.Degres <= contexte.Seuil - Retour)
            {
                _chauds.Remove(disque);
                if (chaud.Dite)
                    vus.Add(new(Gravite.Information, $"{disque} est redescendu à {mesure.Degres:N0} °C", $"{chaud.Sommet:N0} °C au plus haut, trop chaud pendant {Mots.Duree(maintenant - chaud.Depuis)}."));
            }
        }
        if (vus.Count > 0 || maintenant - _garde >= TimeSpan.FromHours(1))
        {
            _garde = maintenant;
            contexte.Garder(_memoire);
        }
        return vus;
    }

    /// <summary>Le maximum d'un jour ne se connaît que le lendemain ; un jour sans excès ne se raconte pas.</summary>
    private Vu? Sommets(string disque, double degres, DateTime jour)
    {
        var avant = _memoire!.Sommets.GetValueOrDefault(disque);
        _memoire.Sommets[disque] = avant is not null && avant.Jour == jour ? avant with { Degres = Math.Max(avant.Degres, degres) } : new(jour, degres);
        return avant is not null && avant.Jour < jour && avant.Degres >= contexte.Seuil
            ? new(Gravite.Information, $"{disque} : {avant.Degres:N0} °C au plus haut le {avant.Jour:dd/MM}") : null;
    }

    private void Apprendre(string disque, double degres)
    {
        var (moyenne, mesures) = _memoire!.Habitudes.GetValueOrDefault(disque) ?? new(0, 0);
        mesures = Math.Min(mesures + 1, Semaine);
        _memoire.Habitudes[disque] = new(moyenne + (degres - moyenne) / mesures, mesures);
    }

    private string Detail(string disque, TemperatureDisque mesure, TimeSpan duree, bool pres)
    {
        var faits = new List<string>();
        if (duree.TotalMinutes >= 1)
            faits.Add($"trop chaud depuis {Mots.Duree(duree)}");
        if (_memoire!.Habitudes.GetValueOrDefault(disque) is { Mesures: >= Assez } habitude)
            faits.Add($"{habitude.Degres:N0} °C d'habitude");
        if (mesure.Limite is { } limite)
            faits.Add($"limite annoncée par le disque : {limite} °C");
        var texte = string.Join(", ", faits);
        return (texte.Length == 0 ? "" : char.ToUpperInvariant(texte[0]) + texte[1..] + ". ")
            + (pres ? "Arrête les grosses copies et les jeux, et laisse-le refroidir : il va ralentir de lui-même. Si cela revient, il manque d'air ou de dissipateur."
                : "Normal pendant une grosse copie ou un jeu ; sinon, vérifie que l'air circule autour du PC.");
    }
}
