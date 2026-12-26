using System.Text.Json;
using System.Text.Json.Nodes;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Registre;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Sauvegarde;

/// <param name="Id">Identifiant winget ; vide, ce logiciel se retélécharge à la main.</param>
/// <param name="Source">« winget » ou « msstore » ; vide avec l'identifiant.</param>
public sealed record LogicielCarnet(string Nom, string Id, string Version, string Source)
{
    /// <summary>Posé par Windows ou par un autre logiciel, qui le remettra : inutile de le cocher.</summary>
    public bool VientSeul => Id.Equals(Produit.IdentifiantWinget, StringComparison.OrdinalIgnoreCase) || Nom == Produit.Nom || Nom.StartsWith("Microsoft Visual C++", StringComparison.OrdinalIgnoreCase)
        || Suites.Any(s => Id.StartsWith(s, StringComparison.OrdinalIgnoreCase));

    private static readonly string[] Suites = ["Microsoft.VCRedist", "Microsoft.DotNet.", "Microsoft.UI.Xaml", "Microsoft.VCLibs", "Microsoft.WindowsAppRuntime", "Microsoft.AppInstaller", "Microsoft.Edge", "Microsoft.WindowsTerminal"];
}

/// <param name="Nom">Celui de sa copie, sous la racine de la sauvegarde.</param>
/// <param name="Chemin">Où il était, avec un repère à la place du dossier personnel : « {MyDocuments}\Roman ».</param>
public sealed record DossierCarnet(string Nom, string Chemin);

/// <summary>Ce qu'il faut savoir d'un PC pour en remonter un autre : ses logiciels, ses réglages, où étaient ses dossiers.</summary>
public sealed class Carnet
{
    public string Machine { get; set; } = "";
    public DateTime Date { get; set; }
    public List<LogicielCarnet> Logiciels { get; set; } = [];

    /// <summary>Réglages de Windows en place, par identifiant du catalogue d'Hygie.</summary>
    public List<string> Reglages { get; set; } = [];
    public List<DossierCarnet> Dossiers { get; set; } = [];

    /// <summary>La part des préférences d'Hygie qui a un sens sur un autre PC.</summary>
    public JsonObject? Hygie { get; set; }
    public List<string> Exclusions { get; set; } = [];
}

/// <param name="Racine">Le dossier de sauvegarde de ce PC ; nul pour un carnet ouvert seul.</param>
/// <param name="Carnet">Nul : une sauvegarde d'avant le carnet, dont seuls les fichiers se reprennent.</param>
public sealed record SauvegardeTrouvee(string Machine, string? Racine, Carnet? Carnet)
{
    public bool EstCePc => Machine.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase);

    public override string ToString() => (EstCePc ? "Ce PC" : Machine) + (Carnet is { } c ? $", carnet du {c.Date:dd/MM/yyyy}" : ", fichiers seulement");
}

/// <summary>
/// Le carnet du PC : écrit à côté de la sauvegarde, une fois par jour au plus, et relu sur un PC neuf. Il se lit sur un
/// disque que n'importe qui a pu avoir en main : rien n'y est cru sans contrôle, ni un identifiant, ni un réglage, ni un chemin.
/// </summary>
public static class CarnetPc
{
    public const string Fichier = "Carnet du PC.json";
    private const long TailleMaximale = 8 << 20;
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// Les préférences qui suivent leur propriétaire. Pas les autres : la place de la fenêtre et les dates sont celles de
    /// l'ancien PC, et une faille écartée là-bas doit se redire ici.
    /// </summary>
    internal static readonly string[] Portables =
    [
        nameof(Preferences.Theme), nameof(Preferences.Langue), nameof(Preferences.IconeZone), nameof(Preferences.CroixRange), nameof(Preferences.AlerteDisque), nameof(Preferences.SeuilDisque),
        nameof(Preferences.PaquetsPlanifies), nameof(Preferences.SuivreTout), nameof(Preferences.PaquetsLaisses), nameof(Preferences.AttendreCalme), nameof(Preferences.LaisserOuverts),
        nameof(Preferences.MisesAJourEcartees), nameof(Preferences.SuggestionsEcartees), nameof(Preferences.ConseilsCompris), nameof(Preferences.CasesNettoyage),
        nameof(Preferences.ChercherVersions), nameof(Preferences.InstallerVersions), nameof(Preferences.ChercherLogiciels), nameof(Preferences.ChercherFailles), nameof(Preferences.SupervisionActive),
        nameof(Preferences.NotificationsSupervision), nameof(Preferences.JoursSupervision), nameof(Preferences.Veilleurs), nameof(Preferences.Epinglees), nameof(Preferences.OngletsRanges), nameof(Preferences.TousLesOnglets),
    ];

    // --- Écrire ---

    /// <summary>winget répond en quelques secondes ; quand il se bloque, la sauvegarde ne l'attend pas.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(1);

