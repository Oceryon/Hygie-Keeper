using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Securite;

/// <summary>Ce que l'utilisateur a choisi de ne plus voir dans la page Sécurité, avec la date de ce choix.</summary>
public static class EcartsSecurite
{
    public const string Protection = "protection", Logiciel = "logiciel", Faible = "faible", Fin = "fin", Inconnu = "inconnu";

    private static string Cle(string genre, string nom) => $"{genre} : {nom}";

    public static bool Contient(Preferences p, string genre, string nom) => p.SecuriteEcartee.ContainsKey(Cle(genre, nom));

    public static void Ecarter(string genre, params IReadOnlyList<string> noms) => Preferences.Modifier(p =>
    {
        foreach (var nom in noms)
            p.SecuriteEcartee[Cle(genre, nom)] = DateTime.Now;
    });

    /// <summary>Un logiciel écarté revient avec les failles publiées depuis : on a accepté celles d'alors, pas les suivantes.</summary>
    public static IReadOnlyList<LogicielTouche> Filtrer(IEnumerable<LogicielTouche> touches, Preferences p) => touches
        .Select(t => p.SecuriteEcartee.TryGetValue(Cle(Logiciel, t.Nom), out var depuis) ? t with { Failles = t.Failles.Where(f => f.Date > depuis).ToList() } : t)
        .Where(t => t.Failles.Count > 0).ToList();
}
