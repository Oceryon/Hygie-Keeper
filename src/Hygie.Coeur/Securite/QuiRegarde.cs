using System.Diagnostics;
using Microsoft.Win32;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Reseau;
using Hygie.Coeur.Supervision;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Securite;

/// <summary>Un programme face à un capteur : s'en est-il servi, quand, et en a-t-il encore le droit.</summary>
/// <param name="Cle">Le chemin du programme, ou la famille du paquet pour une application du Microsoft Store.</param>
/// <param name="Debut">Dernier usage ; nul, il en a le droit sans s'en être jamais servi.</param>
/// <param name="Fin">Nul tant que cela dure, ou si Windows n'en a pas noté la fin.</param>
public sealed record AccesCapteur(string Cle, string Nom, bool DuBureau, DateTime? Debut, DateTime? Fin, bool EnCours, bool Permis, bool Disparu = false);

/// <param name="Cle">Le nom que Windows donne au capteur.</param>
/// <param name="Ouvert">Faux : coupé pour tous les programmes, dans les Paramètres.</param>
/// <param name="BureauOuvert">L'unique interrupteur des programmes de bureau : Windows n'en a pas un pour chacun.</param>
public sealed record CapteurWindows(string Cle, string Nom, bool Ouvert, bool BureauOuvert, IReadOnlyList<AccesCapteur> Acces)
{
    public bool EnCours => Acces.Any(a => a.EnCours);

    /// <summary>La page des Paramètres où cela se règle.</summary>
    public string Reglage => "ms-settings:privacy-" + Cle switch
    {
        "userNotificationListener" => "notifications",
        _ => Cle.ToLowerInvariant(),
    };
}

/// <summary>
/// Qui s'est servi de la caméra, du micro, de la position… Windows tient ce registre lui-même, celui de ses propres
/// Paramètres : Hygie le lit, n'écoute rien et n'y change rien. Un programme qui aurait déjà pris le PC entier peut
/// y échapper ; ce relevé montre ce que font les programmes ordinaires, pas ce que cacherait un logiciel espion.
/// </summary>
public static class QuiRegarde
{
    internal const string Racine = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore";
    private const string Bureau = "NonPackaged";

    private static readonly IReadOnlyDictionary<string, string> Titres = new Dictionary<string, string>
    {
        ["webcam"] = "Caméra", ["microphone"] = "Micro", ["location"] = "Position", ["graphicsCaptureProgrammatic"] = "Image de l'écran",
        ["userNotificationListener"] = "Notifications", ["contacts"] = "Contacts",
    };

    public static IReadOnlyList<CapteurWindows> Lire()
    {
        using var moi = Registry.CurrentUser.OpenSubKey(Racine);
        using var tous = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(Racine);
        var paquets = new Lazy<IReadOnlyDictionary<string, string>>(NomsDesPaquets);
        return Lire(moi, tous, DateTime.Now.AddMilliseconds(-Environment.TickCount64), Tourne, f => paquets.Value.GetValueOrDefault(f));
    }

    /// <param name="allumage">Un usage commencé avant et jamais fini a été coupé avec le PC : il ne dure plus.</param>
    /// <param name="tourne">Ce programme de bureau est-il lancé ?</param>
    /// <param name="nomPaquet">Le nom affiché d'une famille de paquet ; nul, l'application n'est plus là.</param>
    internal static IReadOnlyList<CapteurWindows> Lire(RegistryKey? moi, RegistryKey? tous, DateTime allumage, Func<string, bool> tourne, Func<string, string?> nomPaquet)
    {
        var capteurs = new List<CapteurWindows>();
        foreach (var (cle, _) in Releves.Capteurs)
        {
            using var racine = moi?.OpenSubKey(cle);
            using var commun = tous?.OpenSubKey(cle);
            using var bureau = racine?.OpenSubKey(Bureau);
            bool ouvert = !Refuse(racine) && !Refuse(commun), bureauOuvert = ouvert && !Refuse(bureau);
            var acces = new List<AccesCapteur>();
            foreach (var famille in racine?.GetSubKeyNames().Where(n => n != Bureau) ?? [])
            {
                using var k = racine!.OpenSubKey(famille);
                bool permis = ouvert && k?.GetValue("Value") as string == "Allow";
                var (debut, fin) = Instants(k);
                // Une application du Store qui n'a ni le droit ni le passé n'apprend rien : Windows demandera.
                if (debut is null && !permis)
                    continue;
                var nom = nomPaquet(famille);
                acces.Add(new(famille, nom ?? ConsommationReseau.Nommer(famille, SansVolume).Nom, false, debut, fin, debut > allumage && fin is null, permis, nom is null));
            }
            // Windows garde une entrée par version du programme : seule compte la dernière à s'en être servie.
            foreach (var programme in (bureau?.GetSubKeyNames() ?? []).Select(n => LireBureau(bureau!, n)).Where(p => p.Debut is not null)
                .GroupBy(p => Releves.SansVersion(p.Chemin), StringComparer.OrdinalIgnoreCase).Select(g => g.MaxBy(p => p.Debut)))
                acces.Add(new(programme.Chemin, ConsommationReseau.Nommer(programme.Chemin, SansVolume).Nom, true, programme.Debut, programme.Fin,
                    programme.Debut > allumage && programme.Fin is null && tourne(programme.Chemin), bureauOuvert, !File.Exists(programme.Chemin)));
            capteurs.Add(new(cle, Titres[cle], ouvert, bureauOuvert, acces.OrderByDescending(a => a.EnCours).ThenByDescending(a => a.Debut ?? DateTime.MinValue).ThenBy(a => a.Nom, StringComparer.CurrentCultureIgnoreCase).ToList()));
        }
        return capteurs;
    }