    public static Task<Carnet> ReleverAsync(IReadOnlyList<string> dossiers, DateTime maintenant, CancellationToken jeton = default) =>
        ReleverAsync(dossiers, maintenant, MisesAJour.ListerInstallesAsync, Patience, jeton);

    internal static async Task<Carnet> ReleverAsync(IReadOnlyList<string> dossiers, DateTime maintenant, Func<CancellationToken, Task<IReadOnlyList<LogicielCarnet>>> lister, TimeSpan patience, CancellationToken jeton)
    {
        IReadOnlyList<LogicielCarnet> logiciels = [];
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(jeton);
        limite.CancelAfter(patience);
        // Sans winget, le reste du carnet vaut encore d'être gardé.
        try { logiciels = await lister(limite.Token); }
        catch (OperationCanceledException e) when (!jeton.IsCancellationRequested) { Suivi.NoterErreur("carnet", e); }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { Suivi.NoterErreur("carnet", e); }
        var gestionnaire = new GestionnaireReglages(SourcesRegistre.Systeme());
        return new()
        {
            Machine = Environment.MachineName,
            Date = maintenant,
            Logiciels = [.. logiciels],
            Reglages = CatalogueReglages.Tous.Where(gestionnaire.EstMemorise).Where(gestionnaire.EstApplique).Select(r => r.Id).ToList(),
            Dossiers = CopieSauvegarde.Noms(dossiers).Select(d => new DossierCarnet(d.Nom, ReperesDossiers.Ecrire(d.Source))).ToList(),
            Hygie = PreferencesPortables(Preferences.Lire()),
            Exclusions = Exclusions.Lister().Select(ReperesDossiers.Ecrire).ToList(),
        };
    }

    internal static JsonObject PreferencesPortables(Preferences p)
    {
        var tout = Preferences.EnJson(p);
        return new(Portables.Select(n => KeyValuePair.Create(n, tout[n]?.DeepClone())));
    }

    public static void Ecrire(Carnet carnet, string fichier)
    {
        using var tenu = DossierTenu.Creer(Path.GetDirectoryName(Path.GetFullPath(fichier))!);
        DossierDonnees.Ecrire(fichier, JsonSerializer.Serialize(carnet, Options));
        Suivi.Noter("carnet", $"écrit : {carnet.Logiciels.Count} logiciels, {carnet.Reglages.Count} réglages");
    }

    /// <summary>À la fin d'une sauvegarde. Un logiciel de plus ou de moins dans la journée peut attendre demain ; un échec aussi.</summary>
    /// <remarks>
    /// Le passage planifié tourne sur le fil de la fenêtre. Attendre là une réponse qui revient par ce même fil bloquerait
    /// pour toujours : le relevé se fait donc à côté.
    /// </remarks>
    public static void TenirAJour(string racine, IReadOnlyList<string> dossiers, DateTime maintenant, CancellationToken jeton = default,
        Func<CancellationToken, Task<IReadOnlyList<LogicielCarnet>>>? lister = null) =>
        Task.Run(() => TenirAJourAsync(racine, dossiers, maintenant, lister ?? MisesAJour.ListerInstallesAsync, jeton), CancellationToken.None).GetAwaiter().GetResult();

    private static async Task TenirAJourAsync(string racine, IReadOnlyList<string> dossiers, DateTime maintenant, Func<CancellationToken, Task<IReadOnlyList<LogicielCarnet>>> lister, CancellationToken jeton)
    {
        var fichier = Path.Combine(racine, Fichier);
        try
        {
            if (File.Exists(fichier) && maintenant - File.GetLastWriteTime(fichier) is var age && age >= TimeSpan.Zero && age < TimeSpan.FromHours(20))
                return;
            var carnet = await ReleverAsync(dossiers, maintenant, lister, Patience, jeton);
            // winget en panne ce jour-là : la liste d'hier vaut mieux qu'une liste vide.
            if (carnet.Logiciels.Count == 0 && Lire(fichier) is { Logiciels.Count: > 0 } avant)
                carnet.Logiciels = avant.Logiciels;
            Ecrire(carnet, fichier);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException) { Suivi.NoterErreur("carnet", e); }
    }

    // --- Lire ---

