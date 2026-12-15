using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;
using Hygie.Coeur.Registre;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Optimisation;

/// <summary>Ce qu'il faut rétablir à la fin de la session ; écrit sur le disque, il survit à une coupure.</summary>
public sealed class EtatSession
{
    public DateTime Debut { get; set; }
    public List<string> ARouvrir { get; set; } = [];
    public string? OneDrive { get; set; }

    /// <summary>Valeurs de Windows Update d'avant (nulle : absente). Nul : la pause n'a pas été posée.</summary>
    public Dictionary<string, string?>? MisesAJour { get; set; }
}

/// <summary>
/// Le temps d'un jeu : ferme les programmes choisis, arrête OneDrive et suspend Windows Update, puis
/// remet tout à la fin. Un programme est prié de se fermer, jamais tué : s'il demande d'enregistrer un
/// travail ou se range dans la zone de notification, il reste ouvert et c'est dit.
/// </summary>
public sealed class SessionDeJeu(SourcesRegistre sources, string? fichier = null)
{
    private const string CleMisesAJour = @"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings";
    private static readonly string[] Debuts = ["PauseUpdatesStartTime", "PauseFeatureUpdatesStartTime", "PauseQualityUpdatesStartTime"];
    private static readonly string[] Fins = ["PauseUpdatesExpiryTime", "PauseFeatureUpdatesEndTime", "PauseQualityUpdatesEndTime"];

    /// <summary>La pause s'éteint d'elle-même : une session oubliée ne prive pas le PC de ses correctifs.</summary>
    internal static readonly TimeSpan DureePause = TimeSpan.FromHours(12);

    private readonly string _fichier = fichier ?? Path.Combine(Produit.Donnees, "session-jeu.json");

    public EtatSession? EnCours()
    {
        try { return File.Exists(_fichier) ? JsonSerializer.Deserialize<EtatSession>(File.ReadAllText(_fichier)) : null; }
        catch (JsonException) { return null; }
    }