    private static readonly Dictionary<string, string> SansVolume = [];

    private static bool Refuse(RegistryKey? cle) => cle?.GetValue("Value") as string == "Deny";

    private static (string Chemin, DateTime? Debut, DateTime? Fin) LireBureau(RegistryKey bureau, string sousCle)
    {
        using var k = bureau.OpenSubKey(sousCle);
        var (debut, fin) = Instants(k);
        return (sousCle.Replace('#', '\\'), debut, fin);
    }

    /// <summary>Windows remet la fin à zéro tant que l'usage dure.</summary>
    private static (DateTime?, DateTime?) Instants(RegistryKey? k)
    {
        if (k?.GetValue("LastUsedTimeStart") is not long debut || debut <= 0)
            return (null, null);
        return (DateTime.FromFileTime(debut), k.GetValue("LastUsedTimeStop") is long fin && fin >= debut ? DateTime.FromFileTime(fin) : null);
    }

    private static bool Tourne(string chemin)
    {
        var lances = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(chemin));
        foreach (var p in lances)
            p.Dispose();
        return lances.Length > 0;
    }

    private static IReadOnlyDictionary<string, string> NomsDesPaquets()
    {
        try { return ApplicationsStore.ListerTout().GroupBy(a => a.Famille).ToDictionary(g => g.Key, g => g.First().Nom, StringComparer.OrdinalIgnoreCase); }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            Suivi.NoterErreur("noms des applications", e);
            return new Dictionary<string, string>();
        }
    }

    /// <summary>« Le 3 décembre à 14:05, pendant 12 min », « En ce moment, depuis 3 min », « Jamais servi ».</summary>
    public static string Quand(AccesCapteur a, DateTime maintenant)
    {
        if (a.Debut is not { } debut)
            return "En a le droit, ne s'en est jamais servi";
        if (a.EnCours)
            return $"En ce moment, depuis {Mots.Duree(maintenant - debut)}";
        var jour = debut.Date == maintenant.Date ? "Aujourd'hui" : debut.Date == maintenant.Date.AddDays(-1) ? "Hier"
            : "Le " + debut.ToString(debut.Year == maintenant.Year ? "d MMMM" : "d MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("fr-FR"));
        return $"{jour} à {debut:HH:mm}{(a.Fin is { } fin && fin - debut >= TimeSpan.FromSeconds(1) ? $", pendant {Mots.Duree(fin - debut)}" : "")}";
    }

    /// <summary>
    /// Les extensions en service qui lisent toutes les pages, mots de passe tapés compris. Celles qu'un autre que toi a
    /// posées passent devant.
    /// </summary>
    public static IReadOnlyList<ExtensionNavigateur> ToutVoir(IEnumerable<ExtensionNavigateur> extensions) =>
        extensions.Where(e => e is { Active: true, ToutLire: true, Origine: not OrigineExtension.Navigateur })
            .OrderByDescending(PoseeParUnAutre).ThenByDescending(e => e.Date ?? DateTime.MinValue).ToList();

    public static bool PoseeParUnAutre(ExtensionNavigateur e) => e.Origine is OrigineExtension.AutreProgramme or OrigineExtension.Dossier or OrigineExtension.Imposee;
}
