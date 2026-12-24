using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Hygie.Coeur.Entretien;

public enum IssueMiseAJour { Reussie, ReussieAvecErreurs, Echouee, Annulee, Autre }

/// <summary>Une installation que Windows Update a tentée.</summary>
/// <param name="Code">Code d'erreur de Windows Update (HRESULT) ; zéro sans erreur.</param>
public sealed record MiseAJourWindows(string Titre, DateTime Date, IssueMiseAJour Issue, int Code)
{
    public string? Kb => WindowsUpdate.Kb(Titre);
}

/// <summary>Une mise à jour qui échoue sans qu'une installation réussie soit venue après.</summary>
/// <param name="Echecs">Tentatives échouées depuis la dernière réussite de cette mise à jour, ou de celles qu'elle remplace.</param>
public sealed record EchecWindowsUpdate(string Titre, string? Kb, int Echecs, DateTime Dernier, int Code)
{
    public string Explication => WindowsUpdate.Explication(Code);

    /// <summary>L'échec vient de Windows lui-même : réessayer ne servira à rien avant une réparation.</summary>
    public bool ComposantsAbimes => Systeme.OutilsWindows.ComposantsPerdus(Code) || unchecked((uint)Code) is 0x800F0831 or 0x80073701;
}

/// <summary>Une mise à jour proposée et pas encore installée.</summary>
public sealed record AttenteWindowsUpdate(string Titre, string? Kb, long Taille, bool Telechargee);

/// <summary>
/// L'état de Windows Update, lu par son interface officielle (Microsoft.Update.Session) et le registre. Rien n'est
/// installé ni modifié ici : Windows Update reste maître de ses mises à jour.
/// </summary>
public static partial class WindowsUpdate
{
    /// <summary>Les installations récentes, de la plus récente à la plus ancienne. Les signatures de l'antivirus sont écartées.</summary>
    public static IReadOnlyList<MiseAJourWindows> Historique(int nombre = 300)
    {
        dynamic session = Hygie.Coeur.Systeme.ComposantsWindows.SessionWindowsUpdate();
        dynamic chercheur = session.CreateUpdateSearcher();
        int total = chercheur.GetTotalHistoryCount();
        var liste = new List<MiseAJourWindows>();
        if (total == 0)
            return liste;
        dynamic entrees = chercheur.QueryHistory(0, Math.Min(total, nombre));
        for (int i = 0; i < entrees.Count; i++)
        {
            dynamic e = entrees.Item(i);
            // Operation : 1 installation, 2 désinstallation.
            if ((int)e.Operation != 1)
                continue;
            string titre = Titre(e.Title ?? "");
            if (titre.Length == 0 || EstSignature(titre))
                continue;
            DateTime date = e.Date;
            liste.Add(new(titre, date.ToLocalTime(), Issue((int)e.ResultCode), (int)e.HResult));
        }
        return liste;
    }

    /// <summary>Les mises à jour proposées et pas installées. Windows Update peut mettre une minute à répondre.</summary>
    public static IReadOnlyList<AttenteWindowsUpdate> EnAttente()
    {
        dynamic session = Hygie.Coeur.Systeme.ComposantsWindows.SessionWindowsUpdate();
        dynamic chercheur = session.CreateUpdateSearcher();
        dynamic resultat = chercheur.Search("IsInstalled=0 and IsHidden=0 and Type='Software'");
        var liste = new List<AttenteWindowsUpdate>();
        for (int i = 0; i < resultat.Updates.Count; i++)
        {
            dynamic u = resultat.Updates.Item(i);
            string titre = Titre(u.Title ?? "");
            if (titre.Length == 0 || EstSignature(titre))
                continue;
            decimal taille = u.MaxDownloadSize;
            liste.Add(new(titre, Kb(titre), (long)taille, (bool)u.IsDownloaded));
        }
        return liste;
    }

