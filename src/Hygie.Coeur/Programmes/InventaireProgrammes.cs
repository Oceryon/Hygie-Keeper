using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Hygie.Coeur.Demarrage;

namespace Hygie.Coeur.Programmes;

public enum PorteeInstallation
{
    Utilisateur,
    Machine,
    Machine32,
}

public sealed partial record ProgrammeInstalle(
    string Nom,
    string? Editeur,
    string? Version,
    DateTime? DateInstallation,
    long? Taille,
    string? DossierInstallation,
    string CommandeDesinstallation,
    PorteeInstallation Portee,
    string CleRegistre)
{
    /// <summary>Fichier de l'icône, souvent le programme lui-même.</summary>
    public string? Icone { get; init; }

    /// <summary>Nom complet du paquet, pour une application que son éditeur distribue ainsi ; <see cref="CleRegistre"/> porte alors sa famille.</summary>
    public string? Paquet { get; init; }

    /// <summary>Posé dans le profil sans s'inscrire auprès de Windows : personne ne sait le désinstaller, et ce n'est pas une anomalie.</summary>
    public bool NonInscrit { get; init; }

    /// <summary>Rang de l'icône dans ce fichier ; négatif, c'est son numéro de ressource.</summary>
    public int RangIcone { get; init; }

    /// <summary>
    /// Application web installée par Edge ou Chrome dans un profil effacé depuis, souvent celui, jetable, d'un outil qui
    /// pilote le navigateur sans fenêtre : le navigateur est là, mais n'a plus rien à désinstaller.
    /// </summary>
    public bool ProfilDisparu => Profil().Match(CommandeDesinstallation) is { Success: true } m
        && Hygie.Coeur.Registre.NettoyageRegistre.CibleAbsente(Environment.ExpandEnvironmentVariables(m.Groups["dossier"].Value).TrimEnd('\\'));

    [GeneratedRegex("""
        "--user-data-dir=(?<dossier>[^"]+)"|--user-data-dir="(?<dossier>[^"]+)"|--user-data-dir=(?<dossier>[^"\s]+)
        """, RegexOptions.IgnoreCase)]
    private static partial Regex Profil();

    /// <summary>Faux quand l'entrée survit à un programme disparu (désinstallateur introuvable).</summary>
    public bool DesinstallateurPresent
    {
        get
        {
            if (Paquet is not null || NonInscrit)
                return Paquet is not null;
            var exe = LigneCommande.Resoudre(LigneCommande.Executable(CommandeDesinstallation));
            return (exe is null || !Hygie.Coeur.Registre.NettoyageRegistre.CibleAbsente(exe)) && !ProfilDisparu;
        }
    }
}

/// <summary>Racines injectées pour que les tests travaillent dans une clé jetable.</summary>
public sealed record SourcesProgrammes(RegistryKey Utilisateur, RegistryKey Machine)
{
    public static SourcesProgrammes Systeme() => new(
        Registry.CurrentUser,
        RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64));
}

/// <summary>
/// Programmes installés, lus comme le Panneau de configuration les lit : les clés Uninstall de
/// l'utilisateur, de la machine et de la machine en 32 bits. Les composants système, les mises à jour
/// et les entrées sans désinstallateur sont écartés. Les applications empaquetées (MSIX) n'y
/// figurent pas : voir <see cref="ApplicationsStore"/>.
/// </summary>
public sealed class InventaireProgrammes(SourcesProgrammes sources)
{
    public const string Desinstallation = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
    public const string Desinstallation32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";

    private static readonly string[] TypesMiseAJour = ["Update", "Hotfix", "Security Update", "Service Pack"];

    internal IEnumerable<(RegistryKey Racine, string Cle, PorteeInstallation Portee)> Emplacements() =>
    [
        (sources.Utilisateur, Desinstallation, PorteeInstallation.Utilisateur),
        (sources.Machine, Desinstallation, PorteeInstallation.Machine),
        (sources.Machine, Desinstallation32, PorteeInstallation.Machine32),
    ];

    public RegistryKey Racine(PorteeInstallation portee) =>
        portee == PorteeInstallation.Utilisateur ? sources.Utilisateur : sources.Machine;

    public SourcesProgrammes Sources => sources;

