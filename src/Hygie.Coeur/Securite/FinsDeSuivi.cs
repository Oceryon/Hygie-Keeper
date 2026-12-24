using System.Text.RegularExpressions;

namespace Hygie.Coeur.Securite;

/// <summary>Un logiciel que son éditeur ne corrige plus : ses prochaines failles resteront ouvertes.</summary>
public sealed record LogicielAbandonne(string Nom, DateTime Fin, string Conseil);

/// <summary>
/// Dates annoncées par les éditeurs. Les bibliothèques Visual C++ anciennes n'y sont pas : des jeux en dépendent, et les
/// retirer les casserait sans protéger grand-chose.
/// </summary>
public static class FinsDeSuivi
{
    private const string Office = "Passe à Microsoft 365, à une version d'Office encore corrigée, ou à une suite gratuite comme ONLYOFFICE ou LibreOffice. En attendant, n'ouvre pas de document reçu d'un inconnu.";
    private const string DotNet = "Un programme s'en sert peut-être encore : mets ce programme à jour, puis désinstalle cette version dans la page Programmes.";
    private const string Python = "Installe une version plus récente, puis retire celle-ci.";
    private const string Retirer = "Plus rien n'en a besoin aujourd'hui : désinstalle-le dans la page Programmes.";

    private static readonly (Regex Nom, DateTime Fin, string Conseil)[] Connues = new (string, DateTime, string)[]
    {
        (@"^Windows 10 ", new(2025, 10, 14), "Passe à Windows 11, ou inscris le PC aux correctifs prolongés de Microsoft."),
        (@"^Windows 11 21H2", new(2023, 10, 10), "Windows Update propose la version suivante."),
        (@"^Windows 11 22H2", new(2024, 10, 8), "Windows Update propose la version suivante."),
        (@"^Windows 11 23H2", new(2025, 11, 11), "Windows Update propose la version suivante."),
        (@"^Windows 11 24H2", new(2026, 10, 13), "Windows Update propose la version suivante."),
        (@"^Windows 11 25H2", new(2027, 10, 12), "Windows Update propose la version suivante."),
        (@"^Windows 11 26H2", new(2028, 10, 10), "Windows Update propose la version suivante."),
        (@"^Microsoft (Office|Word|Excel|PowerPoint|Outlook|Access|Project|Visio)\b.* 2010\b", new(2020, 10, 13), Office),
        (@"^Microsoft (Office|Word|Excel|PowerPoint|Outlook|Access|Project|Visio)\b.* 2013\b", new(2023, 4, 11), Office),
        (@"^Microsoft (Office|Word|Excel|PowerPoint|Outlook|Access|Project|Visio)\b.* (2016|2019)\b", new(2025, 10, 14), Office),
        (@"^Microsoft (Office|Word|Excel|PowerPoint|Outlook|Access|Project|Visio)\b.* 2021\b", new(2026, 10, 13), Office),
        (@"^(ASP)?\.NET( Core)? 3\.", new(2022, 12, 13), DotNet),
        (@"^(ASP)?\.NET( Core)? 5\.", new(2022, 5, 10), DotNet),
        (@"^(ASP)?\.NET( Core)? 6\.", new(2024, 11, 12), DotNet),
        (@"^(ASP)?\.NET( Core)? 7\.", new(2024, 5, 14), DotNet),
        (@"^(ASP)?\.NET( Core)? (8|9)\.", new(2026, 11, 10), DotNet),
        (@"^Python 2\.", new(2020, 1, 1), Python),
        (@"^Python 3\.[0-7]\.", new(2023, 6, 27), Python),
        (@"^Python 3\.8\.", new(2024, 10, 7), Python),
        (@"^Python 3\.9\.", new(2025, 10, 31), Python),
        (@"^Python 3\.10\.", new(2026, 10, 31), Python),
        (@"^Adobe Flash Player", new(2020, 12, 31), Retirer),
        (@"^Microsoft Silverlight", new(2021, 10, 12), Retirer),
        (@"^QuickTime", new(2016, 4, 14), Retirer),
        (@"^Skype( |$)", new(2025, 5, 5), Retirer),
    }.Select(c => (new Regex(c.Item1, RegexOptions.CultureInvariant), c.Item2, c.Item3)).ToArray();

    /// <summary>La date annoncée pour ce nom ; nulle si Hygie ne la connaît pas.</summary>
    public static DateTime? Fin(string nom) => Connues.FirstOrDefault(c => c.Nom.IsMatch(nom + " ")) is { Nom: not null } c ? c.Fin : null;

    internal static IReadOnlyList<LogicielAbandonne> Chercher(IEnumerable<string> noms, DateTime maintenant) =>
        noms.Select(n => n.Replace('\u00a0', ' ')).Distinct().Select(n => (Nom: n, Trouvee: Connues.FirstOrDefault(c => c.Nom.IsMatch(n))))
            .Where(x => x.Trouvee.Nom is not null && x.Trouvee.Fin < maintenant)
            .Select(x => new LogicielAbandonne(x.Nom, x.Trouvee.Fin, x.Trouvee.Conseil)).OrderBy(a => a.Fin).ToList();

    public static IReadOnlyList<LogicielAbandonne> Chercher(DateTime maintenant)
    {
        var abandonnes = Chercher(Cibles.Systeme().Select(c => c.Nom).Concat(new Programmes.InventaireProgrammes(Programmes.SourcesProgrammes.Systeme()).Lister().Select(p => p.Nom)), maintenant);
        // Parcourir Program Files coûte une seconde : seulement quand un moteur .NET est en cause.
        return abandonnes.Any(a => UsagesDotNet.Designe(a.Nom) is not null) ? Preciser(abandonnes, UsagesDotNet.Lire(UsagesDotNet.Racines())) : abandonnes;
    }

    /// <summary>Un moteur .NET abandonné dit qui s'en sert encore : sans personne, il se retire tout de suite.</summary>
    internal static IReadOnlyList<LogicielAbandonne> Preciser(IReadOnlyList<LogicielAbandonne> abandonnes, IReadOnlyDictionary<MoteurDotNet, IReadOnlyList<string>> usages) =>
        abandonnes.Select(a => UsagesDotNet.Designe(a.Nom) is { } moteur ? a with { Conseil = UsagesDotNet.Conseil(Demandeurs(moteur, usages)) } : a).ToList();

    /// <summary>Un programme ASP.NET Core demande aussi le moteur .NET de même version ; l'inverse n'est pas vrai.</summary>
    private static IReadOnlyList<string> Demandeurs(MoteurDotNet moteur, IReadOnlyDictionary<MoteurDotNet, IReadOnlyList<string>> usages) =>
        usages.Where(u => u.Key.Majeur == moteur.Majeur && (!moteur.AspNet || u.Key.AspNet)).SelectMany(u => u.Value)
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
}
