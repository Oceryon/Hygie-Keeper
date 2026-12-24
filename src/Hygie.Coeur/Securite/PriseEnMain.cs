using System.Diagnostics;
using Hygie.Coeur.Demarrage;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.Coeur.Securite;

/// <summary>Un logiciel qui laisse quelqu'un d'autre voir l'écran et tenir la souris, trouvé sur ce PC.</summary>
/// <param name="Installe">Inscrit parmi les programmes ; faux, c'est un fichier qui s'ouvre sans s'installer.</param>
/// <param name="Date">Celle de son installation ou de son arrivée ; nulle si Windows ne la dit pas.</param>
/// <param name="LanceSeul">Il a un service : il revient à chaque démarrage, et répond même sans personne devant le PC.</param>
public sealed record OutilPriseEnMain(string Nom, bool Installe, DateTime? Date, bool Ouvert, bool LanceSeul, string? Chemin = null)
{
    public string Detail => string.Join(" ", new[]
    {
        Installe ? Date is { } d ? $"Installé le {d:dd/MM/yyyy}." : "Installé." : Date is { } a ? $"Arrivé le {a:dd/MM/yyyy}, sans installation." : "Sans installation.",
        Ouvert ? "Ouvert en ce moment." : "",
        LanceSeul ? "Il se lance avec Windows." : "",
    }.Where(t => t.Length > 0));

    public override string ToString() => $"{Nom} : {Detail}";
}

/// <summary>
/// Les logiciels de prise en main à distance. Ils sont honnêtes et servent à dépanner un proche ; un faux technicien
/// installe les mêmes. Hygie dit lesquels sont là : seul l'utilisateur sait s'il les a voulus.
/// </summary>
public static class PriseEnMain
{
    /// <param name="Debuts">Débuts de leur nom parmi les programmes installés.</param>
    /// <param name="Fichiers">Débuts du nom de leurs programmes, sans l'extension.</param>
    private sealed record Connu(string Nom, string[] Debuts, string[] Fichiers);

    private static readonly Connu[] Connus =
    [
        new("AnyDesk", ["AnyDesk"], ["AnyDesk"]),
        new("TeamViewer", ["TeamViewer"], ["TeamViewer"]),
        new("RustDesk", ["RustDesk"], ["RustDesk"]),
        new("UltraViewer", ["UltraViewer"], ["UltraViewer"]),
        new("Supremo", ["Supremo"], ["Supremo"]),
        new("AweSun", ["AweSun"], ["AweSun"]),
        new("ScreenConnect (ConnectWise)", ["ScreenConnect", "ConnectWise Control"], ["ScreenConnect"]),
        new("LogMeIn et GoTo", ["LogMeIn", "GoTo Resolve", "GoToAssist", "GoTo Opener"], ["LogMeIn", "LMI_Rescue", "Support-LogMeInRescue", "GoToAssist", "GoToResolve"]),
        new("Zoho Assist", ["Zoho Assist"], ["ZohoAssist", "ZA_Connect", "ZA_Access"]),
        new("Splashtop", ["Splashtop"], ["Splashtop", "SRServer"]),
        new("Iperius Remote", ["Iperius Remote"], ["IperiusRemote"]),
        new("DWService", ["DWAgent"], ["DWAgent", "DWAgSvc"]),
        new("HopToDesk", ["HopToDesk"], ["HopToDesk"]),
        new("Bureau à distance Chrome", ["Chrome Remote Desktop"], ["remoting_host", "chromeremotedesktophost"]),
        new("Radmin", ["Radmin Server"], ["rserver3"]),
        new("VNC", ["TightVNC", "UltraVNC", "RealVNC", "VNC Server", "TigerVNC"], ["tvnserver", "winvnc", "vncserver", "vncagent"]),
        new("Ammyy Admin", ["Ammyy"], ["AA_v3", "AMMYY"]),
        new("Remote Utilities", ["Remote Utilities"], ["rutserv", "rfusclient"]),
        new("Atera", ["AteraAgent"], ["AteraAgent"]),
        new("Getscreen.me", ["Getscreen"], ["getscreen"]),
        new("AnyViewer", ["AnyViewer"], ["AnyViewer"]),
        new("ToDesk", ["ToDesk"], ["ToDesk"]),
    ];

