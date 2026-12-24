using System.Text.Json;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Suggestions;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Programmes;

/// <param name="Quoi">« Le programme », « Ses données », « Arbre de travail : essai ».</param>
/// <param name="Detail">Ce qui aide à le reconnaître ; vide si le nom suffit.</param>
public sealed record LieuOccupe(string Quoi, string Chemin, long Taille, string Detail = "");

/// <summary>Les dossiers à regarder, injectés pour que les essais n'aillent pas lire le vrai profil.</summary>
public sealed record LieuxOccupation(string Profil, string Local, string Itinerant, string LocalBas, string Commun, string Passage)
{
    public static LieuxOccupation Systeme()
    {
        static string De(Environment.SpecialFolder d) => Environment.GetFolderPath(d);
        var profil = De(Environment.SpecialFolder.UserProfile);
        return new(profil, De(Environment.SpecialFolder.LocalApplicationData), De(Environment.SpecialFolder.ApplicationData), Path.Combine(profil, "AppData", "LocalLow"),
            De(Environment.SpecialFolder.CommonApplicationData), Path.GetTempPath());
    }
}

/// <summary>
/// Toute la place que prend un programme : son dossier, et ce qu'il range ailleurs. Windows n'annonce que le premier, qui est
/// souvent le plus petit. Hygie montre et n'efface rien : ces dossiers portent aussi des réglages et du travail.
/// </summary>
public static class Occupation
{
    public static IReadOnlyList<LieuOccupe> Peser(ProgrammeInstalle programme, CancellationToken jeton = default) => Peser(programme, LieuxOccupation.Systeme(), jeton);

    internal static IReadOnlyList<LieuOccupe> Peser(ProgrammeInstalle programme, LieuxOccupation lieux, CancellationToken jeton)
    {
        // Le premier qui nomme un dossier a raison : les endroits connus passent avant ceux trouvés à leur nom.
        var endroits = (EstClaude(programme) ? DeClaude(lieux) : []).Concat(DuProgramme(programme, lieux))
            .Select(e => e with { Chemin = Path.GetFullPath(e.Chemin).TrimEnd('\\') })
            .Where(e => Directory.Exists(e.Chemin) || File.Exists(e.Chemin))
            .DistinctBy(e => e.Chemin, StringComparer.OrdinalIgnoreCase).ToList();
        return endroits.Select(e => e with { Taille = Taille(e.Chemin, endroits, jeton) }).Where(e => e.Taille > 0)
            .OrderByDescending(e => e.Taille).ToList();
    }

