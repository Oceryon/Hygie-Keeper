using Hygie.Coeur.Supervision;

namespace Hygie.Coeur.Programmes;

/// <summary>
/// Suit un désinstallateur et tout ce qu'il lance. Beaucoup se recopient dans un dossier temporaire et rendent la main
/// aussitôt : leur fenêtre est encore ouverte alors que le premier processus a fini. Sans cela, le suivant s'ouvrirait par-dessus.
/// </summary>
internal sealed class SuiteDeProcessus(int premier, Func<IReadOnlyList<ProcessusVu>> lire)
{
    // Numéro et heure de création : Windows redonne vite les numéros libérés.
    private readonly Dictionary<int, long> _suite = new() { [premier] = 0 };

    /// <summary>À appeler souvent : un maillon né et mort entre deux lectures ferait perdre ses descendants.</summary>
    public bool Vivante()
    {
        var processus = lire();
        if (_suite[premier] == 0 && processus.FirstOrDefault(p => p.Id == premier) is { } p0)
            _suite[premier] = p0.Creation;
        for (bool trouve = true; trouve;)
        {
            trouve = false;
            foreach (var p in processus)
                // Un enfant naît après son parent : sinon, ce parent-là a seulement hérité d'un numéro déjà servi.
                if (!_suite.ContainsKey(p.Id) && _suite.TryGetValue(p.Parent, out long parent) && p.Creation >= parent)
                    trouve = _suite.TryAdd(p.Id, p.Creation);
        }
        return processus.Any(p => _suite.TryGetValue(p.Id, out long creation) && (creation == p.Creation || creation == 0));
    }
}