    public IReadOnlyList<ProgrammeInstalle> Lister() =>
        ListerTout()
            .GroupBy(p => (p.Nom.ToLowerInvariant(), p.Version))
            // Une entrée morte ne cache pas celle, vivante, de même nom.
            .Select(g => g.FirstOrDefault(p => p.DesinstallateurPresent) ?? g.First())
            .OrderBy(p => p.Nom, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    /// <summary>Toutes les entrées, sans réunir celles de même nom et de même version.</summary>
    internal List<ProgrammeInstalle> ListerTout()
    {
        var programmes = new List<ProgrammeInstalle>();
        foreach (var (racine, chemin, portee) in Emplacements())
        {
            using var cles = racine.OpenSubKey(chemin);
            if (cles is null)
                continue;
            foreach (var id in cles.GetSubKeyNames())
            {
                using var cle = Hygie.Coeur.Securite.PointsFaibles.Ouvrir(cles, id);
                var programme = cle is null ? null : Lire(cle, $@"{chemin}\{id}", portee);
                if (programme is not null)
                    programmes.Add(programme);
            }
        }
        return programmes;
    }

    /// <summary>« C:/Outil » et « C:\PROGRA~1\Outil » désignent un dossier que Windows nomme autrement : comparés tels quels, ils n'en contiendraient aucun fichier.</summary>
    internal static string? Emplacement(string? brut)
    {
        var dossier = brut?.Trim().Trim('"');
        if (!string.IsNullOrEmpty(dossier) && Path.IsPathFullyQualified(dossier))
            try { dossier = Path.GetFullPath(dossier); }
            catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException) { }
        return dossier?.TrimEnd('\\');
    }

