using System.Text.RegularExpressions;
using Microsoft.Win32;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Suggestions;

/// <summary>Dans l'ordre où la colonne les trie : ce qui mérite un regard d'abord, ce qu'il vaut mieux laisser à la fin.</summary>
public enum NiveauAvis { Conseille, PeutEtre, Aucun, Composant }

/// <param name="Titre">Ce que montre la colonne.</param>
/// <param name="Raison">Le détail : sur quoi l'avis repose, et ce qu'il faut vérifier avant d'agir.</param>
public sealed record Avis(NiveauAvis Niveau, string Titre, string Raison)
{
    public static Avis Aucun { get; } = new(NiveauAvis.Aucun, "", "");
}

/// <summary>Ce qu'on sait du PC au moment de donner un avis.</summary>
/// <param name="EnService">Exécutables qui tournent ou se lancent au démarrage.</param>
/// <param name="Raccourcis">Exécutables visés par un raccourci du Bureau ou du menu Démarrer.</param>
/// <param name="Memoire">Plus ancienne ouverture que Windows ait gardée : avant elle, son silence ne prouve rien.</param>
public sealed record ContexteAvis(IReadOnlyList<string> EnService, IReadOnlyList<string> Raccourcis, DateTime? Memoire,
    IReadOnlyDictionary<string, DateTime?> Ecartees, DateTime Maintenant)
{
    public static ContexteAvis Lire(IReadOnlyList<RaccourciWindows> raccourcis)
    {
        var ouvertures = DernierUsage.Ouvertures(Registry.CurrentUser, raccourcis);
        return new(Examen.EnService(), raccourcis.Select(r => r.Cible).ToList(),
            ouvertures.Count == 0 ? null : ouvertures.Values.Min(), Preferences.Lire().SuggestionsEcartees, DateTime.Now);
    }
}

/// <summary>
/// Faut-il garder ce programme ? Chaque avis repose sur un fait vérifiable et le dit. Dans le doute, rien :
/// un programme dont Windows ne sait rien n'est pas inutile pour autant.
/// </summary>
public static partial class AvisProgrammes
{
    /// <summary>Produits que leur éditeur ne corrige plus, avec l'année d'arrêt annoncée par lui.</summary>
    private static readonly (Regex Nom, int Annee)[] Abandonnes = new (string, int)[]
    {
        (@"^Adobe Flash Player", 2020),
        (@"^Adobe Shockwave Player", 2019),
        (@"^Microsoft Silverlight", 2021),
        (@"^QuickTime( \d|$)", 2016),
        (@"^Picasa", 2016),
        (@"^(Windows Live|Windows Essentials)", 2017),
        (@"^Skype(™| version| \d|$)", 2025),
        (@"^Teams Machine-Wide Installer", 2025),
        (@"^Microsoft Office\b.*\b2010\b", 2020),
        (@"^Microsoft Office\b.*\b2013\b", 2023),
        (@"^Microsoft Office\b.*\b201[69]\b", 2025),
        (@"^Python 2\.", 2020),
    }.Select(x => (new Regex(x.Item1, RegexOptions.IgnoreCase), x.Item2)).ToArray();

