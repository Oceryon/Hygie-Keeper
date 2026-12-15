using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace Hygie.Coeur.Programmes;

/// <summary>Un logiciel pour lequel winget connaît une version plus récente.</summary>
public sealed record MiseAJour(string Nom, string Id, string Version, string Disponible, string Source)
{
    /// <summary>winget tronque les colonnes trop longues par « … » : un identifiant tronqué ne se cible pas.</summary>
    public bool IdComplet => !Id.EndsWith('…');
}

public sealed record ResultatMiseAJour(bool Reussi, int Code, string Message)
{
    /// <summary>winget ou l'installateur refuse de travailler en administrateur.</summary>
    public bool RefuseAdministrateur => (uint)Code is
        0x8A150056 or  // INSTALLER_PROHIBITS_ELEVATION
        0x8A15007D;    // ADMIN_CONTEXT_ACTION_PROHIBITED : logiciel installé pour le seul compte de l'utilisateur

    internal static ResultatMiseAJour Lire(int code, string message) => (uint)code switch
    {
        0x8A150109 or 0x8A15010B => new(true, code, "Fait, redémarre le PC pour finir"),  // REBOOT_REQUIRED_TO_FINISH, REBOOT_INITIATED
        // Recommencer n'y changera rien : dire quoi faire à la place.
        0x8A15008E => new(false, code, "La nouvelle version s'installe autrement : désinstalle l'ancienne, puis installe la nouvelle."),
        0x8A15002B => new(false, code, "winget ne sait pas lire la version installée : à mettre à jour depuis le logiciel."),
        _ => new(code == 0, code, message),
    };
}

/// <summary>
/// Mises à jour par winget, le gestionnaire de paquets de Windows. winget n'a pas de sortie JSON pour
/// « upgrade » : on lit son tableau à colonnes fixes, dont les intitulés suivent la langue de Windows
/// (Nom/ID/Version/Disponible/Source en français). Les positions des colonnes se prennent sur l'en-tête,
/// repéré par la ligne de tirets qui le suit.
/// </summary>
public static partial class MisesAJour
{
    private const string Commune = "--disable-interactivity --accept-source-agreements";

    public static async Task<IReadOnlyList<MiseAJour>> ListerAsync(CancellationToken jeton = default)
    {
        var (code, sortie) = await ExecuterAsync($"upgrade --include-unknown {Commune}", jeton);
        return Interpreter(code, sortie);
    }

    /// <summary>Les mêmes, sans les logiciels que l'utilisateur ne veut plus voir proposés.</summary>
    public static async Task<IReadOnlyList<MiseAJour>> ListerProposeesAsync(CancellationToken jeton = default)
    {
        var ecartees = Systeme.Preferences.Lire().MisesAJourEcartees;
        return (await ListerAsync(jeton)).Where(p => !ecartees.Contains(p.Id, StringComparer.OrdinalIgnoreCase)).ToList();
    }

    // Les deux seuls codes non nuls qui veulent dire « rien à mettre à jour » (winget error <code>).
    private const uint MiseAJourInapplicable = 0x8A15002B;  // UPDATE_NOT_APPLICABLE
    private const uint AucunPaquet = 0x8A150014;            // NO_APPLICATIONS_FOUND

    /// <summary>Une panne (source injoignable, winget abîmé) ne doit jamais passer pour « tout est à jour ».</summary>
    internal static IReadOnlyList<MiseAJour> Interpreter(int code, string sortie)
    {
        var liste = Analyser(sortie);
        if (liste.Count == 0 && code != 0 && (uint)code is not (MiseAJourInapplicable or AucunPaquet))
            throw new InvalidOperationException($"winget a échoué (code 0x{code:X8}) : {DerniereLigne(sortie)}");
        return liste;
    }

    /// <summary>
    /// Met à jour un paquet sans question (l'installateur peut tout de même demander l'élévation). Refusé parce
    /// qu'Hygie est administrateur, il est relancé avec des droits ordinaires.
    /// </summary>
    public static async Task<ResultatMiseAJour> MettreAJourAsync(string id, CancellationToken jeton = default)
    {
        var (code, sortie) = await ExecuterAsync(Commande(id), jeton);
        var resultat = ResultatMiseAJour.Lire(code, DerniereLigne(sortie));
        if (!resultat.RefuseAdministrateur || !Systeme.Privileges.EstAdministrateur())
            return resultat;
        try
        {
            (code, sortie) = await Systeme.Lancement.OrdinaireAsync(Executable(), Commande(id), DureeMaximale, jeton);
            Systeme.Suivi.Noter("winget", $"{id}, relancé avec des droits ordinaires : code 0x{code:X8}, {DerniereLigne(sortie)}");
            return ResultatMiseAJour.Lire(code, DerniereLigne(sortie));
        }
        catch (Exception e) when (e is InvalidOperationException or TimeoutException or IOException or UnauthorizedAccessException
            or System.Runtime.InteropServices.COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            Systeme.Suivi.NoterErreur("winget", e);
            return resultat with { Message = $"{resultat.Message} Relance avec des droits ordinaires impossible : {e.Message}" };
        }
    }

