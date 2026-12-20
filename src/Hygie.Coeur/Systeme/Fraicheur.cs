namespace Hygie.Coeur.Systeme;

/// <summary>
/// Hygie reste allumée des jours dans la zone de notification : ce qu'une page a lu une fois finit par ne plus être
/// vrai. Une lecture vaut un temps, puis se refait quand on revient sur la page.
/// </summary>
public sealed class Fraicheur(TimeSpan duree, Func<DateTime>? horloge = null)
{
    private readonly Func<DateTime> _horloge = horloge ?? (() => DateTime.Now);
    private DateTime? _le;

    public Fraicheur() : this(TimeSpan.FromMinutes(30)) { }

    /// <summary>Jamais lue, trop vieille, ou datée du futur : une horloge reculée ne doit pas figer la page.</summary>
    public bool EstPerimee => _le is not { } le || _horloge() is var maintenant && (maintenant - le >= duree || le > maintenant);

    /// <summary>La lecture commence maintenant.</summary>
    public void Noter() => _le = _horloge();

    /// <summary>La lecture n'a rien donné : à refaire dès que possible.</summary>
    public void Oublier() => _le = null;

    /// <summary>Vrai s'il faut lire ; la lecture est alors tenue pour commencée.</summary>
    public bool Reprendre()
    {
        if (!EstPerimee)
            return false;
        Noter();
        return true;
    }
}
