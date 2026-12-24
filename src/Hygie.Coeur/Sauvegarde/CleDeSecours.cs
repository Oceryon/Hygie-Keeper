using System.Globalization;
using System.Management;
using System.Text;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Sauvegarde;

/// <summary>Où en est BitLocker sur un disque.</summary>
public enum EtatChiffrement
{
    PasChiffre,

    /// <summary>Chiffré, et sa clé garde la porte.</summary>
    Protege,

    /// <summary>Chiffré, mais la clé est écrite en clair à côté : c'est l'état d'un PC neuf où personne n'a ouvert de compte Microsoft.</summary>
    Ouvert,

    /// <summary>Windows en dit juste assez pour savoir qu'il est chiffré ; le reste demande l'administrateur.</summary>
    Cache,

    Verrouille,
}

/// <param name="Volume">Identifiant du volume, qui ne change pas avec la lettre.</param>
/// <param name="Cles">Identifiants des clés de récupération, jamais les clés.</param>
/// <param name="EstWindows">Celui dont dépend le démarrage du PC.</param>
public sealed record DisqueChiffre(string Lettre, string Volume, EtatChiffrement Etat, IReadOnlyList<string> Cles, bool EstWindows);

/// <summary>Ce que l'utilisateur a mis à l'abri. Seul l'identifiant est retenu : il ne sert à rien sans la clé.</summary>
public sealed class CleNotee
{
    public string Identifiant { get; set; } = "";
    public DateTime Date { get; set; }

    /// <summary>Copiée par Hygie dans un fichier, ou retrouvée par l'utilisateur sur sa propre copie.</summary>
    public bool ParHygie { get; set; }
}

public sealed record AvisCle(Niveau Niveau, string Texte);

/// <summary>
/// La clé de récupération BitLocker : quarante-huit chiffres que Windows réclame après un changement de carte mère, de
/// BIOS ou de démarrage. Sans elle, le contenu du disque est perdu, sauvegarde mise à part. Hygie dit si elle existe et si
/// quelqu'un l'a mise à l'abri. Elle ne l'affiche pas, ne la garde pas et ne l'écrit dans aucun journal.
/// </summary>
public static class CleDeSecours
{
    public const string Page = "Sauvegarde › Clé du disque";

    /// <summary>La page où Microsoft range les clés des PC reliés à un compte.</summary>
    public const string PageMicrosoft = "https://account.microsoft.com/devices/recoverykey";

    private const string Espace = @"root\CIMV2\Security\MicrosoftVolumeEncryption";
    private const uint MotDePasseNumerique = 3;

    /// <summary>Les disques internes et externes en service, chiffrés ou non.</summary>
    public static IReadOnlyList<DisqueChiffre> Lire()
    {
        var windows = Path.GetPathRoot(Environment.SystemDirectory)!;
        var details = Privileges.EstAdministrateur() ? Details() : null;
        return Volumes.Lister().Select(l =>
        {
            bool estWindows = l.Racine.Equals(windows, StringComparison.OrdinalIgnoreCase);
            if (details?.GetValueOrDefault(l.Lettre) is { } d)
                return new DisqueChiffre(l.Lettre, l.Volume, d.Etat, d.Cles, estWindows);
            return new DisqueChiffre(l.Lettre, l.Volume, Volumes.EstChiffre(l.Racine) == true ? EtatChiffrement.Cache : EtatChiffrement.PasChiffre, [], estWindows);
        }).ToList();
    }

