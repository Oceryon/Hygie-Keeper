using System.Management;
using System.Runtime.InteropServices;
using Hygie.Coeur.Demarrage;
using Hygie.Coeur.Entretien;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Registre;
using Hygie.Coeur.Securite;
using Hygie.Coeur.Surveillance;

namespace Hygie.Coeur.Systeme;

/// <summary><paramref name="Page"/> : titre de la page d'Hygie où agir.</summary>
public sealed record PointVerifie(string Sujet, string Detail, Niveau Niveau, string Page)
{
    /// <summary>Ce que fait le bouton, dit par lui : « Voir » partout ne dit pas ce qui attend derrière.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Geste => Detail.StartsWith(VerificationGenerale.NonVerifie, StringComparison.Ordinal) ? "Voir" : Page switch
    {
        "Nettoyage" or "Registre" => "Nettoyer",
        "Espace disque" => "Faire de la place",
        VerificationGenerale.PageLogiciels => "Choisir",
        VerificationGenerale.PageHygie => "Mettre à jour",
        "Sécurité › Protections" => "Corriger",
        _ => "Voir",
    };
}

public sealed record Verification(string Sujet, string Page, Func<CancellationToken, Task<IReadOnlyList<PointVerifie>>> Examiner);

/// <summary>
/// « Tout vérifier » : passe en revue les modules et dit quoi faire, sans rien faire. Pas de note ni de
/// total de « problèmes » : une entrée de registre orpheline n'est pas une panne, un disque défaillant si.
/// </summary>
public static class VerificationGenerale
{
    /// <summary>En dessous, nettoyer ne change rien de sensible.</summary>
    internal const long SeuilNettoyage = 500L * 1024 * 1024;

    /// <summary>Chaque installateur laisse une trace ou deux : en dessous, l'Accueil en parlerait tous les jours pour rien.</summary>
    internal const int SeuilRegistre = 50;

    public static IReadOnlyList<Verification> Toutes() =>
    [
        Simple("Santé des disques", "Supervision › En direct", _ => Disques(SanteDisques.Lire())),
        Simple("Place libre", "Espace disque", _ => Place(DisquesPleins.Chercher(Preferences.Lire().SeuilDisque), Preferences.Lire().SeuilDisque)),
        Simple("Matériel", "Optimisation", _ => Diagnostic.Examiner(DateTime.Now).Select(c => new PointVerifie(c.Sujet, c.Detail, c.Niveau, "Optimisation")).ToList()),
        new("Mises à jour", PageLogiciels, async jeton => [Logiciels((await MisesAJour.ListerProposeesAsync(jeton)).Count(p => !p.SeMetAJourSeul))]),
        Simple("Windows Update", PageWindowsUpdate, _ => [MisesAJourWindows(WindowsUpdate.Echecs(WindowsUpdate.Historique(), WindowsUpdate.VersionDuPc(Microsoft.Win32.Registry.LocalMachine)), WindowsUpdate.RedemarrageAttendu(Microsoft.Win32.Registry.LocalMachine))]),
        Simple("Nettoyage", "Nettoyage", jeton => [Nettoyage(CatalogueNettoyage.Toutes(), Privileges.EstAdministrateur(), jeton)]),
        Simple("Protections", "Sécurité › Protections", _ => [Protections(ProtectionsWindows.Examiner(DateTime.Now), Preferences.Lire())]),
        Simple("Failles connues", "Sécurité", _ => Failles(new BaseFailles(), Preferences.Lire())),
        Simple("Lancements", "Sécurité › À reconnaître", _ => ARecognaitre.Examiner() is var vu ? [Lancements(vu.Inconnus, Preferences.Lire(), vu.NonLus)] : []),
        Simple("Démarrage", "Démarrage", _ => [Orphelins(new GestionnaireDemarrage(SourcesDemarrage.Systeme()).Lister().Concat(TachesPlanifiees.Lister()), LanceursDisparus.Lister(avecDemarrage: false).Count)]),
        Simple("Sauvegarde", Hygie.Coeur.Sauvegarde.CopieSauvegarde.Page, _ => Preferences.Lire() is var p
            ? [.. Hygie.Coeur.Sauvegarde.CopieSauvegarde.Point(p.Sauvegarde, DateTime.Now), .. Hygie.Coeur.Sauvegarde.CopieSauvegarde.PointSecond(p.SecondeSauvegarde, DateTime.Now)] : []),
        Simple("Clé du disque", Hygie.Coeur.Sauvegarde.CleDeSecours.Page, _ => Entreprise.Gere ? [] : Hygie.Coeur.Sauvegarde.CleDeSecours.Points(Hygie.Coeur.Sauvegarde.CleDeSecours.Lire(), Preferences.Lire())),
        Simple("Réparation de Windows", Hygie.Coeur.Sauvegarde.Secours.Page, _ => Entreprise.Gere ? [] : Hygie.Coeur.Sauvegarde.Secours.Points(Hygie.Coeur.Sauvegarde.Secours.LireReparation())),
        Simple("Registre", "Registre", jeton => [EntreesRegistre(new NettoyageRegistre(SourcesRegistre.Systeme()).Analyser(jeton).Count(e => e.Famille.CocheeParDefaut))]),
    ];

