using System.Diagnostics;

namespace Hygie.Coeur.Programmes;

/// <summary>
/// Les programmes que le Panneau de configuration ne connaît pas, et qu'on cherche pourtant dans la même liste : ceux que
/// leur éditeur distribue en paquet Windows, et Claude Code, qui se pose dans le profil sans s'inscrire nulle part.
/// </summary>
public static class ProgrammesAPart
{
    /// <summary>La liste de Windows, et ceux-là à leur place dans l'ordre.</summary>
    public static IReadOnlyList<ProgrammeInstalle> Completer(IReadOnlyList<ProgrammeInstalle> liste) =>
        Completer(liste, ApplicationsStore.Lister().Where(a => a.HorsDuStore).Select(a => a.EnProgramme()), LieuxOccupation.Systeme());

    internal static IReadOnlyList<ProgrammeInstalle> Completer(IReadOnlyList<ProgrammeInstalle> liste, IEnumerable<ProgrammeInstalle> paquets, LieuxOccupation lieux)
    {
        var tous = liste.Concat(paquets.Where(p => !liste.Any(l => l.Nom.Equals(p.Nom, StringComparison.OrdinalIgnoreCase)))).ToList();
        // L'application de bureau porte déjà Claude Code avec elle : une seule ligne pour les deux.
        if (!tous.Any(Occupation.EstClaude) && ClaudeCode(lieux) is { } seul)
            tous.Add(seul);
        return tous.OrderBy(p => p.Nom, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static ProgrammeInstalle? ClaudeCode(LieuxOccupation lieux)
    {
        var fichier = new[] { Path.Combine(lieux.Profil, ".local", "bin", "claude.exe"), Path.Combine(lieux.Itinerant, "npm", "claude.cmd") }.FirstOrDefault(File.Exists);
        if (fichier is null)
            return null;
        bool exe = fichier.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        return new("Claude Code", "Anthropic", exe ? FileVersionInfo.GetVersionInfo(fichier).ProductVersion : null, File.GetCreationTime(fichier),
            exe ? new FileInfo(fichier).Length : null, null, "", PorteeInstallation.Utilisateur, fichier) { NonInscrit = true, Icone = exe ? fichier : null };
    }
}
