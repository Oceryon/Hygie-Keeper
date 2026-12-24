using System.Diagnostics;
using System.Text;
using Microsoft.Win32;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Developpement;

/// <summary>Ce qui n'existe que sur ce PC dans un dépôt git.</summary>
/// <param name="Modifies">Fichiers changés, pas encore dans un commit.</param>
/// <param name="Nouveaux">Fichiers que git ne suit pas et n'ignore pas.</param>
/// <param name="NonEnvoyes">Commits absents de tout dépôt distant connu.</param>
/// <param name="SansDistant">Aucun dépôt distant : rien n'a jamais quitté ce PC.</param>
public sealed record EtatGit(string Branche, int Modifies, int Nouveaux, int NonEnvoyes, int MisDeCote, bool SansDistant)
{
    public bool ToutEstAilleurs => Modifies + Nouveaux + NonEnvoyes + MisDeCote == 0 && !SansDistant;

    public string Phrase()
    {
        if (ToutEstAilleurs)
            return "Tout est enregistré et envoyé.";
        var restes = new List<string>();
        if (Modifies > 0)
            restes.Add(Mots.Nombre(Modifies, "fichier modifié", "fichiers modifiés"));
        if (Nouveaux > 0)
            restes.Add(Mots.Nombre(Nouveaux, "fichier nouveau", "fichiers nouveaux"));
        if (NonEnvoyes > 0 && !SansDistant)
            restes.Add(Mots.Nombre(NonEnvoyes, "commit non envoyé", "commits non envoyés"));
        if (MisDeCote > 0)
            restes.Add($"{MisDeCote:N0} mis de côté (stash)");
        var seul = SansDistant ? "Ce dépôt n'existe que sur ce PC." : "";
        return restes.Count == 0 ? seul : $"Seulement sur ce PC : {string.Join(", ", restes)}. {seul}".TrimEnd();
    }
}

/// <summary>
/// Interroge git sans rien écrire. Un dépôt reçu d'ailleurs peut nommer, dans sa propre configuration, des commandes que
/// git lance en le lisant : celui qui en contient n'est pas interrogé, et git ne tourne jamais en administrateur.
/// </summary>
public static class LecteurGit
{
    private static readonly TimeSpan Limite = TimeSpan.FromSeconds(40);

    /// <summary>Ce que git lancerait ou irait lire ailleurs, dans la configuration d'un dépôt.</summary>
    private static readonly string[] SectionsQuiLancent = ["filter", "include", "includeif"];
    private static readonly string[] ClesQuiLancent = ["fsmonitor", "worktreeconfig", "sshcommand", "attributesfile", "promisor", "partialclone"];
    private static readonly string[] Adresses = ["url", "pushurl"];

    /// <summary>Le git installé pour tous ; ceux du profil, n'importe quel programme peut les remplacer.</summary>
    public static string? Programme()
    {
        using var cle = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\GitForWindows");
        return cle?.GetValue("InstallPath") is string dossier && Path.Combine(dossier, "cmd", "git.exe") is var git && File.Exists(git) ? git : null;
    }

    /// <summary>Le dossier de git d'un projet, qu'il soit dedans ou, pour un arbre de travail, chez le dépôt principal.</summary>
    internal static string? DossierGit(string projet)
    {
        var git = Path.Combine(projet, ".git");
        if (Directory.Exists(git))
            return git;
        return LirePetit(git) is { } texte && texte.StartsWith("gitdir:", StringComparison.Ordinal) ? Rejoindre(projet, texte["gitdir:".Length..]) : null;
    }