    private static readonly TimeSpan DureeMaximale = TimeSpan.FromMinutes(30);

    private static string Commande(string id) => $"upgrade --id \"{id}\" --exact --silent --accept-package-agreements {Commune}";

    /// <summary>Lit tous les tableaux d'une sortie de « winget upgrade ».</summary>
    public static IReadOnlyList<MiseAJour> Analyser(string sortie)
    {
        // La barre de progression se réécrit sur place par des retours chariot : seul le dernier état compte.
        var lignes = sortie.Replace("\r\n", "\n").Split('\n')
            .Select(l => l[(l.LastIndexOf('\r') + 1)..].TrimEnd())
            .ToList();
        var resultat = new List<MiseAJour>();
        for (int i = 1; i < lignes.Count; i++)
        {
            if (!Tirets().IsMatch(lignes[i]))
                continue;
            var debuts = Mot().Matches(lignes[i - 1]).Select(m => m.Index).ToArray();
            if (debuts.Length < 4)
                continue;
            for (i++; i < lignes.Count; i++)
            {
                var ligne = lignes[i];
                if (ligne.Length <= debuts[3])
                    break;
                var champs = Enumerable.Range(0, debuts.Length).Select(c => Champ(ligne, debuts, c)).ToArray();
                if (champs[1].Length == 0)
                    break;
                resultat.Add(new MiseAJour(champs[0], champs[1], champs[2], champs[3], champs.Length > 4 ? champs[4] : ""));
            }
        }
        return resultat;
    }

    private static string Champ(string ligne, int[] debuts, int colonne)
    {
        int debut = debuts[colonne];
        if (debut >= ligne.Length)
            return "";
        int fin = colonne + 1 < debuts.Length ? Math.Min(debuts[colonne + 1], ligne.Length) : ligne.Length;
        return ligne[debut..fin].Trim();
    }

    private static string DerniereLigne(string sortie) =>
        sortie.Replace("\r\n", "\n").Split('\n')
            .Select(l => l[(l.LastIndexOf('\r') + 1)..].Trim())
            .LastOrDefault(l => l.Length > 1 && !l.All(c => "-\\|/█▒ ".Contains(c))) ?? "";

    private static async Task<(int Code, string Sortie)> ExecuterAsync(string arguments, CancellationToken jeton)
    {
        var info = new ProcessStartInfo(Executable(), arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        long depart = Stopwatch.GetTimestamp();
        using var processus = Process.Start(info) ?? throw new InvalidOperationException("winget n'a pas pu être lancé.");
        var sortie = processus.StandardOutput.ReadToEndAsync(jeton);
        var erreurs = processus.StandardError.ReadToEndAsync(jeton);
        await processus.WaitForExitAsync(jeton);
        var texte = await sortie + await erreurs;
        Systeme.Suivi.NoterDuree("winget", $"{arguments} : code 0x{processus.ExitCode:X8}, {DerniereLigne(texte)}", depart, 60);
        if (processus.ExitCode != 0)
            Systeme.Suivi.Noter("winget", $"sortie complète : {(texte.Length > 4000 ? texte[^4000..] : texte)}");
        return (processus.ExitCode, texte);
    }

    /// <summary>
    /// Dans le dossier du paquet, que personne ne peut modifier. L'alias de même nom est dans le profil, où n'importe
    /// quel programme pourrait le remplacer : Hygie administrateur ne le lance jamais.
    /// </summary>
    internal static string Executable()
    {
        var paquet = new Windows.Management.Deployment.PackageManager().FindPackagesForUser("", "Microsoft.DesktopAppInstaller_8wekyb3d8bbwe").FirstOrDefault();
        if (paquet is not null && Path.Combine(paquet.InstalledPath, "winget.exe") is var direct && File.Exists(direct))
            return direct;
        if (Systeme.Privileges.EstAdministrateur())
            throw new InvalidOperationException("winget est introuvable dans son dossier d'origine : répare « Programme d'installation d'application » depuis le Microsoft Store.");
        var alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WindowsApps", "winget.exe");
        if (File.Exists(alias))
            return alias;
        throw new InvalidOperationException("winget est introuvable : installe « Programme d'installation d'application » depuis le Microsoft Store.");
    }

    [GeneratedRegex(@"^-{20,}$")]
    private static partial Regex Tirets();

    [GeneratedRegex(@"\S+")]
    private static partial Regex Mot();
}