    internal static ProgrammeInstalle? Lire(RegistryKey cle, string chemin, PorteeInstallation portee)
    {
        if (cle.GetValue("DisplayName") is not string nom || string.IsNullOrWhiteSpace(nom))
            return null;
        if (cle.GetValue("SystemComponent") is 1 || cle.GetValue("ParentKeyName") is string)
            return null;
        if (cle.GetValue("ReleaseType") is string type && TypesMiseAJour.Contains(type, StringComparer.OrdinalIgnoreCase))
            return null;
        if (cle.GetValue("UninstallString") is not string commande || string.IsNullOrWhiteSpace(commande))
            return null;

        DateTime? date = DateTime.TryParseExact(cle.GetValue("InstallDate") as string, "yyyyMMdd",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        long? taille = cle.GetValue("EstimatedSize") is int ko && ko > 0 ? ko * 1024L : null;
        var dossier = Emplacement(cle.GetValue("InstallLocation") as string);

        // « C:\Outil\outil.exe,-101 » ; un nom de dossier peut aussi contenir une virgule.
        var icone = (cle.GetValue("DisplayIcon") as string)?.Trim() ?? "";
        int virgule = icone.LastIndexOf(',');
        bool avecRang = int.TryParse(virgule < 0 ? "" : icone[(virgule + 1)..], NumberStyles.AllowLeadingSign | NumberStyles.AllowLeadingWhite, CultureInfo.InvariantCulture, out int rang);
        if (avecRang)
            icone = icone[..virgule];

        return new ProgrammeInstalle(
            nom.Trim(),
            (cle.GetValue("Publisher") as string)?.Trim() is { Length: > 0 } editeur ? editeur : null,
            cle.GetValue("DisplayVersion") as string,
            date,
            taille,
            string.IsNullOrEmpty(dossier) ? null : dossier,
            commande.Trim(),
            portee,
            chemin)
        {
            Icone = icone.Trim().Trim('"') is { Length: > 0 } fichier ? fichier : null,
            RangIcone = avecRang ? rang : 0,
        };
    }

    /// <summary>Le programme est-il toujours là, avec de quoi le désinstaller ?</summary>
    public bool EstInstalle(ProgrammeInstalle programme)
    {
        using var cle = Racine(programme.Portee).OpenSubKey(programme.CleRegistre);
        return cle is not null && Lire(cle, programme.CleRegistre, programme.Portee)?.DesinstallateurPresent == true;
    }

    private static long _derniere = long.MinValue;

    /// <summary>Une désinstallation demandée ici tourne, ou vient de finir : son désinstallateur n'est pas un inconnu.</summary>
    internal static bool DesinstallationRecente => _derniere != long.MinValue && Environment.TickCount64 - _derniere < 120_000;

    /// <summary>
    /// Lance le désinstallateur du programme et attend qu'il ait fini, lui et ceux qu'il lance : beaucoup se recopient
    /// ailleurs et rendent la main tout de suite. Son code de sortie ne prouve rien : c'est la liste de Windows qui tranche.
    /// </summary>
    /// <returns>Vrai si le programme n'est plus installé.</returns>
    public async Task<bool> DesinstallerAsync(ProgrammeInstalle programme, CancellationToken jeton = default)
    {
        if (programme.Paquet is { } paquet)
            return await ApplicationsStore.DesinstallerAsync(paquet) is { } refus ? throw new InvalidOperationException(refus) : true;
        var (executable, arguments) = Decouper(programme.CommandeDesinstallation);
        executable = LigneCommande.Resoudre(executable) ?? executable;
        int premier;
        if (Systeme.Privileges.EstAdministrateur() && !AuxDroitsDHygie(programme.Portee, executable))
        {
            Systeme.Suivi.Noter("désinstallation", $"{programme.Nom} : lancée avec des droits ordinaires, "
                + (programme.Portee == PorteeInstallation.Utilisateur ? "sa commande est inscrite dans ton compte, où tout programme peut la changer" : $"{executable} peut être remplacé par n'importe quel programme"));
            premier = await Task.Run(() => Systeme.Lancement.OrdinaireSuivi(executable, arguments), jeton)
                ?? throw new InvalidOperationException("Le désinstallateur n'a pas démarré : la question de Windows a été refusée, ou est restée sans réponse.");
        }
        else
            using (var processus = Process.Start(new ProcessStartInfo(executable, arguments) { UseShellExecute = true })
                ?? throw new InvalidOperationException("Le désinstallateur n'a pas démarré."))
                premier = processus.Id;
        long depart = System.Diagnostics.Stopwatch.GetTimestamp();
        var suite = new SuiteDeProcessus(premier, Supervision.TableProcessus.Lire);
        long sorti = 0, fini = 0;
        while (true)
        {
            _derniere = Environment.TickCount64;
            bool vivante = await Task.Run(suite.Vivante, jeton), installe = EstInstalle(programme);
            if (!installe && sorti == 0)
                sorti = Environment.TickCount64;
            if (!vivante && fini == 0)
                fini = Environment.TickCount64;
            // Parti de la liste, il peut rester des fichiers à effacer ; mais un sondage ouvert dans le navigateur durerait toujours.
            if (sorti != 0 && (!vivante || Environment.TickCount64 - sorti > 20_000))
                break;
            // Plus rien ne tourne et il est toujours là : annulé, ou confié à un service de Windows qui finit seul.
            if (fini != 0 && Environment.TickCount64 - fini > 8_000)
                break;
            await Task.Delay(400, jeton);
        }
        Systeme.Suivi.NoterDuree("désinstallation", $"{programme.Nom} ({executable} {arguments}) : {(sorti != 0 ? "retiré" : "toujours installé")}", depart, double.MaxValue);
        return sorti != 0;
    }

    /// <summary>
    /// Hygie administrateur ne donne ses droits à un désinstallateur que si Windows garde sa commande et son fichier hors
    /// de portée des autres programmes. Les autres démarrent avec des droits ordinaires et demandent les leurs eux-mêmes.
    /// </summary>
    internal static bool AuxDroitsDHygie(PorteeInstallation portee, string executable) =>
        portee != PorteeInstallation.Utilisateur && Systeme.Emplacement.EstProtege(executable);

    internal static (string Executable, string Arguments) Decouper(string commande)
    {
        // Variables développées d'abord : sinon l'exécutable ne se retrouve plus dans la commande, et ses arguments se perdent.
        var texte = Environment.ExpandEnvironmentVariables(commande).Trim();
        var executable = LigneCommande.Executable(texte) ?? texte;
        var ecrit = texte.Contains(executable, StringComparison.OrdinalIgnoreCase) ? executable : Path.ChangeExtension(executable, null);
        int debut = texte.IndexOf(ecrit, StringComparison.OrdinalIgnoreCase);
        var reste = debut < 0 ? "" : texte[(debut + ecrit.Length)..];
        return (executable, reste.TrimStart('"').Trim());
    }
}
