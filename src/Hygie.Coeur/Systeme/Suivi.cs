using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace Hygie.Coeur.Systeme;

/// <summary>
/// Suivi détaillé, pour comprendre après coup ce que l'application a fait : un fichier par lancement et par
/// jour, dans %LocalAppData%\Hygie\suivi. Une ligne par fait : heure, niveau, sujet, texte, séparés par des
/// tabulations, pour que outils/lire-suivi.ps1 sache le résumer. Rien ne quitte le PC. Tant que
/// <see cref="Ouvrir"/> n'a pas été appelé, tout ceci ne fait rien ; un suivi qui ne s'écrit pas se tait, il
/// ne gêne jamais l'application.
/// </summary>
public static class Suivi
{
    public const string Information = "info";
    public const string Lent = "lent";
    public const string Absorbee = "absorbée";
    public const string Erreur = "erreur";

    internal static readonly TimeSpan Conservation = TimeSpan.FromDays(30);
    private const int MessagesRetenus = 2000;

    private static readonly Lock Verrou = new();
    private static readonly Dictionary<string, int> Vues = [];
    private static StreamWriter? _ecrivain;
    private static string _mode = "";
    private static DateTime _jour;
    private static long _ecrit;
    private static int _silences;

    /// <summary>Vrai pendant qu'on écrit : une erreur d'écriture du suivi ne doit pas s'y noter elle-même.</summary>
    [ThreadStatic] private static bool _occupe;

    public static string Dossier { get; set; } = Path.Combine(Produit.Donnees, "suivi");

    /// <summary>Au-delà, le fichier du jour s'arrête : un défaut qui se répète ne remplit pas le disque.</summary>
    internal static long TailleMaximale { get; set; } = 5L << 20;

    public static string? Fichier { get; private set; }

    public static bool Actif => _ecrivain is not null;

    /// <summary>Vrai sur une page qui ne doit laisser aucun nom de fichier derrière elle.</summary>
    public static bool Discret => Volatile.Read(ref _silences) > 0;

