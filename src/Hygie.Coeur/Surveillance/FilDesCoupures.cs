namespace Hygie.Coeur.Surveillance;

/// <param name="Relais">Carte qui avait Internet pendant ce temps ; nulle, plus rien ne passait.</param>
public sealed record CoupureCarte(DateTime Debut, DateTime Fin, string Carte, string? Relais);

/// <summary>Reconnaît les coupures dans la suite des passages que Windows note, au fil de l'eau comme dans un journal entier.</summary>
public sealed class FilDesCoupures
{
    /// <summary>Un partage de téléphone qui s'en va perd Internet une seconde avant de se débrancher.</summary>
    private static readonly TimeSpan Retrait = TimeSpan.FromSeconds(30);

    private readonly HashSet<string> _internet = [];

    public (DateTime Debut, string Carte)? EnCours { get; private set; }
    public string? Relais { get; private set; }

    /// <summary>Repart du présent, sans rien savoir de ce qui précède.</summary>
    public void Reprendre(IEnumerable<string> cartesAvecInternet)
    {
        _internet.Clear();
        _internet.UnionWith(cartesAvecInternet);
        (EnCours, Relais) = (null, null);
    }

    /// <returns>La coupure que ce passage termine, s'il en termine une.</returns>
    public CoupureCarte? Suivre(PassageReseau p)
    {
        if (p.AInternet)
            _internet.Add(p.Carte);
        else
            _internet.Remove(p.Carte);
        if (EnCours is not { } c)
        {
            // Une carte qu'on débranche pendant qu'une autre fonctionne n'est pas une coupure.
            if (p is { AvaitInternet: true, AInternet: false } && (p.Reliee || _internet.Count == 0))
                (EnCours, Relais) = ((p.Quand, p.Carte), _internet.FirstOrDefault());
            return null;
        }
        if (p.Carte != c.Carte)
        {
            if (p.AInternet)
                Relais ??= p.Carte;
            return null;
        }
        // Débranchée pour de bon, une autre carte a pris sa place : la coupure s'arrête là aussi.
        if (!p.AInternet && (p.Reliee || _internet.Count == 0))
            return null;
        var finie = new CoupureCarte(c.Debut, p.Quand, c.Carte, Relais);
        (EnCours, Relais) = (null, null);
        return !p.AInternet && finie.Relais is not null && finie.Fin - finie.Debut < Retrait ? null : finie;
    }
}