    /// <summary>Lance tout en parallèle ; chaque résultat arrive dès qu'il est prêt, et l'échec de l'un n'arrête pas les autres.</summary>
    public static Task ExecuterAsync(IEnumerable<Verification> verifications, Action<IReadOnlyList<PointVerifie>> recu, CancellationToken jeton) =>
        Task.WhenAll(verifications.Select(async v =>
        {
            IReadOnlyList<PointVerifie> points;
            long depart = System.Diagnostics.Stopwatch.GetTimestamp();
            try { points = await Task.Run(() => v.Examiner(jeton), jeton); }
            catch (Exception e) when (ErreurWindows.Est(e) || e is ErreurMiseAJour or HttpRequestException or System.Xml.XmlException or System.Text.Json.JsonException
                or System.Security.Cryptography.CryptographicException or System.Diagnostics.Eventing.Reader.EventLogException)
            {
                points = [new PointVerifie(v.Sujet, $"{NonVerifie} : {e.Message.Trim()}", Niveau.Information, v.Page)];
            }
            Suivi.NoterDuree("vérification", $"{v.Sujet} : {string.Join(" ; ", points.Select(p => p.Detail))}", depart, 15);
            recu(points);
        }));

    private static Verification Simple(string sujet, string page, Func<CancellationToken, IReadOnlyList<PointVerifie>> examiner) =>
        new(sujet, page, jeton => Task.FromResult(examiner(jeton)));

    internal static IReadOnlyList<PointVerifie> Disques(IReadOnlyList<SanteDisque> disques)
    {
        var alertes = disques.Where(d => d.Alerte)
            .Select(d => new PointVerifie("Santé des disques", $"{d.Nom} : {d.Sante}. Sauvegarde tes fichiers maintenant, avant toute autre chose.", Niveau.Alerte, "Supervision › En direct")).ToList();
        return alertes.Count > 0 ? alertes
            : [new PointVerifie("Santé des disques", disques.Count == 0 ? "Windows ne donne pas l'état des disques." : $"{Mots.Nombre(disques.Count, "disque")} en bon état.",
                disques.Count == 0 ? Niveau.Information : Niveau.Bon, "Supervision › En direct")];
    }

    internal static IReadOnlyList<PointVerifie> Place(IReadOnlyList<DisquePlein> pleins, int seuil) => pleins.Count == 0
        ? [new PointVerifie("Place libre", $"Plus de {seuil} % libres sur chaque lecteur.", Niveau.Bon, "Espace disque")]
        : pleins.Select(d => new PointVerifie("Place libre", $"{d.Nom} : {FormatTaille.Texte(d.Libre)} libres sur {FormatTaille.Texte(d.Total)}.", Niveau.Alerte, "Espace disque")).ToList();

    /// <param name="correctifs">Combien de ces mises à jour ferment une faille connue.</param>
    public static PointVerifie Logiciels(int nombre, int correctifs = 0) => nombre == 0
        ? new("Mises à jour", "Logiciels à jour, d'après winget.", Niveau.Bon, PageLogiciels)
        : new("Mises à jour", $"{Mots.Nombre(nombre, "logiciel a une version plus récente", "logiciels ont une version plus récente")}{(correctifs == 0 ? "" : $", dont {Mots.Nombre(correctifs, "corrige", "corrigent")} une faille connue")}.", Niveau.Information, PageLogiciels);

    internal const string NonVerifie = "Non vérifié";

    public const string PageLogiciels = "Mises à jour", PageWindowsUpdate = "Mises à jour › Windows Update", PageHygie = "Mises à jour › Hygie Keeper";

    /// <summary>Une mise à jour de Windows qui échoue plusieurs fois de suite ne passera pas toute seule.</summary>
    internal static PointVerifie MisesAJourWindows(IReadOnlyList<EchecWindowsUpdate> echecs, bool redemarrage)
    {
        var attente = redemarrage ? " Windows attend aussi un redémarrage pour finir d'installer." : "";
        if (echecs.Count > 0)
            return new("Windows Update", $"{Mots.Nombre(echecs.Count, "mise à jour de Windows échoue", "mises à jour de Windows échouent")} : "
                + string.Join(", ", echecs.Take(3).Select(e => e.Kb ?? e.Titre)) + (echecs.Count > 3 ? "…" : ".")
                + (echecs.Any(e => e.ComposantsAbimes) ? " Des composants de Windows sont abîmés : « Réparer les fichiers de Windows »." : "") + attente,
                echecs.Any(e => e.Echecs >= 2) ? Niveau.Alerte : Niveau.Information, PageWindowsUpdate);
        return redemarrage
            ? new("Windows Update", "Windows attend un redémarrage pour finir d'installer ses mises à jour.", Niveau.Information, PageWindowsUpdate)
            : new("Windows Update", "Aucune mise à jour de Windows n'échoue.", Niveau.Bon, PageWindowsUpdate);
    }

