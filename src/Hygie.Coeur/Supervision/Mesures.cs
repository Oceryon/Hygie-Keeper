using System.ComponentModel;
using System.Net;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Hygie.Coeur.Surveillance;

namespace Hygie.Coeur.Supervision;

/// <param name="Cpu">Temps de processeur consommé depuis le lancement.</param>
/// <param name="Ecrit">Octets écrits depuis le lancement, sur disque ou ailleurs.</param>
/// <param name="Lu">Octets lus depuis le lancement.</param>
/// <param name="Parent">Celui qui l'a lancé, peut-être disparu depuis.</param>
public sealed record ProcessusVu(int Id, string Nom, TimeSpan Cpu, long MemoirePrivee, long MemoireTravail, long Ecrit, long Creation, int Parent = 0, long Lu = 0);

/// <summary>
/// Tous les processus en un seul appel, protégés compris, sans ouvrir chacun d'eux : c'est ainsi que lit le
/// Gestionnaire des tâches, et la seule façon de regarder souvent sans peser.
/// </summary>
public static class TableProcessus
{
    private const int InformationProcessus = 5;
    private const uint TropCourt = 0xC0000004;
    private static int _taille = 1 << 20;

    public static IReadOnlyList<ProcessusVu> Lire()
    {
        if (IntPtr.Size != 8)
            throw new PlatformNotSupportedException("Windows 64 bits seulement.");
        while (true)
        {
            int taille = _taille;
            var tampon = Marshal.AllocHGlobal(taille);
            try
            {
                uint code = NtQuerySystemInformation(InformationProcessus, tampon, taille, out int voulue);
                if (code == TropCourt)
                {
                    _taille = Math.Max(voulue, taille) + (1 << 18);
                    continue;
                }
                return code == 0 ? Interpreter(tampon) : throw new Win32Exception($"Liste des processus refusée (0x{code:X8}).");
            }
            finally { Marshal.FreeHGlobal(tampon); }
        }
    }

    // Décalages de SYSTEM_PROCESS_INFORMATION en 64 bits, inchangés depuis Windows Vista.
    private static List<ProcessusVu> Interpreter(IntPtr p)
    {
        var liste = new List<ProcessusVu>(400);
        while (true)
        {
            int id = (int)Marshal.ReadInt64(p, 80);
            if (id != 0)  // 0 est le temps où le processeur ne fait rien
            {
                var image = Marshal.ReadIntPtr(p, 64);
                var nom = image == IntPtr.Zero ? "" : Marshal.PtrToStringUni(image, (ushort)Marshal.ReadInt16(p, 56) / 2);
                if (nom.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    nom = nom[..^4];
                liste.Add(new ProcessusVu(id, nom, new TimeSpan(Marshal.ReadInt64(p, 40) + Marshal.ReadInt64(p, 48)),
                    Marshal.ReadInt64(p, 200), Marshal.ReadInt64(p, 144), Marshal.ReadInt64(p, 240), Marshal.ReadInt64(p, 32), (int)Marshal.ReadInt64(p, 88), Marshal.ReadInt64(p, 232)));
            }
            int suivant = Marshal.ReadInt32(p);
            if (suivant == 0)
                return liste;
            p += suivant;
        }
    }

    [DllImport("ntdll.dll")]
    private static extern uint NtQuerySystemInformation(int classe, IntPtr tampon, int taille, out int voulue);
}

/// <summary>Une lecture sert à tous les veilleurs du même tour.</summary>
public sealed class MesuresCommunes : IDisposable
{
    private IReadOnlyList<ProcessusVu> _processus = [];
    private long _lu = -1;
    private ChargeGraphique? _graphique;

    /// <summary>L'antenne Starlink de la maison, si elle répond : un veilleur suit sa position, un autre lui demande la cause des coupures.</summary>
    public AntenneStarlink Antenne { get; } = new();

    /// <summary>Moment de la dernière lecture des processus, en millisecondes.</summary>
    public long Instant => _lu;

    public IReadOnlyList<ProcessusVu> Processus()
    {
        if (_lu < 0 || Environment.TickCount64 - _lu > 4000)
        {
            _processus = TableProcessus.Lire();
            _lu = Environment.TickCount64;
        }
        return _processus;
    }

    /// <summary>Part de la carte graphique occupée par chaque processus, en pourcentage.</summary>
    public IReadOnlyDictionary<int, double> Graphique() => (_graphique ??= new ChargeGraphique()).Lire();

    /// <summary>Processus de la fenêtre au premier plan ; zéro s'il n'y en a pas.</summary>
    public static int PremierPlan()
    {
        _ = GetWindowThreadProcessId(GetForegroundWindow(), out int id);
        return id;
    }