    /// <summary>Un chemin écrit dans un dépôt ne mène jamais sur le réseau : l'ouvrir y enverrait les identifiants de Windows.</summary>
    private static string? Rejoindre(string depart, string chemin)
    {
        try
        {
            var complet = Path.GetFullPath(chemin.Trim(), depart);
            return complet.StartsWith(@"\\", StringComparison.Ordinal) ? null : complet;
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    /// <summary>Un arbre de travail secondaire (worktree) : son .git est un fichier qui mène au dépôt principal.</summary>
    internal static bool EstUnArbre(string projet) =>
        File.Exists(Path.Combine(projet, ".git")) && DossierGit(projet) is { } git && Path.GetFileName(Path.GetDirectoryName(git)) == "worktrees";

    /// <summary>Le dossier du dépôt dont dépend cet arbre de travail.</summary>
    internal static string? DepotPrincipal(string arbre) =>
        DossierGit(arbre) is { } git && LirePetit(Path.Combine(git, "commondir")) is { } commun ? Path.GetDirectoryName(Rejoindre(git, commun)) : null;

    /// <summary>La commande qui retire cet arbre : git la refuse s'il y reste un fichier modifié ou nouveau, et garde la branche.</summary>
    public static string? CommandeRetrait(string arbre) => DepotPrincipal(arbre) is { } depot && !$"{depot}{arbre}".Any(c => c is '$' or '`' or '"' or '%' || char.IsControl(c)) ? $"git -C \"{depot}\" worktree remove \"{arbre}\"" : null;

    internal static bool ConfigurationSure(string texte)
    {
        foreach (var brute in texte.Split('\n'))
        {
            var ligne = brute.Trim();
            // Git accepte une clé sur la ligne de sa section : on regarde aussi ce qui suit le crochet.
            if (ligne.StartsWith('['))
            {
                int fin = ligne.IndexOf(']');
                var section = (fin < 0 ? ligne[1..] : ligne[1..fin]).Split([' ', '\t', '"', '.'], 2)[0];
                if (SectionsQuiLancent.Contains(section, StringComparer.OrdinalIgnoreCase))
                    return false;
                ligne = fin < 0 ? "" : ligne[(fin + 1)..].Trim();
            }
            var cle = ligne.Split(['=', ' ', '\t'], 2)[0];
            if (ClesQuiLancent.Contains(cle, StringComparer.OrdinalIgnoreCase))
                return false;
            // Une adresse de dépôt distant ne sert pas ici ; tout autre chemin du réseau, git irait le lire.
            var valeur = ligne[(ligne.IndexOf('=') + 1)..].Replace("\"", "", StringComparison.Ordinal).Replace('\\', '/').Trim();
            if (!Adresses.Contains(cle, StringComparer.OrdinalIgnoreCase) && (valeur.StartsWith("//", StringComparison.Ordinal) || valeur.EndsWith('/') && ligne.EndsWith('\\')))
                return false;
        }
        return true;
    }

    private static bool EstSur(string projet)
    {
        if (DossierGit(projet) is not { } git || !Directory.Exists(git))
            return false;
        var commun = LirePetit(Path.Combine(git, "commondir")) is { } c ? Rejoindre(git, c) : git;
        // Des objets rangés ailleurs : le chemin peut mener sur le réseau, et le dossier visé en nommer un autre.
        return commun is not null && !File.Exists(Path.Combine(commun, "objects", "info", "alternates")) && LirePetit(Path.Combine(commun, "config")) is { } config && ConfigurationSure(config);
    }

    private static string? LirePetit(string fichier)
    {
        try { return new FileInfo(fichier) is { Exists: true, Length: < 1 << 20 } ? File.ReadAllText(fichier) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Nul si git manque, refuse ce dépôt, ou s'il vaut mieux ne pas l'interroger.</summary>
    public static async Task<EtatGit?> LireAsync(string projet, CancellationToken jeton)
    {
        if (await DemanderAsync(projet, "status --porcelain=v2 --branch --show-stash --ignore-submodules=all --untracked-files=normal", jeton) is not { } etat)
            return null;
        var distants = await DemanderAsync(projet, "remote", jeton);
        var restes = await DemanderAsync(projet, "rev-list --count HEAD --branches --not --remotes", jeton);
        return Comprendre(etat, distants, restes);
    }

    /// <summary>Des fichiers de ce dossier font-ils partie du dépôt ? Nul si on ne peut pas le savoir.</summary>
    public static async Task<bool?> SuitAsync(string projet, string dossier, CancellationToken jeton) =>
        Path.GetRelativePath(projet, dossier).Replace('\\', '/') is var relatif && relatif.Contains('"') ? null
            : await DemanderAsync(projet, $"ls-files -- \":(literal){relatif}\"", jeton) is { } suivis ? suivis.Trim().Length > 0 : null;

    internal static EtatGit Comprendre(string etat, string? distants, string? restes)
    {
        var lignes = etat.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string Entete(string nom) => lignes.FirstOrDefault(l => l.StartsWith($"# {nom} ", StringComparison.Ordinal))?[(nom.Length + 3)..] ?? "";
        return new(Entete("branch.head"), lignes.Count(l => l[0] is '1' or '2' or 'u'), lignes.Count(l => l[0] == '?'),
            int.TryParse(restes?.Trim(), out int n) ? n : 0, int.TryParse(Entete("stash"), out int cote) ? cote : 0, distants is not null && distants.Trim().Length == 0);
    }

    private static async Task<string?> DemanderAsync(string projet, string question, CancellationToken jeton)
    {
        if (Programme() is not { } git || projet.Contains('"') || !EstSur(projet))
            return null;
        // Un « \ » final échapperait le guillemet qui le suit.
        var arguments = $"--no-optional-locks -c core.fsmonitor=false -c core.quotepath=false -C \"{Path.TrimEndingDirectorySeparator(projet)}\" {question}";
        try
        {
            var (code, sortie) = Privileges.EstAdministrateur() ? await Lancement.OrdinaireAsync(git, arguments, Limite, jeton) : await LancerAsync(git, arguments, jeton);
            return code == 0 ? sortie : null;
        }
        catch (Exception e) when (e is TimeoutException || ErreurWindows.Est(e))
        {
            Suivi.NoterErreur("git", e);
            return null;
        }
    }

    private static async Task<(int, string)> LancerAsync(string git, string arguments, CancellationToken jeton)
    {
        using var processus = Process.Start(new ProcessStartInfo(git, arguments)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = Environment.SystemDirectory,
        }) ?? throw new InvalidOperationException("git n'a pas pu être lancé.");
        using var delai = CancellationTokenSource.CreateLinkedTokenSource(jeton);
        delai.CancelAfter(Limite);
        try
        {
            var erreurs = processus.StandardError.ReadToEndAsync(delai.Token);
            var sortie = await processus.StandardOutput.ReadToEndAsync(delai.Token);
            await erreurs;
            await processus.WaitForExitAsync(delai.Token);
            return (processus.ExitCode, sortie);
        }
        catch (OperationCanceledException)
        {
            try { processus.Kill(); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            jeton.ThrowIfCancellationRequested();
            throw new TimeoutException($"pas de réponse après {Limite.TotalSeconds:0} secondes.");
        }
    }
}