    /// <summary>Rend ce qui n'a pas pu être fait, phrase par phrase.</summary>
    public IReadOnlyList<string> Commencer(IReadOnlyList<string> programmes, bool oneDrive, bool misesAJour, TimeSpan? attente = null)
    {
        if (EnCours() is not null)
            throw new InvalidOperationException("Une session de jeu est déjà en cours.");
        var remarques = new List<string>();
        var etat = new EtatSession { Debut = DateTime.Now };
        Ecrire(etat);

        foreach (var chemin in programmes)
        {
            switch (Fermer(chemin, attente ?? TimeSpan.FromSeconds(8)))
            {
                case true:
                    etat.ARouvrir.Add(chemin);
                    Ecrire(etat);
                    break;
                case false:
                    remarques.Add($"{Path.GetFileNameWithoutExtension(chemin)} est resté ouvert : il attend une réponse ou s'est rangé près de l'horloge.");
                    break;
            }
        }
        if (oneDrive && TrouverOneDrive() is { } chemin1 && Processus.EnCours(["OneDrive"]).Count > 0)
        {
            using var arret = Process.Start(new ProcessStartInfo(chemin1, "/shutdown") { UseShellExecute = false });
            arret?.WaitForExit(15000);
            etat.OneDrive = chemin1;
            Ecrire(etat);
        }
        if (misesAJour)
        {
            try
            {
                if (Suspendre(DateTime.UtcNow) is { } avant)
                {
                    etat.MisesAJour = avant;
                    Ecrire(etat);
                }
            }
            catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException)
            {
                remarques.Add("Windows Update n'est pas suspendu : il faut lancer Hygie en administrateur.");
            }
        }
        return remarques;
    }

    public IReadOnlyList<string> Terminer(Action<string, string>? lancer = null)
    {
        var etat = EnCours() ?? throw new InvalidOperationException("Aucune session de jeu en cours.");
        var remarques = new List<string>();
        lancer ??= Lancement.Ordinaire;
        foreach (var chemin in etat.ARouvrir.Where(c => Processus.EnCours([Path.GetFileNameWithoutExtension(c)]).Count == 0))
            Rouvrir(chemin, "");
        if (etat.OneDrive is { } oneDrive && Processus.EnCours(["OneDrive"]).Count == 0)
            Rouvrir(oneDrive, "/background");
        if (etat.MisesAJour is { } avant)
        {
            try
            {
                using var cle = sources.Machine.CreateSubKey(CleMisesAJour);
                foreach (var (nom, valeur) in avant)
                    if (valeur is null)
                        cle.DeleteValue(nom, throwOnMissingValue: false);
                    else
                        cle.SetValue(nom, valeur, RegistryValueKind.String);
            }
            catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException)
            {
                remarques.Add($"La pause de Windows Update n'a pas pu être levée sans administrateur ; elle s'éteint seule le {etat.Debut + DureePause:dd/MM à HH:mm}.");
            }
        }
        File.Delete(_fichier);
        return remarques;

        void Rouvrir(string chemin, string arguments)
        {
            var nom = Path.GetFileNameWithoutExtension(chemin);
            if (!File.Exists(chemin))
            {
                remarques.Add($"{nom} n'a pas été rouvert : son exécutable a changé de place.");
                return;
            }
            try { lancer(chemin, arguments); }
            catch (Exception e) when (e is COMException or InvalidOperationException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
            {
                remarques.Add($"{nom} n'a pas été rouvert : {e.Message.Trim()}");
            }
        }
    }

    /// <summary>
    /// Pose la même pause que « Suspendre les mises à jour » dans les Paramètres. Rend les valeurs
    /// d'avant, ou nul si une pause plus longue est déjà en place.
    /// </summary>
    internal Dictionary<string, string?>? Suspendre(DateTime maintenant)
    {
        using var cle = sources.Machine.CreateSubKey(CleMisesAJour);
        var fin = maintenant + DureePause;
        if (DateTime.TryParse(cle.GetValue(Fins[0]) as string, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var actuelle) && actuelle >= fin)
            return null;
        var avant = Debuts.Concat(Fins).ToDictionary(n => n, n => cle.GetValue(n) as string);
        foreach (var nom in Debuts)
            cle.SetValue(nom, Iso(maintenant), RegistryValueKind.String);
        foreach (var nom in Fins)
            cle.SetValue(nom, Iso(fin), RegistryValueKind.String);
        return avant;

        static string Iso(DateTime d) => d.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
    }

    /// <summary>Vrai : fermé. Faux : resté ouvert. Nul : il ne tournait pas.</summary>
    private static bool? Fermer(string chemin, TimeSpan attente)
    {
        using var courant = Process.GetCurrentProcess();
        var processus = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(chemin))
            .Where(p => p.SessionId == courant.SessionId && p.Id != courant.Id).ToList();
        try
        {
            if (processus.Count == 0)
                return null;
            foreach (var p in processus)
                p.CloseMainWindow();
            var limite = DateTime.Now + attente;
            return processus.All(p => p.WaitForExit(Math.Max(0, (int)(limite - DateTime.Now).TotalMilliseconds)));
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
        finally
        {
            foreach (var p in processus)
                p.Dispose();
        }
    }

    public static string? TrouverOneDrive() =>
        new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft OneDrive", "OneDrive.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "OneDrive", "OneDrive.exe"),
        }.FirstOrDefault(File.Exists);

    /// <summary>Programmes ouverts avec une fenêtre, pour les proposer sans les faire chercher sur le disque.</summary>
    public static IReadOnlyList<string> Ouverts()
    {
        var chemins = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        foreach (var p in Process.GetProcesses())
            using (p)
                try
                {
                    if (p.MainWindowHandle != IntPtr.Zero && p.Id != Environment.ProcessId && p.MainModule?.FileName is { } chemin
                        && !chemin.StartsWith(windows + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                        chemins.Add(chemin);
                }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        return chemins.OrderBy(c => Path.GetFileName(c), StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private void Ecrire(EtatSession etat)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_fichier)!);
        File.WriteAllText(_fichier, JsonSerializer.Serialize(etat));
    }
}
