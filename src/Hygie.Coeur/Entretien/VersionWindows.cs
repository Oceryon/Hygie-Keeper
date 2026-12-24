using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Pilotes;
using Hygie.Coeur.Registre;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Securite;
using Hygie.Coeur.Supervision;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.Coeur.Entretien;

/// <param name="Nom">« 25H2 ».</param>
/// <param name="Fin">Jusqu'à quand Microsoft la corrige ; nul si Hygie ne le sait pas pour cette édition.</param>
public sealed record WindowsEnPlace(string Produit, string Nom, string Construction, DateTime? Fin)
{
    public string Complet => $"{Produit} {Nom}".TrimEnd();
}

/// <param name="Obstacles">Ce que Windows dit manquer à ce PC, ou le défaut connu de Microsoft qui la retient.</param>
public sealed record WindowsPropose(string Nom, IReadOnlyList<string> Obstacles, bool Retenue);

/// <summary>Windows et ce que l'on y a réglé, tels qu'ils étaient avant un changement de version.</summary>
/// <param name="Reglages">Identifiants des réglages en place.</param>
/// <param name="Protections">Noms des protections en ordre.</param>
/// <param name="EnPanne">Matériel qui ne marchait déjà pas.</param>
public sealed record EtatWindows(string Version, EtatPc Pc, List<string> Reglages, List<string> Protections, List<string> EnPanne);

public enum GenreEcart { Materiel, Protection, Reglage, Retire, Defaut, Ajoute }

/// <param name="Reglage">Identifiant du réglage à remettre ; vide sans.</param>
public sealed record EcartWindows(GenreEcart Genre, string Nom, string Detail, string Reglage = "");

public sealed record EtatVersion(WindowsEnPlace EnPlace, WindowsPropose? Propose, long Libre, DateTime? Copie, bool CopieIncomplete, bool? Chiffre, bool CleNotee, bool Gere, IReadOnlyList<string> EnPanne)
{
    /// <summary>Dernier jour où Windows sait revenir en arrière ; nul s'il ne le peut pas ou plus.</summary>
    public DateTime? Retour { get; init; }

    /// <summary>La version d'avant ; vide si rien n'a changé depuis qu'Hygie regarde.</summary>
    public string Precedente { get; init; } = "";
    public DateTime? NoteLe { get; init; }
    public IReadOnlyList<EcartWindows> Ecarts { get; init; } = [];
}

/// <summary>
/// Passer à la version suivante de Windows : avant, ce qui la ferait échouer ou coûterait cher ; après, ce qu'elle a remis,
/// retiré ou cassé, et jusqu'à quand on peut revenir. C'est Windows Update qui l'installe : Hygie prépare et compare.
/// </summary>
public static partial class VersionWindows
{
    public const string Page = "Mises à jour › Version de Windows";

    private const string Version = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", Installation = @"SYSTEM\Setup";

    /// <summary>De quoi télécharger, dépaqueter et garder l'ancienne version à côté.</summary>
    internal const long PlaceVoulue = 25L << 30;

    /// <summary>Le délai de Windows depuis 2016, quand personne ne l'a changé.</summary>
    private const int JoursDeRetour = 10;

    public static string Fichier { get; set; } = Path.Combine(Produit.Donnees, "avant-windows.json");

    /// <summary>Un état plus vieux raconterait surtout ce que l'on a fait soi-même.</summary>
    private static readonly TimeSpan Fraicheur = TimeSpan.FromDays(7), Oubli = TimeSpan.FromDays(60);

    // --- Où en est ce PC ---

    public static WindowsEnPlace EnPlace()
    {
        using var cle = Registry.LocalMachine.OpenSubKey(Version);
        return EnPlace(cle?.GetValue("DisplayVersion") as string ?? "", cle?.GetValue("CurrentBuild") as string ?? "", cle?.GetValue("UBR") is int r ? r : 0, cle?.GetValue("EditionID") as string ?? "");
    }