    /// <summary>Temps écoulé depuis le dernier geste au clavier ou à la souris. Windows n'en dit pas plus, et on ne demande pas plus.</summary>
    public static TimeSpan SansGeste()
    {
        var info = new LASTINPUTINFO { cbSize = 8 };
        return GetLastInputInfo(ref info) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.dwTime)) : TimeSpan.Zero;
    }

    public void Dispose()
    {
        _graphique?.Dispose();
        Antenne.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO { public uint cbSize, dwTime; }

    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr fenetre, out int processus);
}

/// <summary>Des compteurs de performance de Windows, relevés ensemble ; le premier relevé ne sert que de départ.</summary>
public class CompteursWindows : IDisposable
{
    public const string PagesRelues = @"\Memory\Pages Input/sec", Vitesse = @"\Processor Information(_Total)\% Processor Performance",
        Differes = @"\Processor(_Total)\% DPC Time", Interruptions = @"\Processor(_Total)\% Interrupt Time",
        Repos = @"\PhysicalDisk(*)\% Idle Time", Attente = @"\PhysicalDisk(*)\Avg. Disk sec/Transfer";

    private const uint EnDouble = 0x200, SansPlafond = 0x8000, ResteALire = 0x800007D2;
    private const int PasElement = 24;
    private readonly IntPtr _requete;
    private readonly Dictionary<string, IntPtr> _compteurs = [];

    public CompteursWindows() : this(PagesRelues, Vitesse, Differes, Interruptions, Repos, Attente) { }

    /// <summary>Un compteur que ce PC n'a pas se lit comme vide.</summary>
    protected CompteursWindows(params string[] chemins)
    {
        if (PdhOpenQuery(null, IntPtr.Zero, out _requete) != 0)
            return;
        foreach (var chemin in chemins)
            if (PdhAddEnglishCounter(_requete, chemin, IntPtr.Zero, out var compteur) == 0)
                _compteurs[chemin] = compteur;
        Relever();
    }

    protected bool Existe(string chemin) => _compteurs.ContainsKey(chemin);

    public void Relever() => _ = PdhCollectQueryData(_requete);

    public double? Total(string chemin) => Lire(chemin) is [var unique, ..] ? unique.Valeur : null;

    /// <summary>Une valeur par disque ou par carte, sans le total que Windows ajoute.</summary>
    public IReadOnlyDictionary<string, double> ParNom(string chemin) =>
        Lire(chemin).Where(v => v.Nom != "_Total").DistinctBy(v => v.Nom).ToDictionary(v => v.Nom, v => v.Valeur);

    protected IReadOnlyList<(string Nom, double Valeur)> Lire(string chemin)
    {
        var valeurs = new List<(string, double)>();
        int taille = 0;
        if (!_compteurs.TryGetValue(chemin, out var compteur) || PdhGetFormattedCounterArray(compteur, EnDouble | SansPlafond, ref taille, out _, IntPtr.Zero) != ResteALire)
            return valeurs;
        var tampon = Marshal.AllocHGlobal(taille);
        try
        {
            if (PdhGetFormattedCounterArray(compteur, EnDouble | SansPlafond, ref taille, out int nombre, tampon) != 0)
                return valeurs;
            for (int i = 0; i < nombre; i++)
            {
                var element = tampon + i * PasElement;
                // Au-delà de 0 et 1, le compteur n'a pas encore deux relevés à comparer.
                if (Marshal.ReadInt32(element, 8) is 0 or 1)
                    valeurs.Add((Marshal.PtrToStringUni(Marshal.ReadIntPtr(element)) ?? "", BitConverter.Int64BitsToDouble(Marshal.ReadInt64(element, 16))));
            }
            return valeurs;
        }
        finally { Marshal.FreeHGlobal(tampon); }
    }

    public void Dispose()
    {
        _ = PdhCloseQuery(_requete);
        GC.SuppressFinalize(this);
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhOpenQueryW")] private static extern uint PdhOpenQuery(string? source, IntPtr donnee, out IntPtr requete);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhAddEnglishCounterW")] private static extern uint PdhAddEnglishCounter(IntPtr requete, string chemin, IntPtr donnee, out IntPtr compteur);
    [DllImport("pdh.dll")] private static extern uint PdhCollectQueryData(IntPtr requete);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhGetFormattedCounterArrayW")] private static extern uint PdhGetFormattedCounterArray(IntPtr compteur, uint format, ref int taille, out int nombre, IntPtr tampon);
    [DllImport("pdh.dll")] private static extern uint PdhCloseQuery(IntPtr requete);
}