    /// <summary>La version d'Hygie elle-même, cherchée quand on demande de tout vérifier.</summary>
    public static PointVerifie VersionHygie(string? nouvelle, string actuelle) => nouvelle is null
        ? new("Hygie Keeper", $"Version {actuelle}, la dernière.", Niveau.Bon, PageHygie)
        : new("Hygie Keeper", $"La version {nouvelle} est disponible (tu as la {actuelle}).", Niveau.Information, PageHygie);

    internal static PointVerifie Nettoyage(IEnumerable<ICategorieNettoyage> categories, bool estAdmin, CancellationToken jeton)
    {
        long octets = categories.Where(c => c.CocheeParDefaut && c.EstPresente && (estAdmin || !c.NecessiteAdmin)).Sum(c => c.Analyser(jeton).Taille);
        return octets < SeuilNettoyage
            ? new("Nettoyage", $"{FormatTaille.Texte(octets)} de fichiers temporaires : rien qui vaille un passage.", Niveau.Bon, "Nettoyage")
            : new("Nettoyage", $"{FormatTaille.Texte(octets)} récupérables.", Niveau.Information, "Nettoyage");
    }

    internal static PointVerifie Protections(IEnumerable<PointSecurite> points, Preferences preferences)
    {
        var manques = points.Where(p => p.Niveau == Niveau.Alerte && !EcartsSecurite.Contient(preferences, EcartsSecurite.Protection, p.Nom)).Select(p => p.Nom).ToList();
        return manques.Count == 0 ? new("Protections", "Antivirus, pare-feu et défenses de Windows en place.", Niveau.Bon, "Sécurité › Protections")
            : new("Protections", $"À revoir : {string.Join(", ", manques)}.", Niveau.Alerte, "Sécurité › Protections");
    }

    /// <summary>Muette tant que la base n'a pas été prise : c'est un choix, pas un manque.</summary>
    internal static IReadOnlyList<PointVerifie> Failles(BaseFailles source, Preferences preferences)
    {
        if (source.Etat() is null)
            return [];
        var touches = EcartsSecurite.Filtrer(ExamenFailles.Examiner(source).Touches, preferences);
        var exploites = touches.Where(t => t.Exploite).Select(t => t.Nom).ToList();
        return [exploites.Count > 0 ? new("Failles connues", $"Des attaquants utilisent une faille de : {string.Join(", ", exploites)}.", Niveau.Alerte, "Sécurité")
            : touches.Count > 0 ? new("Failles connues", $"{Mots.Nombre(touches.Count, "logiciel a au moins une faille connue", "logiciels ont au moins une faille connue")}. La page dit comment la corriger.", Niveau.Information, "Sécurité")
            : new("Failles connues", "Aucune dans les logiciels reconnus.", Niveau.Bon, "Sécurité")];
    }

    /// <summary>Seul ce qu'un logiciel honnête ne fait pas mérite l'Accueil ; le reste attend dans sa page.</summary>
    /// <param name="nonLus">Ce que Windows n'a pas laissé lire : « rien d'anormal » serait alors trop dire.</param>
    internal static PointVerifie Lancements(IEnumerable<Inconnu> inconnus, Preferences preferences, IReadOnlyCollection<string>? nonLus = null)
    {
        var alertes = inconnus.Where(i => i.Niveau == Niveau.Alerte && !EcartsSecurite.Contient(preferences, EcartsSecurite.Inconnu, i.Cle)).Select(i => i.Titre).ToList();
        return alertes.Count == 0 && nonLus is { Count: > 0 } ? new("Lancements", $"Rien d'anormal dans ce qui a pu être lu. {Lectures.Dire(nonLus)}", Niveau.Information, "Sécurité › À reconnaître")
            : alertes.Count == 0 ? new("Lancements", "Rien d'anormal dans ce qui se lance tout seul.", Niveau.Bon, "Sécurité › À reconnaître")
            : new("Lancements", $"{string.Join(" ; ", alertes.Take(3))}{(alertes.Count > 3 ? "…" : ".")}", Niveau.Alerte, "Sécurité › À reconnaître");
    }

    internal static PointVerifie Orphelins(IEnumerable<ElementDemarrage> elements, int lanceurs = 0)
    {
        int n = elements.Count(e => e.CibleIntrouvable) + lanceurs;
        return n == 0
            ? new("Démarrage", "Chaque programme que Windows doit lancer existe encore.", Niveau.Bon, "Démarrage")
            : new("Démarrage", $"{Mots.Nombre(n, "entrée, service ou tâche lance un programme disparu", "entrées, services ou tâches lancent un programme disparu")}.", Niveau.Information, "Démarrage");
    }

    internal static PointVerifie EntreesRegistre(int nombre) => nombre == 0
        ? new("Registre", "Aucune entrée orpheline.", Niveau.Bon, "Registre")
        : nombre < SeuilRegistre
        ? new("Registre", $"{Mots.Nombre(nombre, "entrée orpheline")} : rien qui vaille un passage.", Niveau.Bon, "Registre")
        : new("Registre", $"{Mots.Nombre(nombre, "entrée orpheline")}. Du rangement, sans effet sur la vitesse.", Niveau.Information, "Registre");
}