    internal static WindowsEnPlace EnPlace(string nom, string construction, int revision, string edition)
    {
        // Le registre de Windows 11 se dit encore « Windows 10 ».
        var produit = int.TryParse(construction, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n >= 22000 ? "Windows 11" : "Windows 10";
        bool longue = edition.Contains("Enterprise", StringComparison.OrdinalIgnoreCase) || edition.Contains("Education", StringComparison.OrdinalIgnoreCase) || edition.Contains("Server", StringComparison.OrdinalIgnoreCase);
        return new(produit, nom, $"{construction}.{revision}", longue ? null : FinsDeSuivi.Fin($"{produit} {nom}"));
    }

    /// <summary>Windows range, version par version, s'il juge ce PC prêt et ce qui l'en empêche.</summary>
    private static WindowsPropose? Propose(string enPlace)
    {
        using var cle = Registry.LocalMachine.OpenSubKey(Version + @"\AppCompatFlags\TargetVersionUpgradeExperienceIndicators");
        return Propose(enPlace, (cle?.GetSubKeyNames() ?? []).Select(n =>
        {
            using var v = cle!.OpenSubKey(n);
            return (n, Valeurs(v?.GetValue("RedReason")), Valeurs(v?.GetValue("GatedBlockId")));
        }).ToList());
    }

    private static IReadOnlyList<string> Valeurs(object? lue) => (lue as string[] ?? (lue as string)?.Split(',', ';') ?? []).Select(v => v.Trim('{', '}', ' ')).Where(v => v.Length > 0 && !v.Equals("None", StringComparison.OrdinalIgnoreCase)).Distinct().ToList();

    internal static WindowsPropose? Propose(string enPlace, IEnumerable<(string Cle, IReadOnlyList<string> Manques, IReadOnlyList<string> Retenues)> cibles)
    {
        var (cle, manques, retenues) = cibles.Where(c => NomVersion().IsMatch(c.Cle) && string.CompareOrdinal(c.Cle[^4..], enPlace) > 0).OrderBy(c => c.Cle[^4..], StringComparer.Ordinal).LastOrDefault();
        return enPlace.Length != 4 || cle is null ? null : new(cle[^4..], [.. manques.Select(Manque), .. retenues.Select(r => $"défaut connu n° {r}")], retenues.Count > 0);
    }

    [GeneratedRegex(@"\d\dH\d$")]
    private static partial Regex NomVersion();

    private static string Manque(string raison) => raison switch
    {
        _ when raison.StartsWith("Tpm", StringComparison.OrdinalIgnoreCase) => "la puce de sécurité (TPM)",
        _ when raison.StartsWith("Cpu", StringComparison.OrdinalIgnoreCase) => "le processeur",
        _ when raison.StartsWith("UefiSecureBoot", StringComparison.OrdinalIgnoreCase) || raison.StartsWith("SecureBoot", StringComparison.OrdinalIgnoreCase) => "le démarrage sécurisé",
        _ when raison.StartsWith("Memory", StringComparison.OrdinalIgnoreCase) => "la mémoire",
        _ when raison.StartsWith("SystemDrive", StringComparison.OrdinalIgnoreCase) => "la taille du disque",
        _ => raison,
    };

    /// <summary>Windows ne revient en arrière que tant que l'ancienne version est là, et que le délai court.</summary>
    private static DateTime? Retour(DateTime maintenant)
    {
        var racine = Path.GetPathRoot(Environment.SystemDirectory)!;
        using var version = Registry.LocalMachine.OpenSubKey(Version);
        using var installation = Registry.LocalMachine.OpenSubKey(Installation);
        return Retour(Directory.Exists(Path.Combine(racine, @"Windows.old\Windows")), version?.GetValue("InstallDate") is int s ? DateTimeOffset.FromUnixTimeSeconds((uint)s).LocalDateTime : null, installation?.GetValue("UninstallWindow") as int?, maintenant);
    }

    internal static DateTime? Retour(bool ancienneLa, DateTime? installee, int? jours, DateTime maintenant) =>
        ancienneLa && installee is { } le && le.AddDays(jours is >= 2 and <= 60 ? jours.Value : JoursDeRetour) is var limite && limite > maintenant ? limite : null;

    public static EtatVersion Lire(DateTime maintenant, CancellationToken jeton)
    {
        var lectures = new Lectures("version de Windows");
        var enPlace = EnPlace();
        var racine = Path.GetPathRoot(Environment.SystemDirectory)!;
        var p = Preferences.Lire();
        var derniere = p.Sauvegardes.Where(r => r.Derniere is not null).MaxBy(r => r.Derniere);
        var volume = Volumes.Identifiant(racine);
        var etat = new EtatVersion(enPlace, lectures.Essayer("la version proposée", () => Propose(enPlace.Nom), null), Volumes.Libre(racine) ?? 0, derniere?.Derniere, derniere?.Incomplete == true,
            lectures.Essayer("le chiffrement", () => Volumes.EstChiffre(racine), null), volume is not null && p.ClesDeSecours.ContainsKey(volume), Entreprise.Gere,
            lectures.Essayer("le matériel", () => PilotesMateriel.EnPanne().Select(x => x.Nom).ToList(), []))
        { Retour = lectures.Essayer("le retour en arrière", () => Retour(maintenant), null) };
        jeton.ThrowIfCancellationRequested();
        return Relire() is { } avant && avant.Version != enPlace.Nom ? etat with { Precedente = avant.Version, NoteLe = avant.Pc.Date, Ecarts = Comparer(avant, Observer(maintenant), NomDuReglage) } : etat;
    }

    // --- Avant ---

    public static IReadOnlyList<EtapeCession> Avant(EtatVersion e, DateTime maintenant)
    {
        const string Sauvegarder = "Sauvegarde › Copier";
        var etapes = new List<EtapeCession>();
        if (e.Propose is { Obstacles.Count: > 0 } o)
            etapes.Add(new("obstacle", o.Retenue ? "Microsoft la retient pour ce PC" : "Ce PC ne remplit pas les conditions", o.Retenue
                ? $"Un pilote ou un logiciel d'ici s'entend mal avec elle ({string.Join(", ", o.Obstacles)}). Elle viendra d'elle-même une fois le défaut corrigé : n'essaie pas de la forcer."
                : $"Windows note ce qui manque : {string.Join(", ", o.Obstacles)}. Ne force pas l'installation : Microsoft peut cesser de corriger un PC passé outre.", Niveau.Alerte));
        etapes.Add(e.Libre >= PlaceVoulue
            ? new("place", "De la place", $"{FormatTaille.Texte(e.Libre)} libres sur le disque de Windows : c'est assez.", Niveau.Bon)
            : new("place", "De la place", $"{FormatTaille.Texte(e.Libre)} libres sur le disque de Windows. Vise {FormatTaille.Texte(PlaceVoulue)} : l'ancienne version reste à côté de la nouvelle quelques jours.", Niveau.Alerte, "Nettoyage › Fichiers", "Faire de la place"));
        // Copier les documents d'une entreprise chez soi n'est pas un conseil à donner.
        if (!e.Gere)
            etapes.Add(e.Copie is not { } d ? new("copie", "Une copie de tes fichiers", "Hygie n'en a fait aucune. Windows garde tes fichiers en changeant de version, mais une panne au milieu ne prévient pas.", Niveau.Alerte, Sauvegarder, "Sauvegarder")
                : e.CopieIncomplete || maintenant - d > TimeSpan.FromDays(3) ? new("copie", "Une copie de tes fichiers", $"La dernière est du {d:dd/MM/yyyy}{(e.CopieIncomplete ? ", et elle n'est pas complète" : "")}. Refais-en une juste avant.", Niveau.Alerte, Sauvegarder, "Sauvegarder")
                : new("copie", "Une copie de tes fichiers", $"Faite le {d:dd/MM/yyyy à HH:mm}.", Niveau.Bon));
        if (e.Chiffre == true)
            etapes.Add(e.Gere ? new("cle", "La clé du disque", "Le disque est chiffré. Ton entreprise garde sa clé : demande-lui si elle l'a bien avant de commencer.", Niveau.Information)
                : e.CleNotee ? new("cle", "La clé du disque", "Le disque est chiffré, et tu as mis sa clé à l'abri.", Niveau.Bon)
                : new("cle", "La clé du disque", "Le disque est chiffré. Windows peut réclamer sa clé au redémarrage : mets-la à l'abri ailleurs que sur ce PC.", Niveau.Alerte, CleDeSecours.Page, "Voir la clé"));
        etapes.Add(e.EnPanne.Count == 0 ? new("pilotes", "Le matériel", "Tout ce que Windows connaît ici a un pilote qui marche.", Niveau.Bon)
            : new("pilotes", "Le matériel", $"Ne marche déjà pas : {string.Join(", ", e.EnPanne.Take(5))}. Règle-le d'abord : une nouvelle version n'arrange pas un mauvais pilote.", Niveau.Alerte, "Mises à jour › Pilotes", "Voir les pilotes"));
        etapes.Add(new("brancher", "Juste avant de lancer", "Branche le PC au secteur, débranche les clés et disques USB, ferme tes documents. Compte de vingt minutes à deux heures, pendant lesquelles il redémarre plusieurs fois : ne le coupe pas, même s'il semble figé."));
        return etapes;
    }

    // --- Noter, puis comparer ---

    private static string? NomDuReglage(string id) => CatalogueReglages.Tous.FirstOrDefault(r => r.Id == id)?.Nom;

    private static EtatWindows Observer(DateTime maintenant)
    {
        var lectures = new Lectures("version de Windows");
        var gestionnaire = new GestionnaireReglages(SourcesRegistre.Systeme());
        return new(EnPlace().Nom, AvantApres.Observer(maintenant, automatique: true).Etat,
            CatalogueReglages.Tous.Where(r => lectures.Essayer(r.Nom, () => gestionnaire.EstApplique(r), false)).Select(r => r.Id).ToList(),
            lectures.Essayer("les protections", () => ProtectionsWindows.Examiner(maintenant).Where(x => x.Niveau == Niveau.Bon).Select(x => x.Nom).ToList(), []),
            lectures.Essayer("le matériel", () => PilotesMateriel.EnPanne().Select(x => x.Nom).ToList(), []));
    }

    /// <summary>
    /// Ce que l'on aimerait savoir au lendemain d'une nouvelle version. Les centaines de services et de tâches que Windows
    /// s'ajoute à lui-même n'y sont pas : ils noieraient le reste.
    /// </summary>
    internal static IReadOnlyList<EcartWindows> Comparer(EtatWindows avant, EtatWindows apres, Func<string, string?> nommer)
    {
        var liste = new List<EcartWindows>();
        liste.AddRange(apres.EnPanne.Except(avant.EnPanne).Select(m => new EcartWindows(GenreEcart.Materiel, m, "Il marchait avant. Cherche son pilote chez le fabricant.")));
        // Une protection que l'on n'a pas pu lire aujourd'hui n'est pas une protection coupée.
        if (apres.Protections.Count > 0)
            liste.AddRange(avant.Protections.Except(apres.Protections).Select(p => new EcartWindows(GenreEcart.Protection, p, "En ordre avant, à revoir maintenant.")));
        liste.AddRange(avant.Reglages.Except(apres.Reglages).Select(id => (id, Nom: nommer(id))).Where(r => r.Nom is not null).Select(r => new EcartWindows(GenreEcart.Reglage, r.Nom!, "En place avant, plus maintenant.", r.id)));
        foreach (var a in AvantApres.Comparer(avant.Pc, apres.Pc))
            if ((a.Genre, a.Nature) switch
            {
                (GenreAjout.Programme or GenreAjout.Demarrage, NatureChangement.Disparu) => GenreEcart.Retire,
                (GenreAjout.Programme or GenreAjout.Demarrage, NatureChangement.Apparu) => GenreEcart.Ajoute,
                (GenreAjout.Association, _) => GenreEcart.Defaut,
                _ => (GenreEcart?)null,
            } is { } genre)
                liste.Add(new(genre, a.Titre, genre == GenreEcart.Defaut ? a.Detail : ""));
        return liste.OrderBy(e => e.Genre).ToList();
    }

    public static void Noter(DateTime maintenant)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Fichier)!);
        DossierDonnees.Ecrire(Fichier + ".tmp", JsonSerializer.Serialize(Observer(maintenant)));
        File.Move(Fichier + ".tmp", Fichier, overwrite: true);
    }

    internal static EtatWindows? Relire()
    {
        try
        {
            return File.Exists(Fichier) && JsonSerializer.Deserialize<EtatWindows>(File.ReadAllText(Fichier)) is { Version: not null, Pc.Parties: not null, Reglages: not null, Protections: not null, EnPanne: not null } lu
                && lu.Pc.Parties.Values.All(p => p is not null && p.Values.All(v => v is not null)) ? lu : null;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or NotSupportedException) { return null; }
    }

    internal enum Suite { Rien, Noter, Annoncer }

    /// <param name="note">Quand et sous quelle version l'état gardé a été pris.</param>
    internal static Suite Decider((string Version, DateTime Date)? note, string enPlace, string annoncee, DateTime maintenant) => note switch
    {
        _ when enPlace.Length == 0 => Suite.Rien,
        null => Suite.Noter,
        { } n when n.Date > maintenant => Suite.Noter,
        { } n when n.Version == enPlace => maintenant - n.Date > Fraicheur ? Suite.Noter : Suite.Rien,
        { } n when maintenant - n.Date > Oubli => Suite.Noter,
        _ => annoncee == enPlace ? Suite.Rien : Suite.Annoncer,
    };

    /// <summary>
    /// Note l'état du PC chaque semaine, pour avoir de quoi comparer le jour où Windows change sans prévenir. Rend la version
    /// d'avant quand ce jour est arrivé, une seule fois.
    /// </summary>
    public static (string Avant, string Apres, DateTime? Retour)? Suivre(DateTime maintenant)
    {
        var (note, enPlace) = (Relire(), EnPlace().Nom);
        switch (Decider(note is null ? null : (note.Version, note.Pc.Date), enPlace, Preferences.Lire().WindowsAnnonce, maintenant))
        {
            case Suite.Noter:
                Noter(maintenant);
                return null;
            case Suite.Annoncer:
                Preferences.Modifier(p => p.WindowsAnnonce = enPlace);
                Suivi.Noter("version de Windows", $"{note!.Version} -> {enPlace}");
                return (note.Version, enPlace, Retour(maintenant));
            default:
                return null;
        }
    }
}
