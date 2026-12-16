using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Runtime.InteropServices;
using Windows.Networking.Connectivity;

namespace Hygie.Coeur.Surveillance;

/// <summary>Une carte réseau qui gagne ou perd Internet, à la seconde où Windows l'a vu.</summary>
/// <param name="Reliee">Faux si la carte n'est plus branchée à rien ; vrai si elle l'est, avec ou sans Internet.</param>
public sealed record PassageReseau(DateTime Quand, string Carte, bool AvaitInternet, bool AInternet, bool Reliee);

/// <param name="Nom">Nom du réseau (« STARLINK », celui du Wi-Fi).</param>
/// <param name="Limitee">Windows la sait comptée : le plus souvent, un partage de téléphone.</param>
public sealed record ReseauActif(string Nom, bool Limitee, bool Internet);

/// <summary>
/// Ce que Windows note lui-même de ses connexions. Son journal donne l'heure exacte de chaque perte, carte par
/// carte : une coupure de dix secondes s'y voit, même quand une autre connexion prend le relais.
/// </summary>
public sealed class JournalConnexions(Func<bool> connecte)
{
    private const string Journal = "Microsoft-Windows-NCSI/Operational";

    // Les pertes vues en IPv4 seulement : en IPv6, Windows en signale sans que rien ne s'arrête.
    private const string Passages = "EventID=4042";
    private const string EnIPv4 = "EventData[Data[@Name='Family']='0']";

    private static readonly EventLogPropertySelector Champs = new([
        "Event/EventData/Data[@Name='InterfaceGuid']", "Event/EventData/Data[@Name='PreviousCapability']", "Event/EventData/Data[@Name='Capability']"]);

    private readonly bool _tenu = EstTenu();
    private bool? _avant;

    private static bool EstTenu()
    {
        try
        {
            using var reglage = new EventLogConfiguration(Journal);
            return reglage.IsEnabled;
        }
        catch (Exception e) when (e is EventLogException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Ce qui a changé après cet instant, dans l'ordre. Sans ce journal, l'avis de Windows à l'instant, tous réseaux confondus.</summary>
    public IReadOnlyList<PassageReseau> Depuis(DateTime instant)
    {
        if (_tenu)
            return Lire(instant, null);
        bool avant = _avant ?? connecte(), actuel = connecte();
        _avant = actuel;
        return avant == actuel ? [] : [new(DateTime.Now, "", avant, actuel, actuel)];
    }

    /// <summary>Combien de fois une connexion restée branchée a perdu Internet ; nul si Windows n'en garde pas trace.</summary>
    public int? Compter(DateTime debut, DateTime fin) =>
        _tenu ? Lire(debut, fin).Count(p => p is { AvaitInternet: true, AInternet: false, Reliee: true }) : null;

    private static List<PassageReseau> Lire(DateTime debut, DateTime? fin)
    {
        var requete = $"*[System[{Passages} and TimeCreated[@SystemTime > '{Utc(debut)}'{(fin is { } f ? $" and @SystemTime < '{Utc(f)}'" : "")}]] and {EnIPv4}]";
        var liste = new List<PassageReseau>();
        using var lecteur = new EventLogReader(new EventLogQuery(Journal, PathType.LogName, requete));
        while (lecteur.ReadEvent() is EventLogRecord e)
            using (e)
            {
                var v = e.GetPropertyValues(Champs);
                int avant = Nombre(v[1]), apres = Nombre(v[2]);
                if (e.TimeCreated is { } quand && v[0] is { } carte)
                    liste.Add(new(quand, Cle($"{carte}"), avant == 2, apres == 2, apres > 0));
            }
        return liste;
    }

    private static int Nombre(object? valeur) => Convert.ToInt32(valeur, CultureInfo.InvariantCulture);

    private static string Utc(DateTime d) => d.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);

    internal static string Cle(string carte) => Guid.TryParse(carte, out var g) ? g.ToString() : carte;

    /// <summary>Les connexions du moment, par carte réseau.</summary>
    public static IReadOnlyDictionary<string, ReseauActif> Actifs()
    {
        var liste = new Dictionary<string, ReseauActif>();
        var noms = Noms();
        foreach (var profil in NetworkInformation.GetConnectionProfiles())
            if (profil.NetworkAdapter is { } carte && profil.GetNetworkConnectivityLevel() is var niveau && niveau != NetworkConnectivityLevel.None)
                liste[carte.NetworkAdapterId.ToString()] = new(noms.GetValueOrDefault(carte.NetworkAdapterId.ToString()) ?? profil.ProfileName, profil.GetConnectionCost().NetworkCostType is NetworkCostType.Fixed or NetworkCostType.Variable,
                    niveau == NetworkConnectivityLevel.InternetAccess);
        return liste;
    }

    /// <summary>Le nom que Windows montre (« STARLINK »), là où le profil dirait seulement « Ethernet ».</summary>
    private static Dictionary<string, string> Noms()
    {
        var noms = new Dictionary<string, string>();
        try
        {
            var liste = (IGestionnaire)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"))!)!;
            var connexions = liste.Connexions();
            while (connexions.Suivante(1, out var connexion, out uint lues) == 0 && lues == 1 && connexion is not null)
                if (connexion.Reseau().Nom() is { Length: > 0 } nom)
                    noms[connexion.Carte().ToString()] = nom;
        }
        // Une connexion peut disparaître entre deux questions : le nom du profil suffira.
        catch (Exception e) when (e is COMException or InvalidCastException) { }
        return noms;
    }

    // Les interfaces de Windows, réduites aux méthodes utiles ; les autres ne tiennent que leur place dans la table.
    [ComImport, Guid("DCB00000-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IGestionnaire
    {
        void Reseaux();
        void Reseau();
        IListeConnexions Connexions();
    }

    [ComImport, Guid("DCB00006-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IListeConnexions
    {
        void Enumerateur();

        [PreserveSig]
        int Suivante(uint nombre, out IConnexion? connexion, out uint lues);
    }

    [ComImport, Guid("DCB00005-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IConnexion
    {
        IReseau Reseau();
        void SurInternet();
        void Connectee();
        void Portee();
        void Identifiant();
        Guid Carte();
    }

    [ComImport, Guid("DCB00002-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IReseau
    {
        [return: MarshalAs(UnmanagedType.BStr)]
        string Nom();
    }
}