    /// <summary>Le carnet de ce fichier ; nul s'il manque, s'il est abîmé ou si ce n'en est pas un.</summary>
    public static Carnet? Lire(string fichier)
    {
        try
        {
            if (new FileInfo(fichier) is not { Exists: true, Length: <= TailleMaximale })
                return null;
            return JsonSerializer.Deserialize<Carnet>(File.ReadAllText(fichier), Options) is { Machine.Length: > 0, Logiciels: not null, Reglages: not null, Dossiers: not null, Exclusions: not null } c ? Propre(c) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    /// <summary>Une ligne à laquelle il manque un morceau ne doit pas faire perdre les autres, ni arrêter la page.</summary>
    private static Carnet Propre(Carnet c)
    {
        c.Logiciels = [.. c.Logiciels.Where(l => l?.Nom is not null).Select(l => new LogicielCarnet(l.Nom, l.Id ?? "", l.Version ?? "", l.Source ?? ""))];
        c.Dossiers.RemoveAll(d => d?.Nom is null || d.Chemin is null);
        c.Reglages.RemoveAll(r => r is null);
        c.Exclusions.RemoveAll(e => e is null);
        return c;
    }

    /// <summary>Les sauvegardes d'Hygie de ces endroits, celles des autres PC d'abord : c'est d'elles qu'un PC neuf a besoin.</summary>
    /// <param name="lecteurs">Racines de lecteurs, ou dossiers du réseau.</param>
    public static IReadOnlyList<SauvegardeTrouvee> Chercher(IEnumerable<string> lecteurs)
    {
        var trouvees = new List<SauvegardeTrouvee>();
        foreach (var lecteur in lecteurs)
            try
            {
                var commun = Path.GetDirectoryName(ReglageSauvegarde.Racine(lecteur))!;
                if (Directory.Exists(commun))
                    trouvees.AddRange(Directory.GetDirectories(commun).Select(d => new SauvegardeTrouvee(Path.GetFileName(d), d, Lire(Path.Combine(d, Fichier)))));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Suivi.NoterErreur("carnet", e); }
        return trouvees.OrderBy(s => s.EstCePc).ThenByDescending(s => s.Carnet?.Date).ToList();
    }

    // --- Reprendre ---

    /// <summary>Les réglages du carnet qu'Hygie connaît et qui ne sont pas en place ici.</summary>
    public static IReadOnlyList<Reglage> AReprendre(Carnet carnet, GestionnaireReglages gestionnaire) =>
        CatalogueReglages.Tous.Where(r => carnet.Reglages.Contains(r.Id) && !gestionnaire.EstApplique(r)).ToList();

    /// <summary>Remet les préférences d'Hygie et les dossiers exclus ; tout ce qui n'est pas dans la liste des portables est ignoré.</summary>
    public static void ReprendreHygie(Carnet carnet)
    {
        if (carnet.Hygie is { } json)
        {
            Preferences venues;
            try { venues = Preferences.DepuisJson(new(Portables.Where(n => json[n] is not null).Select(n => KeyValuePair.Create(n, json[n]?.DeepClone())))); }
            catch (JsonException e) { throw new IOException("Les réglages d'Hygie de ce carnet sont abîmés.", e); }
            venues.SeuilDisque = Math.Clamp(venues.SeuilDisque, 1, 50);
            venues.JoursSupervision = Math.Clamp(venues.JoursSupervision, 7, 3650);
            Preferences.Modifier(p =>
            {
                foreach (var nom in Portables.Where(n => json[n] is not null))
                {
                    var propriete = typeof(Preferences).GetProperty(nom)!;
                    propriete.SetValue(p, propriete.GetValue(venues));
                }
            });
        }
        foreach (var exclu in carnet.Exclusions.Select(ReperesDossiers.Lire).OfType<string>().Except(Exclusions.Lister(), StringComparer.OrdinalIgnoreCase).ToList())
            Exclusions.Ajouter(exclu);
        Suivi.Noter("carnet", $"réglages d'Hygie repris du PC {carnet.Machine}");
    }
}

/// <summary>
/// « C:\Users\ancien\Documents » n'existe pas sur un PC neuf : le carnet écrit « {MyDocuments} » à la place, et chaque PC
/// y met le sien, OneDrive compris.
/// </summary>
internal static class ReperesDossiers
{
    private static readonly (string Repere, string Chemin)[] Reperes = new[]
        {
            Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyVideos,
            Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.UserProfile,
        }.Select(d => ($"{{{d}}}", Environment.GetFolderPath(d))).Where(r => Path.IsPathFullyQualified(r.Item2)).ToArray();

    public static string Ecrire(string chemin) =>
        Reperes.Where(r => Chemins.EstDans(chemin, r.Chemin)).OrderByDescending(r => r.Chemin.Length).Select(r => r.Repere + chemin[r.Chemin.Length..]).FirstOrDefault() ?? chemin;

    /// <summary>Le chemin sur ce PC ; nul s'il n'est pas complet ou s'il sort du dossier que son repère annonce.</summary>
    public static string? Lire(string ecrit)
    {
        try
        {
            foreach (var (repere, base_) in Reperes)
                if (ecrit.StartsWith(repere, StringComparison.OrdinalIgnoreCase))
                    return Path.GetFullPath(base_ + ecrit[repere.Length..]) is var complet && Chemins.EstDans(complet, base_) ? complet : null;
            return Path.IsPathFullyQualified(ecrit) ? Path.GetFullPath(ecrit) : null;
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException) { return null; }
    }

    /// <summary>Le dossier personnel de ce PC qui porte ce nom ; nul si aucun.</summary>
    public static string? ParNom(string nom) => Reperes.Select(r => r.Chemin).Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"))
        .FirstOrDefault(c => Path.GetFileName(c).Equals(nom, StringComparison.OrdinalIgnoreCase));
}
