using System.Text;
using System.Text.RegularExpressions;
using Hygie.Coeur.Entretien;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Pilotes;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Supervision;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.Coeur.Depannage;

/// <summary>Tout ce qu'une personne qui aide demande d'habitude, l'une après l'autre.</summary>
public sealed record RelevesAide
{
    public IReadOnlyList<ThemeFiche> Fiche { get; init; } = [];
    public IReadOnlyList<GroupePlantages> Plantages { get; init; } = [];
    public IReadOnlyList<ServiceEnEchec> Services { get; init; } = [];
    public IReadOnlyList<EchecWindowsUpdate> MisesAJour { get; init; } = [];
    public IReadOnlyList<PeripheriqueEnPanne> Appareils { get; init; } = [];
    public IReadOnlyList<(string Nom, DateTime? Date)> Programmes { get; init; } = [];
    public IReadOnlyList<Evenement> Journal { get; init; } = [];
    public IReadOnlyList<string> NonLus { get; init; } = [];
}

/// <summary>
/// Un seul texte à envoyer à qui sait aider : le problème avec tes mots, de quoi est fait le PC, ses pannes récentes et ce
/// qui a changé. Les noms de personne, de PC, de réseau et les adresses en sont retirés ; l'utilisateur relit avant d'envoyer.
/// </summary>
public static partial class DossierAide
{
    public const string Page = "Demander de l'aide";
    private const int Jours = 30, LignesParTheme = 15;

    /// <summary>Les veilleurs qui disent un changement du PC. Les fichiers, les sites et les connexions n'ont rien à faire là.</summary>
    private static readonly string[] Veilleurs = ["demarrage", "services", "taches", "defaut", "reglages", "versions", "protections", "extensions", "disques", "erreurs"];

    public static RelevesAide Lire(DateTime maintenant)
    {
        var lectures = new Lectures("aide");
        var depuis = maintenant.AddDays(-Jours);
        var releves = new RelevesAide
        {
            Fiche = lectures.Essayer("la fiche du PC", FichePc.Lire, []),
            Plantages = lectures.Essayer("les plantages", () => Entretien.Plantages.Regrouper(Entretien.Plantages.Lire(depuis)), []),
            Services = lectures.Essayer("les services", () => ServicesEnEchec.Lire(depuis), []),
            MisesAJour = lectures.Essayer("Windows Update", () => WindowsUpdate.Echecs(WindowsUpdate.Historique(), WindowsUpdate.VersionDuPc(Registry.LocalMachine)), []),
            Appareils = lectures.Essayer("les appareils", PilotesMateriel.EnPanne, []),
            Programmes = lectures.Essayer("les programmes", () => new InventaireProgrammes(SourcesProgrammes.Systeme()).Lister().Where(p => p.DateInstallation >= depuis.Date).Select(p => ($"{p.Nom} {p.Version}".Trim(), p.DateInstallation)).ToList(), []),
            Journal = lectures.Essayer("le journal de la supervision", () => new JournalSupervision(JournalSupervision.DossierParDefaut).Lire(depuis), []),
        };
        return releves with { NonLus = lectures.Manquees };
    }

    public static string EnTexte(string probleme, RelevesAide r, DateTime maintenant)
    {
        var texte = new StringBuilder($"Demande d'aide, le {maintenant:dd/MM/yyyy}\r\n\r\nLe problème\r\n{(probleme.Trim().Length == 0 ? "(à décrire)" : probleme.Trim())}\r\n\r\n");
        texte.Append(FichePc.EnTexte(r.Fiche));
        Theme($"Pannes des {Jours} derniers jours", [
            .. r.Plantages.Select(p => $"{p.Programme} : {Nature(p.Nature)}, {p.Nombre} fois, la dernière le {p.Dernier:dd/MM/yyyy à HH:mm}{(p.Ou.Length == 0 ? "" : $" ({p.Ou})")}"),
            .. r.Services.Select(s => $"{s.Nom} : {s.Constat} {s.Motif}".Trim()),
            .. r.MisesAJour.Select(m => $"Mise à jour de Windows refusée : {m.Titre}, code 0x{m.Code:X8}"),
            .. r.Appareils.Select(a => $"{a.Nom} : {PilotesMateriel.Probleme(a.Code)}")]);
        Theme("Ce qui a changé", [
            .. r.Programmes.OrderByDescending(p => p.Date).Select(p => $"{p.Date:dd/MM/yyyy} : {p.Nom}, installé ou mis à jour"),
            .. r.Journal.Where(e => Veilleurs.Contains(e.Veilleur)).OrderByDescending(e => e.Date).Select(e => $"{e.Date:dd/MM/yyyy} : {e.Titre}").Distinct()]);
        if (r.NonLus.Count > 0)
            texte.Append($"\r\n{Lectures.Dire(r.NonLus)}\r\n");
        return texte.ToString();

        void Theme(string nom, List<string> lignes)
        {
            texte.Append($"\r\n{nom}\r\n");
            if (lignes.Count == 0)
                texte.Append("- rien\r\n");
            foreach (var l in lignes.Take(LignesParTheme))
                texte.Append($"- {l}\r\n");
            if (lignes.Count > LignesParTheme)
                texte.Append($"- et {Mots.Nombre(lignes.Count - LignesParTheme, "autre")}\r\n");
        }
    }