    /// <summary>Nettoyeurs dont Hygie fait le travail ; deux outils de ménage se contredisent plus qu'ils ne s'aident.</summary>
    [GeneratedRegex(@"^(Wise (Care 365|Disk Cleaner|Registry Cleaner|Program Uninstaller|Folder Hider)|CCleaner|BleachBit|Glary Utilities|Advanced SystemCare|Revo Uninstaller)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Nettoyeurs();

    /// <summary>Bibliothèques, pilotes et services : d'autres s'en servent, sans que personne ne les ouvre.</summary>
    [GeneratedRegex(@"\b(Redistributable|Runtime|Driver|Pilotes?|SDK|Framework|Chipset|OpenAL|GameInput|Printer|Services?|Build Tools|Visual Studio Installer|Install Manager)\b|\wService$", RegexOptions.IgnoreCase)]
    private static partial Regex Composants();

    internal static bool EstComposant(string nom) => Composants().IsMatch(nom);

    /// <summary>Programme connu pour avoir servi, puis délaissé ; sert aussi à la page Suggestions.</summary>
    internal static bool EstDelaisse(ProgrammeInstalle p, DateTime? ouverture, IReadOnlyList<string> enService, DateTime maintenant) =>
        // Jamais vu servir : on n'en sait rien. Réinstallé depuis peu : il sert encore.
        ouverture is { } vue && maintenant - vue >= Examen.Anciennete && !(maintenant - DernierUsage.Depuis(p) < Examen.Anciennete)
        && !EstComposant(p.Nom) && !EstEnService(DernierUsage.Dossier(p), enService);

    private static bool EstEnService(string? dossier, IReadOnlyList<string> enService) =>
        dossier is not null && enService.Any(c => Chemins.EstDans(c, dossier));

    /// <summary>Un avis par programme, dans le même ordre.</summary>
    public static IReadOnlyList<Avis> Donner(IReadOnlyList<(ProgrammeInstalle Programme, UsageProgramme Usage)> programmes, ContexteAvis contexte) =>
        programmes.Select(x => Donner(x.Programme, x.Usage, programmes, contexte)).ToList();

    private static Avis Donner(ProgrammeInstalle p, UsageProgramme usage, IReadOnlyList<(ProgrammeInstalle Programme, UsageProgramme Usage)> tous, ContexteAvis contexte)
    {
        if (Reponses.EstEcartee(contexte.Ecartees, Examen.IdProgramme(p), contexte.Maintenant))
            return Avis.Aucun;
        var trouves = Constats(p, usage, tous, contexte).ToList();
        if (trouves.Count == 0)
            return EstComposant(p.Nom)
                ? new(NiveauAvis.Composant, "Composant", "D'autres programmes ou un appareil s'en servent sans que tu l'ouvres : à garder, sauf si tu sais pourquoi il est là.")
                : Avis.Aucun;
        // Le plus sûr donne son titre ; l'info-bulle les dit tous.
        var premier = trouves.MinBy(a => a.Niveau)!;
        return premier with { Raison = string.Join("\n\n", trouves.Select(a => a.Raison)) };
    }

    private static IEnumerable<Avis> Constats(ProgrammeInstalle p, UsageProgramme usage, IReadOnlyList<(ProgrammeInstalle Programme, UsageProgramme Usage)> tous, ContexteAvis contexte)
    {
        var maintenant = contexte.Maintenant;
        if (p.ProfilDisparu)
        {
            yield return new(NiveauAvis.Conseille, "Reste d'une application web", "Edge ou Chrome l'avait installée dans un profil qui n'existe plus : il ne peut plus la retirer. « Chercher les restes » efface son entrée, après en avoir gardé une copie.");
            yield break;
        }
        if (p.NonInscrit)
            yield break;
        if (!p.DesinstallateurPresent)
        {
            yield return new(NiveauAvis.Conseille, "Désinstallateur introuvable", "Le programme a sans doute disparu, son entrée est restée. « Chercher les restes » montre ce qu'il a laissé.");
            yield break;
        }
        if (Abandonnes.FirstOrDefault(a => a.Nom.IsMatch(p.Nom)) is { Nom: not null } fin)
            yield return new(maintenant - usage.Ouverture < Examen.Anciennete ? NiveauAvis.PeutEtre : NiveauAvis.Conseille, $"Plus corrigé depuis {fin.Annee}",
                $"Son éditeur a arrêté les mises à jour de sécurité en {fin.Annee}. S'il te sert encore, n'ouvre avec lui que des fichiers sûrs, ou remplace-le.");
        if (EstDelaisse(p, usage.Ouverture, contexte.EnService, maintenant))
            yield return new(usage.Taille >= Examen.ProgrammeMinimal ? NiveauAvis.Conseille : NiveauAvis.PeutEtre, $"Pas ouvert depuis {Duree(maintenant - usage.Ouverture!.Value)}",
                $"Dernière ouverture connue le {usage.Ouverture:dd/MM/yyyy}, d'après Windows ou Steam. Ils ne voient pas ce qu'un autre programme, un menu contextuel ou un terminal lance.");
        if (Nettoyeurs().IsMatch(p.Nom))
            yield return new(NiveauAvis.PeutEtre, "Double emploi avec Hygie", p.Nom.Contains("Folder Hider", StringComparison.OrdinalIgnoreCase)
                ? "« Dossiers protégés » fait ce travail. Avant de le retirer, sors ce que tu y as caché : sans lui, ces dossiers resteraient invisibles."
                : "Hygie fait déjà ce ménage. Deux nettoyeurs se contredisent plus qu'ils ne s'aident ; garde celui en qui tu as confiance.");
        if (PlusRecent(p, tous.Select(t => t.Programme)) is { } recent && !(maintenant - usage.Ouverture < Examen.Anciennete))
            yield return new(NiveauAvis.PeutEtre, "Version plus ancienne", $"« {recent.Nom} » ({recent.Version}) est installé aussi. Vérifie que rien ne se sert de celle-ci ({p.Version}).");
        if (JamaisVu(p, usage, contexte) is { } depuis)
            yield return new(NiveauAvis.PeutEtre, "Aucune ouverture connue",
                $"Il a un raccourci, mais Windows ne l'a pas vu s'ouvrir depuis le {depuis:dd/MM/yyyy}. Il a pu l'être autrement.");
    }

    /// <summary>
    /// Date depuis laquelle Windows aurait dû le voir s'ouvrir ; nulle si son silence ne prouve rien : programme sans
    /// dossier ni raccourci, installation de date inconnue ou récente, mémoire de Windows effacée depuis.
    /// </summary>
    private static DateTime? JamaisVu(ProgrammeInstalle p, UsageProgramme usage, ContexteAvis contexte)
    {
        if (usage.Ouverture is not null || EstComposant(p.Nom) || DernierUsage.Depuis(p) is not { } installe || contexte.Memoire is not { } memoire
            || DernierUsage.Dossier(p) is not { } dossier || EstEnService(dossier, contexte.EnService) || !contexte.Raccourcis.Any(r => DernierUsage.EstDe(r, p, dossier)))
            return null;
        var depuis = installe > memoire ? installe : memoire;
        return contexte.Maintenant - depuis >= Examen.Anciennete ? depuis : null;
    }

    /// <summary>
    /// La même application dans une version corrigée plus récente. Seuls les correctifs d'une même série comptent :
    /// Python 3.12 et 3.14 cohabitent exprès, 3.14.4 et 3.14.11 non.
    /// </summary>
    internal static ProgrammeInstalle? PlusRecent(ProgrammeInstalle p, IEnumerable<ProgrammeInstalle> tous)
    {
        if (EstComposant(p.Nom) || !Version.TryParse(p.Version, out var version) || NomNu(p.Nom) is not { Length: > 0 } nom)
            return null;
        return tous.Where(a => NomNu(a.Nom) == nom && Version.TryParse(a.Version, out var v)
            && (v.Major, v.Minor) == (version.Major, version.Minor) && v > version).MaxBy(a => Version.Parse(a.Version!));
    }

    /// <summary>Le nom sans sa version ni « (64-bit) ». « x86 » et « x64 » restent : les deux servent souvent ensemble.</summary>
    internal static string NomNu(string nom) =>
        Blancs().Replace(Numeros().Replace(nom, " "), " ").Trim().ToLowerInvariant();

    internal static string Duree(TimeSpan duree)
    {
        int mois = (int)(duree.TotalDays / 30.44);
        return mois < 24 ? $"{mois} mois" : $"{mois / 12} ans";
    }

    /// <summary>
    /// Applications du Store : seule une ouverture connue et ancienne compte. Leur date d'installation change à chaque mise
    /// à jour et beaucoup arrivent avec Windows, donc ne rien savoir d'elles ne veut rien dire.
    /// </summary>
    public static Avis Donner(ApplicationStore application, DateTime? ouverture, ContexteAvis contexte)
    {
        if (ouverture is not { } vue || contexte.Maintenant - vue < Examen.Anciennete || EstEnService(application.Dossier, contexte.EnService)
            || Reponses.EstEcartee(contexte.Ecartees, Id(application), contexte.Maintenant))
            return Avis.Aucun;
        return new(NiveauAvis.PeutEtre, $"Pas ouverte depuis {Duree(contexte.Maintenant - vue)}",
            $"Dernière ouverture connue le {vue:dd/MM/yyyy}, d'après Windows. Elle se réinstalle depuis le Microsoft Store, sans ses données.");
    }

    /// <summary>« Je le garde » : plus d'avis sur ce programme, ici comme dans Suggestions, jusqu'à « Tout reproposer ».</summary>
    public static void Garder(ProgrammeInstalle programme) => Reponses.Jamais(Examen.IdProgramme(programme));

    public static void Garder(ApplicationStore application) => Reponses.Jamais(Id(application));

    private static string Id(ApplicationStore application) => $"store:{application.Famille}";

    [GeneratedRegex(@"\(64[- ]bits?\)|\bv?\d+(\.\d+)+\b", RegexOptions.IgnoreCase)]
    private static partial Regex Numeros();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Blancs();
}
