using Microsoft.Win32;

namespace Hygie.Coeur.Programmes;

/// <summary>Une entrée qu'un programme a ajoutée au menu du clic droit de l'Explorateur.</summary>
/// <param name="Fichier">Le fichier qui la fournit ; nul quand Windows ne le dit pas (application du Store, souvent).</param>
/// <param name="Masquee">Masquée par l'utilisateur : Hygie peut la remettre.</param>
public sealed record EntreeClicDroit(string Nom, string Clsid, IReadOnlyList<string> Lieux, string? Fichier, bool FichierAbsent, bool Masquee)
{
    public string Ou => string.Join(", ", Lieux);
}

/// <summary>
/// Le menu du clic droit : les entrées que les programmes y ajoutent, celles dont le fichier a disparu (elles ralentissent
/// l'ouverture du menu), et un moyen de les masquer sans rien effacer. Masquer, c'est ajouter l'entrée à la liste de
/// blocage du compte, que l'Explorateur lit à son ouverture ; « Remettre » l'en retire. Celles de Windows ne sont pas
/// proposées, ni celles qu'un administrateur a bloquées pour tout le PC.
/// </summary>
public static class ClicDroit
{
    internal const string Blocage = @"Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked";

    private static readonly (string Classe, string Lieu)[] Classes =
    [
        ("*", "Fichiers"), ("AllFilesystemObjects", "Fichiers"), ("Directory", "Dossiers"), ("Folder", "Dossiers"),
        (@"Directory\Background", "Fond des dossiers"), ("Drive", "Lecteurs"),
    ];

    public static IReadOnlyList<EntreeClicDroit> Lire() =>
        Lire(Registry.ClassesRoot, Registry.CurrentUser, Registry.LocalMachine, Environment.GetFolderPath(Environment.SpecialFolder.Windows));

    internal static IReadOnlyList<EntreeClicDroit> Lire(RegistryKey classes, RegistryKey utilisateur, RegistryKey machine, string windows)
    {
        var masquees = Bloquees(utilisateur);
        var interdites = Bloquees(machine);
        var trouvees = new Dictionary<string, (string Nom, List<string> Lieux)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (classe, lieu) in Classes)
        {
            using var gestionnaires = classes.OpenSubKey($@"{classe}\shellex\ContextMenuHandlers");
            foreach (var nom in gestionnaires?.GetSubKeyNames() ?? [])
            {
                string? brut;
                using (var cle = gestionnaires!.OpenSubKey(nom))
                    brut = Guid.TryParse(nom, out _) ? nom : cle?.GetValue("") as string;
                if (!Guid.TryParse(brut, out var guid))
                    continue;
                var clsid = guid.ToString("B").ToUpperInvariant();
                if (!trouvees.TryGetValue(clsid, out var deja))
                    trouvees[clsid] = deja = (Guid.TryParse(nom, out _) ? Description(classes, clsid) ?? clsid : nom.TrimStart('-'), []);
                if (!deja.Lieux.Contains(lieu))
                    deja.Lieux.Add(lieu);
            }
        }
        var liste = new List<EntreeClicDroit>();
        foreach (var (clsid, (nom, lieux)) in trouvees)
        {
            if (interdites.Contains(clsid))
                continue;
            var fichier = Serveur(classes, clsid, windows);
            if (fichier is not null && EstDeWindows(fichier, windows))
                continue;
            liste.Add(new EntreeClicDroit(nom, clsid, lieux, fichier, fichier is not null && !File.Exists(fichier), masquees.Contains(clsid)));
        }
        return liste.OrderByDescending(e => e.FichierAbsent).ThenBy(e => e.Nom, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static void Masquer(EntreeClicDroit entree) => Masquer(Registry.CurrentUser, entree);

    public static void Remettre(EntreeClicDroit entree) => Remettre(Registry.CurrentUser, entree);

    internal static void Masquer(RegistryKey utilisateur, EntreeClicDroit entree)
    {
        using var cle = utilisateur.CreateSubKey(Blocage);
        cle.SetValue(entree.Clsid, $"{entree.Nom} (masqué par Hygie)");
    }

    internal static void Remettre(RegistryKey utilisateur, EntreeClicDroit entree)
    {
        using var cle = utilisateur.OpenSubKey(Blocage, writable: true);
        cle?.DeleteValue(entree.Clsid, throwOnMissingValue: false);
    }

    private static HashSet<string> Bloquees(RegistryKey racine)
    {
        using var cle = racine.OpenSubKey(Blocage);
        return (cle?.GetValueNames() ?? []).Where(n => Guid.TryParse(n, out _))
            .Select(n => Guid.Parse(n).ToString("B").ToUpperInvariant()).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static string? Description(RegistryKey classes, string clsid)
    {
        using var cle = classes.OpenSubKey($@"CLSID\{clsid}");
        return cle?.GetValue("") as string is { Length: > 0 } d ? d : null;
    }

    /// <summary>Le fichier du gestionnaire : une bibliothèque chargée par l'Explorateur, plus rarement un programme à part.</summary>
    internal static string? Serveur(RegistryKey classes, string clsid, string windows)
    {
        foreach (var genre in new[] { "InprocServer32", "LocalServer32" })
        {
            using var cle = classes.OpenSubKey($@"CLSID\{clsid}\{genre}");
            if (cle?.GetValue("") is string { Length: > 0 } brut)
                return Chemin(brut, windows);
        }
        return null;
    }

    /// <summary>Variables développées, guillemets et arguments retirés ; un nom seul se cherche dans System32, comme le fait Windows.</summary>
    internal static string Chemin(string brut, string windows)
    {
        var texte = Environment.ExpandEnvironmentVariables(brut.Trim());
        if (texte.StartsWith('"'))
        {
            var reste = texte[1..];
            int fin = reste.IndexOf('"');
            texte = fin >= 0 ? reste[..fin] : reste;
        }
        else if (texte.IndexOf(".exe ", StringComparison.OrdinalIgnoreCase) is var exe and > 0)
            texte = texte[..(exe + 4)];
        return Path.IsPathFullyQualified(texte) ? texte : Path.Combine(windows, "System32", texte);
    }

    internal static bool EstDeWindows(string fichier, string windows) =>
        fichier.StartsWith(windows.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
}