    private static string Nature(NaturePlantage n) => n switch
    {
        NaturePlantage.EcranBleu => "écran bleu", NaturePlantage.CoupureBrutale => "coupure brutale", NaturePlantage.NeRepondPlus => "ne répond plus", _ => "se ferme tout seul",
    };

    // --- Rien de personnel ---

    /// <summary>Des noms de compte que portent des milliers de PC : les cacher abîmerait le texte sans rien protéger.</summary>
    private static readonly string[] Communs = ["admin", "administrateur", "administrator", "user", "utilisateur", "users", "default", "public", "moi", "pc", "home", "maison", "windows", "microsoft", "invité", "guest", "réseau", "network", "ordinateur", "famille"];

    /// <summary>Ce qui désigne quelqu'un sur ce PC, avec ce qui le remplacera.</summary>
    public static IReadOnlyList<(string Nom, string Remplace)> Identite()
    {
        var noms = new List<(string, string)> { (Environment.UserName, "[nom]"), (Path.GetFileName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)), "[nom]"), (Environment.MachineName, "[PC]") };
        // Chacun à part : ce que Windows refuse de dire n'empêche pas de retirer le reste.
        void Ajouter(string remplace, Func<IEnumerable<string?>> lire)
        {
            try { noms.AddRange(lire().OfType<string>().Select(n => (n, remplace))); }
            catch (Exception e) when (ErreurWindows.Est(e)) { Suivi.NoterErreur("aide", e); }
        }
        static IEnumerable<string?> Valeur(string cle, string valeur)
        {
            using var k = Registry.LocalMachine.OpenSubKey(cle);
            return [k?.GetValue(valeur) as string];
        }
        Ajouter("[nom]", () => Valeur(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\LogonUI", "LastLoggedOnDisplayName"));
        Ajouter("[nom]", () => Valeur(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "RegisteredOwner"));
        Ajouter("[réseau]", Reseaux);
        return noms;
    }

    /// <summary>Tous les réseaux que ce PC a connus. Leur liste au registre est réservée aux administrateurs, pas celle-ci.</summary>
    private static List<string?> Reseaux()
    {
        dynamic gestionnaire = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"))!)!;
        var noms = new List<string?>();
        foreach (dynamic reseau in gestionnaire.GetNetworks(3))
            noms.Add((string)reseau.GetName());
        return noms;
    }

    /// <summary>Retire les noms donnés, et ce qui se reconnaît à sa forme : adresses, comptes, clés de licence, jetons d'une page.</summary>
    public static string Nettoyer(string texte, IReadOnlyList<(string Nom, string Remplace)> identite)
    {
        texte = Profil().Replace(texte, "$1[nom]");
        texte = Courriel().Replace(texte, "[adresse]");
        texte = Requete().Replace(texte, "$1");
        texte = Licence().Replace(texte, "[clé]");
        texte = Compte().Replace(texte, "[compte]");
        texte = Mac().Replace(texte, "[adresse]");
        texte = IpPrivee().Replace(texte, "[adresse]");
        // Le nom entier avant ses morceaux : « Jeanne Martin » avant « Jeanne ».
        foreach (var (nom, remplace) in identite.Concat(identite.Where(i => i.Remplace == "[nom]").SelectMany(i => i.Nom.Split(' ', '.', '_', '-').Select(m => (m, i.Remplace))))
            .Where(i => i.Item1.Trim().Length >= 3 && !Communs.Contains(i.Item1.Trim(), StringComparer.OrdinalIgnoreCase)).DistinctBy(i => i.Item1.ToUpperInvariant()).OrderByDescending(i => i.Item1.Length))
            texte = Regex.Replace(texte, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(nom.Trim())}(?![\p{{L}}\p{{N}}])", remplace, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        return texte;
    }

    [GeneratedRegex(@"([A-Z]:\\(?:Users|Utilisateurs)\\)(?!Public\b)[^\\\r\n""]+", RegexOptions.IgnoreCase)]
    private static partial Regex Profil();

    [GeneratedRegex(@"[\w.+-]+@[\w-]+(?:\.[\w-]+)+")]
    private static partial Regex Courriel();

    /// <summary>Ce qui suit « ? » dans une adresse porte parfois de quoi ouvrir un compte.</summary>
    [GeneratedRegex(@"(https?://[^\s?#]+)[?#]\S*", RegexOptions.IgnoreCase)]
    private static partial Regex Requete();

    [GeneratedRegex(@"\b[A-Z0-9]{5}(?:-[A-Z0-9]{5}){4}\b", RegexOptions.IgnoreCase)]
    private static partial Regex Licence();

    [GeneratedRegex(@"\bS-1-(?:5-21|12-1)(?:-\d+)+\b")]
    private static partial Regex Compte();

    [GeneratedRegex(@"\b[0-9A-F]{2}(?:[:-][0-9A-F]{2}){5}\b", RegexOptions.IgnoreCase)]
    private static partial Regex Mac();

    /// <summary>Celles du réseau de la maison. Une autre se confondrait avec un numéro de version.</summary>
    [GeneratedRegex(@"\b(?:192\.168|172\.(?:1[6-9]|2\d|3[01])|10\.\d{1,3}|169\.254)\.\d{1,3}\.\d{1,3}\b")]
    private static partial Regex IpPrivee();
}
