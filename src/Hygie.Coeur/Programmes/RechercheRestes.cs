using System.Text.RegularExpressions;
using Microsoft.Win32;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Programmes;

public enum TypeReste
{
    Dossier,
    CleRegistre,
    Raccourci,
}

public sealed record Reste(TypeReste Type, string Chemin, long Taille, string Raison, RegistryKey? Racine = null, string? SousCle = null);

/// <summary>
/// Restes laissés par un programme désinstallé. Prudence d'abord : on ne cherche que des noms exacts
/// (nom du programme, éventuellement sous le dossier de l'éditeur), jamais un dossier racine, jamais
/// sous Windows, jamais pour un programme de Microsoft, jamais une clé réservée du registre. Les dossiers
/// partent à la Corbeille et les clés sont exportées en .reg avant suppression.
/// </summary>
public sealed partial class RechercheRestes(InventaireProgrammes inventaire, IReadOnlyList<string> basesDossiers)
{
    public static IReadOnlyList<string> BasesSysteme()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return
        [
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            local,
            Path.Combine(local, "Programs"),
        ];
    }

    /// <summary>Noms de clés directement sous Software qu'aucun programme ne doit faire supprimer.</summary>
    private static readonly HashSet<string> ClesReservees = new(StringComparer.OrdinalIgnoreCase)
    {
        "Classes", "Clients", "Microsoft", "Policies", "RegisteredApplications", "Wow6432Node", "WOW6432Node",
        "ODBC", "Intel", "AMD", "NVIDIA Corporation", "Google", "Mozilla", "Khronos", "Partner", "DefaultUserEnvironment",
    };

    public IReadOnlyList<Reste> Chercher(ProgrammeInstalle programme)
    {
        if (EstMicrosoft(programme))
            return [];
        var installes = inventaire.ListerTout();
        var encore = installes.FirstOrDefault(p => MemeEntree(p, programme));
        if (encore is not null && encore.DesinstallateurPresent)
            throw new InvalidOperationException($"« {programme.Nom} » est toujours installé : désinstalle-le d'abord.");

        var restes = new List<Reste>();
        var vus = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ailleurs = installes.Where(p => !MemeEntree(p, programme)).ToList();
        // « Outil 2.1 » et « Outil 2.3 » ont le même nom court, donc les mêmes dossiers : s'il en reste un, il les garde.
        var noms = Noms(programme).Except(ailleurs.SelectMany(Noms), StringComparer.OrdinalIgnoreCase).ToList();
        // Dossiers d'installation des autres programmes : un candidat qui en contient un est écarté.
        var autres = ailleurs
            .Where(p => p.DossierInstallation is not null)
            .Select(p => Path.TrimEndingDirectorySeparator(p.DossierInstallation!) + Path.DirectorySeparatorChar)
            .ToList();

        void AjouterDossier(string chemin, string raison)
        {
            chemin = Path.TrimEndingDirectorySeparator(chemin);
            var prefixe = chemin + Path.DirectorySeparatorChar;
            if (autres.Any(a => a.StartsWith(prefixe, StringComparison.OrdinalIgnoreCase)))
                return;
            if (Directory.Exists(chemin) && EstDossierSur(chemin) && vus.Add(chemin))
                restes.Add(new Reste(TypeReste.Dossier, chemin, Taille(chemin), raison));
        }

        if (programme.DossierInstallation is { } installation)
            AjouterDossier(installation, "Dossier d'installation");
        foreach (var baseDossier in basesDossiers)
            foreach (var nom in noms)
            {
                AjouterDossier(Path.Combine(baseDossier, nom), "Dossier au nom du programme");
                if (programme.Editeur is { } editeur && Nettoyer(editeur) is { Length: >= 3 } dossierEditeur)
                    AjouterDossier(Path.Combine(baseDossier, dossierEditeur, nom), "Dossier au nom du programme, chez son éditeur");
            }

        var sources = inventaire.Sources;
        void AjouterCle(RegistryKey racine, string sousCle, string raison)
        {
            using var cle = racine.OpenSubKey(sousCle);
            if (cle is not null && vus.Add($@"{racine.Name}\{sousCle}"))
                restes.Add(new Reste(TypeReste.CleRegistre, $@"{racine.Name}\{sousCle}", 0, raison, racine, sousCle));
        }

        if (encore is not null)
            AjouterCle(inventaire.Racine(programme.Portee), programme.CleRegistre, "Entrée de désinstallation orpheline");
        foreach (var (racine, logiciels) in new[] { (sources.Utilisateur, "Software"), (sources.Machine, "Software"), (sources.Machine, @"Software\WOW6432Node") })
            foreach (var nom in noms.Where(n => !ClesReservees.Contains(n)))
            {
                if (programme.Editeur is { } editeur && Nettoyer(editeur) is { Length: >= 3 } cleEditeur && !ClesReservees.Contains(cleEditeur))
                    AjouterCle(racine, $@"{logiciels}\{cleEditeur}\{nom}", "Réglages du programme, chez son éditeur");
                AjouterCle(racine, $@"{logiciels}\{nom}", "Réglages au nom du programme");
            }
        return restes;
    }

    public static (int Retires, List<string> Sauvegardes) Supprimer(IEnumerable<Reste> restes, string? journaux = null)
    {
        int retires = 0;
        var sauvegardes = new List<string>();
        var liste = restes.ToList();
        var dossiers = liste.Where(r => r.Type is TypeReste.Dossier or TypeReste.Raccourci).ToList();
        if (dossiers.Count > 0)
        {
            Corbeille.Envoyer(dossiers.Select(d => d.Chemin));
            var partis = dossiers.Where(d => !Directory.Exists(d.Chemin) && !File.Exists(d.Chemin)).ToList();
            retires += partis.Count;
            Nettoyage.JournalNettoyage.NoterCorbeille("Restes de programmes", partis.Select(d => (d.Chemin, d.Taille)), journaux);
        }
        foreach (var cle in liste.Where(r => r.Type == TypeReste.CleRegistre && r.Racine is not null))
        {
            sauvegardes.Add(Sauvegardes.ExporterCle(cle.Racine!, cle.SousCle!, "restes-" + cle.SousCle!.Split('\\')[^1]));
            cle.Racine!.DeleteSubKeyTree(cle.SousCle!, throwOnMissingSubKey: false);
            retires++;
        }
        return (retires, sauvegardes);
    }

    /// <summary>La même clé peut exister pour l'utilisateur et pour la machine : la portée fait partie de l'identité.</summary>
    public static bool MemeEntree(ProgrammeInstalle a, ProgrammeInstalle b) => a.CleRegistre == b.CleRegistre && a.Portee == b.Portee;

    internal static bool EstMicrosoft(ProgrammeInstalle programme) =>
        programme.Editeur?.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Le nom tel quel, et sans numéro de version ni mention d'architecture.</summary>
    internal static IEnumerable<string> Noms(ProgrammeInstalle programme)
    {
        var brut = Nettoyer(programme.Nom);
        var court = Nettoyer(Version().Replace(programme.Nom, "").Trim());
        return new[] { brut, court }.Where(n => n.Length >= 3).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    internal static string Nettoyer(string nom) =>
        string.Concat(nom.Where(c => !Path.GetInvalidFileNameChars().Contains(c))).Trim().TrimEnd('.');

    [GeneratedRegex(@"(\s*\((x64|x86|64[- ]?bit|32[- ]?bit)\))|(\s+(x64|x86))|(\s+v?\d+(\.\d+)+.*$)|(\s+\d+$)", RegexOptions.IgnoreCase)]
    private static partial Regex Version();

    /// <summary>
    /// Un dossier n'est proposé que s'il est à au moins deux niveaux sous la racine d'un lecteur, hors
    /// de Windows, et n'est ni une des bases fouillées, ni un dossier personnel ou commun, ni un dossier qui
    /// en contient un : un désinstallateur peut avoir déclaré « Téléchargements » comme dossier d'installation.
    /// </summary>
    internal bool EstDossierSur(string chemin)
    {
        var complet = Path.GetFullPath(chemin);
        var racineLecteur = Path.GetPathRoot(complet) ?? "";
        var profondeur = complet[racineLecteur.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries).Length;
        if (profondeur < 2)
            return false;
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (complet.StartsWith(windows + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            return false;
        if (Chemins.EmporteUnProtege(complet) || basesDossiers.Append(Path.GetTempPath()).Any(b => Chemins.EstDans(b, complet)))
            return false;
        return (File.GetAttributes(complet) & FileAttributes.ReparsePoint) == 0;
    }

    private static long Taille(string dossier) =>
        ExplorateurFichiers.Fichiers(new DirectoryInfo(dossier), "*", true, CancellationToken.None)
            .Sum(f => { try { return f.Length; } catch (IOException) { return 0L; } });
}