    /// <summary>Nul si Windows ne répond pas : la fonction manque à certaines éditions.</summary>
    private static Dictionary<string, (EtatChiffrement Etat, IReadOnlyList<string> Cles)>? Details()
    {
        try
        {
            var trouves = new Dictionary<string, (EtatChiffrement, IReadOnlyList<string>)>(StringComparer.OrdinalIgnoreCase);
            using var recherche = new ManagementObjectSearcher(Espace, "SELECT * FROM Win32_EncryptableVolume");
            foreach (var volume in recherche.Get().Cast<ManagementObject>())
                using (volume)
                    if (volume["DriveLetter"] is string lettre)
                    {
                        var etat = Etat(Nombre(volume, "GetConversionStatus", "ConversionStatus"), Nombre(volume, "GetProtectionStatus", "ProtectionStatus"));
                        trouves[lettre] = (etat, etat is EtatChiffrement.PasChiffre or EtatChiffrement.Verrouille ? [] : Identifiants(volume));
                    }
            return trouves;
        }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            Suivi.NoterErreur("clé du disque", e);
            return null;
        }
    }

    /// <param name="conversion">0 en clair, 1 chiffré, 2 en train de l'être, 3 en train de ne plus l'être, 4 et 5 en pause ; nul, Windows ne le dit pas.</param>
    /// <param name="protection">0 coupée, 1 en place, 2 inconnue : le disque est verrouillé.</param>
    internal static EtatChiffrement Etat(uint? conversion, uint? protection) => (conversion, protection) switch
    {
        (_, 2) => EtatChiffrement.Verrouille,
        (0 or 3, _) => EtatChiffrement.PasChiffre,
        (_, 1) => EtatChiffrement.Protege,
        (null, _) => EtatChiffrement.PasChiffre,
        _ => EtatChiffrement.Ouvert,
    };

    private static uint? Nombre(ManagementObject volume, string methode, string sortie)
    {
        using var reponse = volume.InvokeMethod(methode, null, null);
        return reponse is null || Code(reponse) != 0 ? null : Convert.ToUInt32(reponse[sortie], CultureInfo.InvariantCulture);
    }

    private static uint Code(ManagementBaseObject reponse) => Convert.ToUInt32(reponse["ReturnValue"], CultureInfo.InvariantCulture);

    private static IReadOnlyList<string> Identifiants(ManagementObject volume)
    {
        using var question = volume.GetMethodParameters("GetKeyProtectors");
        question["KeyProtectorType"] = MotDePasseNumerique;
        using var reponse = volume.InvokeMethod("GetKeyProtectors", question, null);
        return reponse is not null && Code(reponse) == 0 && reponse["VolumeKeyProtectorID"] is string[] cles ? cles.Select(Nettoyer).ToList() : [];
    }

    /// <summary>La clé elle-même, juste le temps de l'écrire là où l'utilisateur l'a demandé.</summary>
    private static string? LireLaCle(string lettre, string identifiant)
    {
        using var recherche = new ManagementObjectSearcher(Espace, "SELECT * FROM Win32_EncryptableVolume");
        using var volume = recherche.Get().Cast<ManagementObject>().FirstOrDefault(v => string.Equals(v["DriveLetter"] as string, lettre, StringComparison.OrdinalIgnoreCase));
        if (volume is null)
            return null;
        using var question = volume.GetMethodParameters("GetKeyProtectorNumericalPassword");
        question["VolumeKeyProtectorID"] = $"{{{identifiant}}}";
        using var reponse = volume.InvokeMethod("GetKeyProtectorNumericalPassword", question, null);
        return reponse is not null && Code(reponse) == 0 ? reponse["NumericalPassword"] as string : null;
    }

    private static string Nettoyer(string identifiant) => identifiant.Trim('{', '}', ' ').ToUpperInvariant();

    /// <summary>Les huit caractères que Windows montre sur l'écran bleu, et qu'il faut retrouver sur la copie.</summary>
    public static string Court(string identifiant) => identifiant.Length <= 8 ? identifiant : identifiant[..8];

    /// <summary>
    /// Ce que l'utilisateur lit sur sa copie est-il bien l'identifiant d'une clé de ce disque ? Le début suffit, c'est tout ce
    /// que Windows montrera le jour venu. Nul sinon.
    /// </summary>
    public static string? Reconnaitre(DisqueChiffre disque, string saisi)
    {
        var lu = Nettoyer(saisi).Replace(" ", "", StringComparison.Ordinal);
        return lu.Length < 8 ? null : disque.Cles.FirstOrDefault(c => c.StartsWith(lu, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Huit groupes de six chiffres, chacun multiple de onze : une clé mal recopiée se voit.</summary>
    internal static bool EstUneCle(string cle) => cle.Split('-') is { Length: 8 } groupes
        && groupes.All(g => g.Length == 6 && g.All(char.IsAsciiDigit) && int.Parse(g, CultureInfo.InvariantCulture) is var n && n % 11 == 0 && n / 11 < 65536);

    public static AvisCle Juger(DisqueChiffre disque, CleNotee? notee) => disque.Etat switch
    {
        EtatChiffrement.PasChiffre => new(Niveau.Information, disque.EstWindows
            ? $"{disque.Lettre} n'est pas chiffré : il n'y a pas de clé à garder. Qui emporte le PC ou son disque lit tout."
            : $"{disque.Lettre} n'est pas chiffré : il n'y a pas de clé à garder."),
        EtatChiffrement.Verrouille => new(Niveau.Information, $"{disque.Lettre} est verrouillé : ouvre-le avec son mot de passe pour en savoir plus."),
        EtatChiffrement.Cache => new(notee is null ? Niveau.Alerte : Niveau.Information, $"{disque.Lettre} est chiffré. Windows ne montre l'identifiant de sa clé qu'à un administrateur."
            + (notee is null ? "" : $" Le {notee.Date:dd/MM/yyyy}, sa clé était à l'abri.")),
        EtatChiffrement.Ouvert => new(Niveau.Alerte, $"{disque.Lettre} est chiffré, mais la protection est suspendue : sa clé est écrite à côté, et n'importe qui l'ouvre. "
            + "Windows l'active en principe quand un compte Microsoft est relié au PC, ou depuis sa page de chiffrement."),
        _ when disque.Cles.Count == 0 => new(Niveau.Alerte, $"{disque.Lettre} est chiffré et n'a aucune clé de récupération. Si Windows refuse un jour de l'ouvrir, rien ne le fera. Ajoutes-en une depuis la page de chiffrement de Windows."),
        _ when notee is null => new(Niveau.Alerte, $"{disque.Lettre} est chiffré, et rien ne dit que sa clé de récupération est à l'abri. Un changement de carte mère ou de BIOS suffit pour que Windows la réclame."),
        _ when !disque.Cles.Contains(notee.Identifiant, StringComparer.OrdinalIgnoreCase) => new(Niveau.Alerte, $"La clé de {disque.Lettre} a changé depuis le {notee.Date:dd/MM/yyyy} : ta copie n'ouvrira plus ce disque. Refais-en une."),
        _ => new(Niveau.Bon, $"{disque.Lettre} est chiffré, et sa clé est à l'abri depuis le {notee.Date:dd/MM/yyyy}."),
    };

    public static CleNotee? Notee(Preferences p, DisqueChiffre disque) => p.ClesDeSecours.GetValueOrDefault(disque.Volume);

    public static void Noter(DisqueChiffre disque, string identifiant, bool parHygie, DateTime maintenant) =>
        Preferences.Modifier(p => p.ClesDeSecours[disque.Volume] = new() { Identifiant = identifiant, Date = maintenant, ParHygie = parHygie });

    /// <summary>
    /// Pourquoi la clé ne peut pas aller là, ou nul. Sur le disque qu'elle ouvre, ou sur un autre du même appareil, elle
    /// serait enfermée avec ce qu'elle doit rendre.
    /// </summary>
    internal static string? Refus(string fichier, DisqueChiffre disque, Func<string, (string? Volume, int? Physique)> situer, Func<string, bool> estChiffre)
    {
        if (Volumes.CheminReseau(fichier) is not null)
            return null;
        var (la, laPhysique) = situer(fichier);
        var (ici, iciPhysique) = situer(disque.Lettre + @"\");
        if (string.Equals(la, ici ?? disque.Volume, StringComparison.OrdinalIgnoreCase))
            return $"C'est le disque que cette clé doit ouvrir : le jour venu, elle serait enfermée dedans. Choisis une clé USB, un autre disque ou un dossier du réseau.";
        if (laPhysique is { } p && p == iciPhysique)
            return "Ce lecteur est sur le même disque : une panne ou un vol emporterait les deux. Choisis une clé USB, un autre disque ou un dossier du réseau.";
        return estChiffre(Path.GetPathRoot(fichier)!) ? "Ce disque est chiffré lui aussi : il faudrait sa propre clé pour lire celle-ci. Choisis un support qui ne l'est pas, et range-le ailleurs que près du PC." : null;
    }

    public static string? Refus(string fichier, DisqueChiffre disque) =>
        Refus(fichier, disque, f => (Volumes.Identifiant(f), Volumes.Disque(f).Numero), r => Volumes.EstChiffre(r) == true);

    /// <summary>Écrit la clé dans le fichier choisi, la relit, puis note qu'elle est à l'abri.</summary>
    /// <exception cref="IOException">Le support a refusé, ou n'a pas rendu ce qu'on lui a donné.</exception>
    /// <exception cref="InvalidOperationException">Windows n'a pas donné la clé, ou l'endroit ne convient pas.</exception>
    public static void Copier(DisqueChiffre disque, string fichier, DateTime maintenant)
    {
        if (Refus(fichier, disque) is { } refus)
            throw new InvalidOperationException(refus);
        var identifiant = disque.Cles.FirstOrDefault() ?? throw new InvalidOperationException($"{disque.Lettre} n'a pas de clé de récupération.");
        var cle = LireLaCle(disque.Lettre, identifiant);
        if (cle is null || !EstUneCle(cle))
            throw new InvalidOperationException("Windows n'a pas donné la clé.");
        Ecrire(fichier, Texte(disque.Lettre, identifiant, cle, Environment.MachineName, maintenant));
        Noter(disque, identifiant, true, maintenant);
    }

    internal static void Ecrire(string fichier, string texte)
    {
        using var tenu = DossierTenu.Creer(Path.GetDirectoryName(Path.GetFullPath(fichier))!);
        DossierDonnees.Ecrire(fichier, texte, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        if (File.ReadAllText(fichier) != texte)
            throw new IOException("Le fichier relu n'est pas celui qui a été écrit : ce support n'est pas sûr, choisis-en un autre.");
    }

    /// <summary>Le fichier sera lu un mauvais jour, sur un autre appareil, par quelqu'un d'inquiet : il dit tout, dans l'ordre.</summary>
    internal static string Texte(string lettre, string identifiant, string cle, string pc, DateTime maintenant) => string.Join(Environment.NewLine,
        Systeme.Langue.T("Clé de récupération BitLocker"),
        "",
        Systeme.Langue.T($"PC : {pc}, disque {lettre}, le {maintenant:dd/MM/yyyy}"),
        Systeme.Langue.T($"Identifiant : {identifiant}"),
        Systeme.Langue.T($"Clé : {cle}"),
        "",
        Systeme.Langue.T("Si Windows demande la clé de récupération, compare les huit premiers caractères de l'identifiant avec ceux de l'écran, puis tape les 48 chiffres."),
        Systeme.Langue.T("Qui a cette clé peut lire le disque. Ne la garde pas avec le PC."),
        "");

    /// <summary>Rien à dire d'un PC sans disque chiffré : l'Accueil ne parle que de ce qui le concerne.</summary>
    public static IReadOnlyList<PointVerifie> Points(IReadOnlyList<DisqueChiffre> disques, Preferences p) => disques
        .Where(d => d.Etat is not (EtatChiffrement.PasChiffre or EtatChiffrement.Verrouille))
        .Select(d => Juger(d, Notee(p, d)) is var a ? new PointVerifie("Clé du disque", a.Texte, a.Niveau, Page) : null!).ToList();
}