/// <summary>Compteur « GPU Engine » de Windows, celui du Gestionnaire des tâches.</summary>
public sealed partial class ChargeGraphique : CompteursWindows
{
    private const string Chemin = @"\GPU Engine(*)\Utilization Percentage";

    public ChargeGraphique() : base(Chemin)
    {
        if (!Existe(Chemin))
            throw new InvalidOperationException("Windows ne mesure pas la carte graphique de ce PC.");
    }

    public IReadOnlyDictionary<int, double> Lire()
    {
        Relever();
        var parts = new Dictionary<int, double>();
        foreach (var (nom, part) in Lire(Chemin))
            // Un programme occupe plusieurs moteurs (3D, vidéo, copie) : le plus chargé donne la mesure.
            if (part > 0 && Identifiant().Match(nom) is { Success: true } m)
                parts[int.Parse(m.Groups[1].ValueSpan)] = Math.Max(parts.GetValueOrDefault(int.Parse(m.Groups[1].ValueSpan)), part);
        return parts;
    }

    [GeneratedRegex(@"^pid_(\d+)_")]
    private static partial Regex Identifiant();
}

public sealed record Connexion(int Processus, bool Ecoute, IPEndPoint Locale, IPEndPoint Distante);

/// <summary>Connexions TCP et le programme qui tient chacune. Jamais leur contenu.</summary>
public static class TableConnexions
{
    private const int ToutesAvecProcessus = 5;  // TCP_TABLE_OWNER_PID_ALL
    private const int EnEcoute = 2, Etablie = 5, TropCourt = 122;

    public static IReadOnlyList<Connexion> Lire() => [.. Lire(2, 24, Ipv4), .. Lire(23, 56, Ipv6)];

    private static List<Connexion> Lire(int famille, int pas, Func<IntPtr, Connexion?> interpreter)
    {
        int taille = 1 << 16;
        while (true)
        {
            var tampon = Marshal.AllocHGlobal(taille);
            try
            {
                int code = GetExtendedTcpTable(tampon, ref taille, false, famille, ToutesAvecProcessus, 0);
                if (code == TropCourt)
                    continue;
                if (code != 0)
                    throw new Win32Exception(code);
                var liste = new List<Connexion>();
                for (int i = 0, nombre = Marshal.ReadInt32(tampon); i < nombre; i++)
                    if (interpreter(tampon + 4 + i * pas) is { } c)
                        liste.Add(c);
                return liste;
            }
            finally { Marshal.FreeHGlobal(tampon); }
        }
    }

    private static Connexion? Ipv4(IntPtr l) => Creer(Marshal.ReadInt32(l), Marshal.ReadInt32(l, 20),
        Adresse(l, 4, 4), Marshal.ReadInt32(l, 8), Adresse(l, 12, 4), Marshal.ReadInt32(l, 16));

    private static Connexion? Ipv6(IntPtr l) => Creer(Marshal.ReadInt32(l, 48), Marshal.ReadInt32(l, 52),
        Adresse(l, 0, 16), Marshal.ReadInt32(l, 20), Adresse(l, 24, 16), Marshal.ReadInt32(l, 44));

    private static Connexion? Creer(int etat, int processus, IPAddress locale, int portLocal, IPAddress distante, int portDistant) =>
        etat is EnEcoute or Etablie ? new(processus, etat == EnEcoute, new(locale, Port(portLocal)), new(distante, Port(portDistant))) : null;

    private static IPAddress Adresse(IntPtr l, int decalage, int longueur)
    {
        var octets = new byte[longueur];
        Marshal.Copy(l + decalage, octets, 0, longueur);
        return new IPAddress(octets);
    }

    private static int Port(int brut) => (ushort)IPAddress.NetworkToHostOrder((short)brut);

    /// <summary>Faux pour ce PC et le réseau de la maison.</summary>
    internal static bool SurInternet(IPAddress a)
    {
        if (a.IsIPv4MappedToIPv6)
            a = a.MapToIPv4();
        if (IPAddress.IsLoopback(a) || a.Equals(IPAddress.Any) || a.Equals(IPAddress.IPv6Any) || a.IsIPv6LinkLocal || a.IsIPv6UniqueLocal)
            return false;
        var o = a.GetAddressBytes();
        return o.Length != 4 || !(o[0] == 10 || o[0] == 172 && o[1] is >= 16 and < 32 || o[0] == 192 && o[1] == 168 || o[0] == 169 && o[1] == 254);
    }

    [DllImport("iphlpapi.dll")]
    private static extern int GetExtendedTcpTable(IntPtr table, ref int taille, bool trier, int famille, int classe, int reserve);
}
