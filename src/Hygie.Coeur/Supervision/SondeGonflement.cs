using Hygie.Coeur.Suggestions;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Supervision;

/// <summary>
/// Un dossier qui prend beaucoup en une semaine. La pesée, une par jour, se fait à côté : deux secondes ici,
/// bien plus sur un disque dur, et les autres veilleurs n'ont pas à attendre.
/// </summary>
/// <param name="peser">Rend les relevés d'avant et les tailles du moment.</param>
public sealed class SondeGonflement(Contexte contexte, Func<CancellationToken, (IReadOnlyList<Releve> Avant, Dictionary<string, long> Tailles)> peser, Func<DateTime?>? derniere = null) : Sonde
{
    /// <summary>Le temps que le PC finisse de s'ouvrir.</summary>
    internal static readonly TimeSpan Demarrage = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan Semaine = TimeSpan.FromDays(7);

    private readonly CancellationTokenSource _arret = new();
    private DateTime? _depuis, _pesee;
    private Task<(IReadOnlyList<Releve> Avant, Dictionary<string, long> Tailles)>? _enCours;
    private Dictionary<string, long>? _dits;

    public override bool ARelire => _enCours is not null || _pesee is null;

    public override IEnumerable<Vu> Observer(DateTime maintenant)
    {
        _depuis ??= maintenant;
        if (_enCours is null)
        {
            _pesee ??= derniere?.Invoke();
            if (maintenant - _depuis < Demarrage || maintenant - _pesee < RelevesEspace.Quotidien)
                return [];
            _pesee = maintenant;
            _enCours = Task.Run(() => peser(_arret.Token), _arret.Token);
            return [];
        }
        if (!_enCours.IsCompleted)
            return [];
        var finie = _enCours;
        _enCours = null;
        var (avant, tailles) = finie.GetAwaiter().GetResult();
        // Le relevé le plus proche d'une semaine, et pas moins : un mois de croissance n'est pas une alerte.
        return avant.Where(r => maintenant - r.Date >= RelevesEspace.EcartMinimal && maintenant - r.Date < Semaine * 2).MaxBy(r => r.Date) is { } reference
            ? Dire(reference, tailles) : [];
    }

    private List<Vu> Dire(Releve reference, Dictionary<string, long> tailles)
    {
        long seuil = (long)contexte.Seuil << 30;
        _dits ??= contexte.Charger<Dictionary<string, long>>() ?? [];
        var vus = new List<Vu>();
        foreach (var c in RelevesEspace.Ecarts(reference, tailles, seuil).Where(c => c.Gain > 0))
        {
            // Redit seulement s'il a encore pris autant depuis la dernière fois.
            if (_dits.TryGetValue(c.Dossier, out long dit) && c.Maintenant - dit < seuil)
                continue;
            _dits[c.Dossier] = c.Maintenant;
            vus.Add(new(Gravite.Attention, $"{Path.GetFileName(c.Dossier)} a pris {FormatTaille.Texte(c.Gain)} depuis le {reference.Date:dd/MM}",
                $"{(c.Avant == 0 ? "Nouveau" : $"{FormatTaille.Texte(c.Avant)} avant, {FormatTaille.Texte(c.Maintenant)} maintenant")} : {c.Dossier}", c.Dossier));
        }
        foreach (var fini in _dits.Where(d => tailles.GetValueOrDefault(d.Key) < d.Value / 2).Select(d => d.Key).ToList())
            _dits.Remove(fini);
        contexte.Garder(_dits);
        return vus;
    }

    public override void Dispose()
    {
        _arret.Cancel();
        _arret.Dispose();
    }
}