    /// <summary>Ce que contient ce dossier, sans ce qu'une autre ligne compte déjà.</summary>
    private static long Taille(string chemin, List<LieuOccupe> endroits, CancellationToken jeton)
    {
        if (File.Exists(chemin))
            return Lire(new FileInfo(chemin));
        return ExplorateurFichiers.Fichiers(new DirectoryInfo(chemin), "*", true, jeton, d => endroits.Any(e => Chemins.Egaux(e.Chemin, d.FullName))).Sum(Lire);

        static long Lire(FileInfo f)
        {
            try { return f.Length; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
        }
    }

    private static IEnumerable<LieuOccupe> DuProgramme(ProgrammeInstalle p, LieuxOccupation lieux)
    {
        if (DernierUsage.Dossier(p) is { } dossier)
            yield return new("Le programme", dossier, 0);
        if (p.Paquet is not null)
            yield return new("Ses données", Path.Combine(lieux.Local, "Packages", p.CleRegistre), 0);
        // Un nom de moins de trois lettres, ou celui de Windows, désignerait le dossier d'un autre.
        foreach (var nom in RechercheRestes.Noms(p).Where(n => !Communs.Contains(n)))
            foreach (var racine in new[] { lieux.Local, lieux.Itinerant, lieux.LocalBas, lieux.Commun })
            {
                yield return new("Ses données", Path.Combine(racine, nom), 0);
                if (p.Editeur is { } e && RechercheRestes.Nettoyer(e) is { Length: >= 3 } editeur)
                    yield return new("Ses données", Path.Combine(racine, editeur, nom), 0);
            }
    }

    /// <summary>Des dossiers que tous se partagent.</summary>
    private static readonly HashSet<string> Communs = new(StringComparer.OrdinalIgnoreCase) { "Microsoft", "Windows", "Packages", "Programs", "Temp", "Common Files", "Package Cache" };

    // --- Claude ---

    /// <summary>L'application et Claude Code partagent leurs dossiers.</summary>
    public static bool EstClaude(ProgrammeInstalle p) => p.Nom.Equals("Claude", StringComparison.OrdinalIgnoreCase) || p.Nom.StartsWith("Claude Code", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<LieuOccupe> DeClaude(LieuxOccupation l)
    {
        var racines = new[] { Path.Combine(l.Local, "Claude-Data"), Path.Combine(l.Local, "Claude-3p"), Path.Combine(l.Local, "Claude Nest-3p"), Path.Combine(l.Local, "Claude"), Path.Combine(l.Itinerant, "Claude") }
            // Installée en paquet, l'application écrit dans une copie d'AppData que Windows lui réserve.
            .Concat(Sous(Path.Combine(l.Local, "Packages")).Where(d => Path.GetFileName(d).StartsWith("Claude_", StringComparison.OrdinalIgnoreCase))
                .SelectMany(d => new[] { Path.Combine(d, "LocalCache", "Roaming", "Claude"), Path.Combine(d, "LocalCache", "Local", "Claude") })).ToList();
        foreach (var racine in racines)
        {
            foreach (var d in Sous(racine).Prepend(racine))
            {
                yield return new("Sa machine virtuelle", Path.Combine(d, "vm_bundles"), 0, "Un petit système à part, où Claude lance certaines tâches.");
                yield return new("Claude Code, dans l'application", Path.Combine(d, "claude-code"), 0);
                yield return new("Claude Code, pour la machine virtuelle", Path.Combine(d, "claude-code-vm"), 0);
                yield return new("Copie des pages affichées", Path.Combine(d, "Cache"), 0, "Se refait toute seule.");
            }
            yield return new("Données de l'application", racine, 0, "Sessions, réglages et connexion : à ne pas effacer à la main.");
        }
        yield return new("Historique des conversations", Path.Combine(l.Profil, ".claude", "projects"), 0, "De Claude Code, avec la mémoire de chaque projet.");
        yield return new("Réglages et greffons", Path.Combine(l.Profil, ".claude"), 0);
        yield return new("Claude Code, en ligne de commande", Path.Combine(l.Profil, ".local", "share", "claude"), 0);
        yield return new("Claude Code, en ligne de commande", Path.Combine(l.Profil, ".local", "bin", "claude.exe"), 0);
        yield return new("Claude Code, en ligne de commande", Path.Combine(l.Itinerant, "npm", "node_modules", "@anthropic-ai", "claude-code"), 0);
        yield return new("Fichiers de passage", Path.Combine(l.Passage, "claude"), 0, "Le brouillon des sessions.");
        foreach (var arbre in ArbresDeTravail(Path.Combine(l.Profil, ".claude.json")))
            yield return new($"Arbre de travail : {Path.GetFileName(arbre)}", arbre, 0, $"Une copie du projet « {Path.GetFileName(Projet(arbre))} », touchée le {Directory.GetLastWriteTime(arbre):dd/MM/yyyy}.");
    }

    private const string Rangement = @"\.claude\worktrees";

    private static string Projet(string arbre) => arbre[..arbre.LastIndexOf(Rangement, StringComparison.OrdinalIgnoreCase)];

    /// <summary>Claude Code tient la liste des projets où il a servi ; ses copies de travail sont rangées dans chacun.</summary>
    internal static IReadOnlyList<string> ArbresDeTravail(string reglages)
    {
        if (!File.Exists(reglages))
            return [];
        try
        {
            using var json = JsonDocument.Parse(Supervision.Releves.Partage(reglages));
            if (json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty("projects", out var projets) || projets.ValueKind != JsonValueKind.Object)
                return [];
            return projets.EnumerateObject().Select(p => p.Name.Replace('/', '\\').TrimEnd('\\'))
                // Un partage du réseau ferait attendre, et dirait à un autre poste qu'on regarde.
                .Where(p => Path.IsPathFullyQualified(p) && !p.StartsWith(@"\\", StringComparison.Ordinal))
                // Un projet peut être lui-même une de ces copies, ou un dossier dans l'une d'elles.
                .Select(p => p.IndexOf(Rangement, StringComparison.OrdinalIgnoreCase) is >= 0 and var coupe ? p[..coupe] : p)
                .Distinct(StringComparer.OrdinalIgnoreCase).SelectMany(p => Sous(p + Rangement)).ToList();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            Suivi.NoterErreur("arbres de travail", e);
            return [];
        }
    }

    private static string[] Sous(string dossier)
    {
        try { return Directory.Exists(dossier) ? Directory.GetDirectories(dossier) : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }
}