    /// <param name="mode">Comment l'application a été lancée : il entre dans le nom du fichier.</param>
    public static void Ouvrir(string mode)
    {
        lock (Verrou)
        {
            if (Actif)
                return;
            _mode = mode;
            Commencer(DateTime.Now);
        }
        if (!Actif)
            return;
        AppDomain.CurrentDomain.FirstChanceException += PremiereChance;
        var version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        Noter("session", $"{Produit.Nom} {version} ; {mode} ; {(Privileges.EstAdministrateur() ? "administrateur" : "sans droits d'administrateur")}{(Entreprise.Gere ? " ; PC géré par une organisation" : "")}");
        Noter("session", $"{RuntimeInformation.OSDescription} ; {RuntimeInformation.FrameworkDescription} ; {Environment.ProcessorCount} processeurs ; données dans {Produit.Donnees}");
    }

    public static void Fermer(string raison)
    {
        if (!Actif)
            return;
        AppDomain.CurrentDomain.FirstChanceException -= PremiereChance;
        Etat();
        Noter("session", $"fin : {raison}");
        lock (Verrou)
            Lacher();
    }

    public static void Noter(string sujet, string texte, string niveau = Information)
    {
        if (!Actif || _occupe)
            return;
        _occupe = true;
        try
        {
            lock (Verrou)
            {
                var maintenant = DateTime.Now;
                if (_ecrivain is not null && maintenant.Date != _jour)
                {
                    Lacher();
                    Commencer(maintenant);
                }
                if (_ecrivain is null || _ecrit > TailleMaximale)
                    return;
                Ligne(maintenant, niveau, sujet, texte);
                if (_ecrit > TailleMaximale)
                    Ligne(maintenant, Lent, "suivi", "fichier plein : la suite de la journée n'est pas notée");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            lock (Verrou)
                Lacher();
        }
        finally { _occupe = false; }
    }

    /// <summary>Note une erreur avec son détail complet, ou sa seule nature sur une page discrète.</summary>
    public static void NoterErreur(string sujet, Exception e) => Noter(sujet, Discret ? Nature(e) : e.ToString(), Erreur);

    /// <summary>Exécute en chronométrant ; note la durée et ce qui en est sorti, ou l'échec.</summary>
    public static T Mesurer<T>(string sujet, string quoi, Func<T> action, Func<T, string>? resultat = null, double lentApres = 5)
    {
        if (!Actif)
            return action();
        long depart = Stopwatch.GetTimestamp();
        try
        {
            var valeur = action();
            NoterDuree(sujet, resultat is null ? quoi : $"{quoi} : {resultat(valeur)}", depart, lentApres);
            return valeur;
        }
        catch (Exception e)
        {
            NoterDuree(sujet, $"{quoi} : échec, {Nature(e)}", depart, lentApres);
            throw;
        }
    }

    public static void NoterDuree(string sujet, string quoi, long depart, double lentApres = 5)
    {
        var duree = Stopwatch.GetElapsedTime(depart);
        Noter(sujet, $"{quoi}, en {duree.TotalMilliseconds.ToString("N0", CultureInfo.InvariantCulture).Replace(',', ' ')} ms",
            duree.TotalSeconds > lentApres ? Lent : Information);
    }

    /// <summary>Jusqu'à la fin du bloc, aucune erreur ni question ne livre son texte : il peut nommer un fichier broyé ou protégé.</summary>
    public static IDisposable Taire()
    {
        Interlocked.Increment(ref _silences);
        return new Silence();
    }

    /// <summary>Mémoire et ressources tenues : c'est leur pente sur des heures qui révèle une fuite.</summary>
    public static void Etat()
    {
        if (!Actif)
            return;
        using var p = Process.GetCurrentProcess();
        Noter("état", $"mémoire {p.PrivateMemorySize64 >> 20} Mo à elle, dont {GC.GetTotalMemory(false) >> 20} Mo gérés ({p.WorkingSet64 >> 20} Mo en comptant les bibliothèques partagées de Windows) ; {p.HandleCount} descripteurs ; "
            + $"{p.Threads.Count} fils ; {p.TotalProcessorTime.TotalSeconds:0} s de processeur ; ouvert depuis {DateTime.Now - p.StartTime:d\\.hh\\:mm}");
    }

    private sealed class Silence : IDisposable
    {
        private int _rendu;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _rendu, 1) == 0)
                Interlocked.Decrement(ref _silences);
        }
    }

    /// <summary>
    /// Toute erreur levée passe ici, même celles que l'application absorbe sans rien dire : ce sont elles qu'on
    /// ne verrait jamais autrement. Une même erreur ne s'écrit qu'une fois par fichier, puis à la 10e, la 100e…
    /// </summary>
    private static void PremiereChance(object? emetteur, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs a)
    {
        if (_occupe || !Actif)
            return;
        int fois;
        bool discret = Discret;
        var texte = discret ? Nature(a.Exception) : $"{a.Exception.GetType().Name} : {a.Exception.Message}";
        lock (Verrou)
        {
            if (Vues.Count >= MessagesRetenus && !Vues.ContainsKey(texte))
                return;
            fois = Vues[texte] = Vues.GetValueOrDefault(texte) + 1;
        }
        if (fois == 1)
            Noter("exception", $"{texte} [{Origine()}]", Absorbee);
        else if (fois is 10 or 100 or 1000 or 10_000 or 100_000)
            Noter("exception", $"{fois} fois : {texte}", Absorbee);
    }

    private static string Nature(Exception e) => $"{e.GetType().Name} (0x{e.HResult:X8})";

    /// <summary>Les trois premières méthodes d'Hygie qui mènent à l'erreur ; l'exception elle-même n'a pas encore de pile.</summary>
    private static string Origine()
    {
        var methodes = new StackTrace(2, false).GetFrames()
            .Select(f => f.GetMethod())
            .Where(m => m?.DeclaringType?.Namespace?.StartsWith("Hygie", StringComparison.Ordinal) == true && m.DeclaringType != typeof(Suivi))
            .Select(m => Nom(m!)).Distinct().Take(3).ToList();
        return methodes.Count == 0 ? "hors d'Hygie" : string.Join(" < ", methodes);
    }

    /// <summary>Le compilateur range les méthodes asynchrones et les fonctions anonymes dans des types « &lt;Nom&gt;… ».</summary>
    private static string Nom(MethodBase methode)
    {
        var type = methode.DeclaringType!;
        var nom = methode.Name;
        while (type.Name.StartsWith('<') && type.DeclaringType is { } parent)
        {
            if (Entre(type.Name) is { Length: > 0 } n)
                nom = n;
            type = parent;
        }
        return $"{type.Name}.{(Entre(nom) is { Length: > 0 } m ? m : nom)}";
    }

    private static string? Entre(string nom) => nom.StartsWith('<') && nom.IndexOf('>') is > 0 and var fin ? nom[1..fin] : null;

    private static void Commencer(DateTime maintenant)
    {
        Vues.Clear();
        _ecrit = 0;
        _jour = maintenant.Date;
        try
        {
            Directory.CreateDirectory(Dossier);
            Oublier(maintenant);
            Fichier = Path.Combine(Dossier, $"hygie-{maintenant:yyyyMMdd-HHmmss}-{_mode}-{Environment.ProcessId}.log");
            _ecrivain = new StreamWriter(DossierDonnees.Ouvrir(Fichier, FileShare.ReadWrite | FileShare.Delete),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: true)) { AutoFlush = true };
            _ecrivain.BaseStream.Seek(0, SeekOrigin.End);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Lacher();
        }
    }

    private static void Oublier(DateTime maintenant)
    {
        foreach (var fichier in new DirectoryInfo(Dossier).EnumerateFiles("hygie-*.log"))
            if (maintenant - fichier.LastWriteTime > Conservation)
                Nettoyage.ExplorateurFichiers.SupprimerFichier(fichier.FullName);
    }

    private static void Ligne(DateTime quand, string niveau, string sujet, string texte)
    {
        var ligne = $"{quand:HH:mm:ss.fff}\t{niveau}\t{sujet}\t{texte.ReplaceLineEndings(" | ").Replace('\t', ' ')}";
        _ecrivain!.WriteLine(ligne);
        _ecrit += Encoding.UTF8.GetByteCount(ligne) + 2;
    }

    private static void Lacher()
    {
        try { _ecrivain?.Dispose(); }
        catch (IOException) { }
        _ecrivain = null;
        Fichier = null;
    }
}