    /// <summary>Windows attend un redémarrage pour finir une installation.</summary>
    public static bool RedemarrageAttendu(RegistryKey machine)
    {
        foreach (var cle in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired",
                     @"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending" })
            using (var ouverte = machine.OpenSubKey(cle))
                if (ouverte is not null)
                    return true;
        return false;
    }

    /// <summary>
    /// Les mises à jour qui échouent encore : au moins un échec, et aucune réussite après lui. Une mise à jour réessayée
    /// avec succès ne compte plus. Chaque mois, la cumulative remplace celle d'avant sous un autre numéro : l'ancienne ne
    /// réussira jamais, et toutes ne comptent que pour une, la plus récente.
    /// </summary>
    /// <param name="duPc">La version de Windows en place : ce qu'elle contient déjà n'échoue plus.</param>
    public static IReadOnlyList<EchecWindowsUpdate> Echecs(IEnumerable<MiseAJourWindows> historique, Version? duPc = null) =>
        historique.GroupBy(Famille, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var reussite = g.Where(m => m.Issue is IssueMiseAJour.Reussie or IssueMiseAJour.ReussieAvecErreurs).Select(m => (DateTime?)m.Date).Max();
                var echecs = g.Where(m => m.Issue == IssueMiseAJour.Echouee && (reussite is null || m.Date > reussite) && !DejaEnPlace(VersionVisee(m.Titre), duPc))
                    .OrderByDescending(m => VersionVisee(m.Titre)).ThenByDescending(m => m.Date).ToList();
                return echecs.Count == 0 ? null : new EchecWindowsUpdate(echecs[0].Titre, echecs[0].Kb, echecs.Count, echecs[0].Date, echecs[0].Code);
            })
            .OfType<EchecWindowsUpdate>()
            .OrderByDescending(e => e.Dernier)
            .ToList();

    /// <summary>« 2026-12 Mise à jour .NET (KB1) » succède à « 2026-11 Mise à jour .NET (KB2) » ; les cumulatives de Windows, à toutes les précédentes.</summary>
    private static string Famille(MiseAJourWindows m) => VersionVisee(m.Titre) is not null ? "Windows"
        : Mensuelle().IsMatch(m.Titre) ? Revision().Replace(NumeroKb().Replace(Mensuelle().Replace(m.Titre, ""), ""), "$1")
        : m.Kb ?? m.Titre;

    /// <summary>La version de Windows qu'une cumulative installe, entre parenthèses dans son titre : « (26300.10253) ».</summary>
    internal static Version? VersionVisee(string titre) =>
        VersionDansLeTitre().Match(titre) is { Success: true } m ? new(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)) : null;

    /// <summary>
    /// Deux versions de Windows tirées du même socle (26100 et 26200) reçoivent la même cumulative, sous le même second
    /// nombre : celle dont l'un des deux nombres dépasse celui du PC reste à installer.
    /// </summary>
    internal static bool DejaEnPlace(Version? visee, Version? duPc) => visee is not null && duPc is not null && visee.Major <= duPc.Major && visee.Minor <= duPc.Minor;

    /// <summary>« 26300.10253 », comme Windows l'écrit dans le titre de ses cumulatives.</summary>
    public static Version? VersionDuPc(RegistryKey machine)
    {
        using var cle = machine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        return int.TryParse(cle?.GetValue("CurrentBuildNumber") as string, out int construction) && cle.GetValue("UBR") is int revision ? new(construction, revision) : null;
    }

    /// <summary>« 9ABCDEF12345-Exemple.Atelier » : une application du Store, sous son numéro de produit.</summary>
    internal static string Titre(string brut) => DuStore().Match(brut) is { Success: true } m ? $"{m.Groups[1].Value} (Microsoft Store)" : brut.Trim();

    [GeneratedRegex(@"^\s*9[A-Z0-9]{11}-(.+?)\.?\s*$")]
    private static partial Regex DuStore();

    internal static IssueMiseAJour Issue(int code) => code switch
    {
        2 => IssueMiseAJour.Reussie,
        3 => IssueMiseAJour.ReussieAvecErreurs,
        4 => IssueMiseAJour.Echouee,
        5 => IssueMiseAJour.Annulee,
        _ => IssueMiseAJour.Autre,
    };

    internal static string? Kb(string titre) => NumeroKb().Match(titre) is { Success: true } m ? m.Value.ToUpperInvariant() : null;

    /// <summary>Les mises à jour quotidiennes de l'antivirus : des dizaines par mois, sans rien à en dire.</summary>
    internal static bool EstSignature(string titre) =>
        // Sans « KB » : en français, Windows écrit « 2267602 Ko » et « Ko4052623 ».
        titre.Contains("2267602", StringComparison.Ordinal) || titre.Contains("4052623", StringComparison.Ordinal)
        || titre.Contains("Security Intelligence", StringComparison.OrdinalIgnoreCase) || titre.Contains("veille de sécurité", StringComparison.OrdinalIgnoreCase);

    /// <summary>Ce que veut dire un code d'erreur de Windows Update, et quoi essayer.</summary>
    public static string Explication(int code) => unchecked((uint)code) switch
    {
        0 => "",
        0x80070002 or 0x80070003 or 0x8007000D or 0x8024200B => "Des fichiers de la mise à jour manquent ou sont abîmés. Vide les téléchargements de Windows Update (page Nettoyage), redémarre, réessaie.",
        0x80073712 or 0x800F081F or 0x800F0831 or 0x80073701 or 0x800736B3 => "Des composants de Windows sont abîmés. « Réparer les fichiers de Windows » les remet d'aplomb, puis réessaie.",
        0x800F0922 => "La petite partition réservée à Windows est pleine, ou la connexion a été coupée pendant l'installation (un VPN, souvent). Coupe le VPN et réessaie.",
        0x80070070 or 0x80240038 => "Pas assez de place sur le disque. Libère quelques Go (page Nettoyage), puis réessaie.",
        0x8024402C or 0x80244022 or 0x8024401C or 0x80072EFD or 0x80072EE2 or 0x80072EE7 or 0x80244017 => "Windows Update n'arrive pas à joindre ses serveurs : connexion, proxy ou VPN. Réessaie une fois la connexion stable.",
        0x80072F8F => "L'heure ou la date du PC est fausse : les certificats des serveurs paraissent invalides. Remets l'heure à jour, puis réessaie.",
        0x80070643 => "L'installateur de la mise à jour a échoué. Pour la mise à jour de l'environnement de récupération (KB5034441), c'est connu : la partition de récupération est trop petite, et rien n'est en danger.",
        0x8024A105 or 0x8024A206 or 0x80242016 or 0x80242014 => "Une installation attend un redémarrage. Redémarre Windows, puis réessaie.",
        0x80070005 => "Accès refusé : un antivirus tiers ou un réglage bloque l'installation.",
        0x800F0988 => "Le magasin de composants a besoin d'un nettoyage : « Nettoyer les composants » sur l'Accueil, puis réessaie.",
        0x80246007 or 0x80246010 or 0x80240034 => "Le téléchargement n'est pas allé au bout. Réessaie, connexion stable.",
        0x80070422 => "Le service Windows Update est désactivé : un outil de « débridage » l'a peut-être coupé.",
        0x8007045B => "Windows était en train de s'éteindre : réessaie.",
        0x800706BE or 0x80004005 => "Erreur interne de Windows Update. Redémarre, puis réessaie ; si elle revient, « Réparer les fichiers de Windows ».",
        _ => $"Code 0x{unchecked((uint)code):X8}. Il se cherche tel quel sur le site d'assistance de Microsoft.",
    };

    [GeneratedRegex(@"KB\d{6,8}", RegexOptions.IgnoreCase)]
    private static partial Regex NumeroKb();

    [GeneratedRegex(@"\((\d{5})\.(\d{1,6})\)")]
    private static partial Regex VersionDansLeTitre();

    /// <summary>« .NET 10.0.12 » et « .NET 10.0.13 » se suivent ; « .NET 8 » et « .NET 10 » vivent côte à côte.</summary>
    [GeneratedRegex(@"(\d+)(?:\.\d+)+")]
    private static partial Regex Revision();

    [GeneratedRegex(@"^\d{4}-\d{2}\s+")]
    private static partial Regex Mensuelle();
}