    /// <summary>Livré avec Windows : rien d'étonnant à le trouver, sauf s'il est ouvert.</summary>
    private static readonly Connu Assistance = new("Assistance rapide de Windows", [], ["QuickAssist"]);

    private const string Bureau = @"SYSTEM\CurrentControlSet\Control\Terminal Server";

    public static IReadOnlyList<OutilPriseEnMain> Chercher() => Reunir(
        new InventaireProgrammes(SourcesProgrammes.Systeme()).Lister().Select(p => (p.Nom, p.DateInstallation)).ToList(),
        Ouverts(), Services(), Deposes(LieuxDArrivee()));

    /// <summary>Le Bureau à distance de Windows accepte-t-il des connexions ? Windows Famille n'en a pas.</summary>
    public static bool BureauOuvert() => BureauOuvert(Registry.LocalMachine);

    internal static bool BureauOuvert(RegistryKey machine)
    {
        using var cle = machine.OpenSubKey(Bureau);
        return cle?.GetValue("fDenyTSConnections") is 0;
    }

    /// <summary>Là où un navigateur dépose ce qu'on lui fait télécharger, et là où l'on vous dit de le poser.</summary>
    internal static IReadOnlyList<string> LieuxDArrivee() => [Suggestions.Examen.DossierTelechargements(), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)];

    internal static IReadOnlyList<OutilPriseEnMain> Reunir(IReadOnlyCollection<(string Nom, DateTime? Date)> programmes, IReadOnlyCollection<string> ouverts, IReadOnlyCollection<string> services,
        IReadOnlyCollection<(string Chemin, DateTime Date)> deposes)
    {
        var trouves = new List<OutilPriseEnMain>();
        foreach (var c in Connus)
        {
            var installes = programmes.Where(p => c.Debuts.Any(d => p.Nom.StartsWith(d, StringComparison.OrdinalIgnoreCase))).ToList();
            var fichier = deposes.Where(d => Est(c, Path.GetFileNameWithoutExtension(d.Chemin))).OrderByDescending(d => d.Date).Select(d => ((string Chemin, DateTime Date)?)d).FirstOrDefault();
            bool ouvert = ouverts.Any(o => Est(c, o)), service = services.Any(s => Est(c, s));
            if (installes.Count > 0 || service)
                trouves.Add(new(c.Nom, true, installes.Max(p => p.Date), ouvert, service));
            else if (ouvert || fichier is not null)
                trouves.Add(new(c.Nom, false, fichier?.Date, ouvert, false, fichier?.Chemin));
        }
        if (ouverts.Any(o => Est(Assistance, o)))
            trouves.Add(new(Assistance.Nom, true, null, true, false));
        return trouves;
    }

    private static bool Est(Connu connu, string programme) => connu.Fichiers.Any(f => programme.StartsWith(f, StringComparison.OrdinalIgnoreCase));

    private static List<string> Ouverts()
    {
        var noms = new List<string>();
        foreach (var p in Process.GetProcesses())
            using (p)
                noms.Add(p.ProcessName);
        return noms;
    }

    /// <summary>Les programmes des services qui démarrent seuls.</summary>
    private static List<string> Services() => ServicesTiers.Lister().Where(s => s.Demarrage == TypeDemarrageService.Automatique && s.Executable is not null)
        .Select(s => Path.GetFileNameWithoutExtension(s.Executable!)).ToList();

    private static List<(string, DateTime)> Deposes(IEnumerable<string> dossiers) => dossiers.Where(Directory.Exists)
        .SelectMany(d => new DirectoryInfo(d).EnumerateFiles("*.exe", new EnumerationOptions { IgnoreInaccessible = true })).Select(f => (f.FullName, f.CreationTime)).ToList();
}
