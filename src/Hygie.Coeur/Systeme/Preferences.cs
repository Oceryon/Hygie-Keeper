using System.Text.Json;

namespace Hygie.Coeur.Systeme;

public enum ChoixTheme { Windows, Clair, Sombre }

/// <summary>Position et taille de la fenêtre, hors plein écran, en unités de WPF.</summary>
public sealed record PlaceFenetre(double Gauche, double Haut, double Largeur, double Hauteur, bool Agrandie);

/// <summary>
/// Réglages de l'application, dans preferences.json. Un fichier illisible rend les valeurs d'origine à
/// la lecture, mais n'est jamais écrasé par elles.
/// </summary>
public sealed class Preferences
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    /// <summary>Clair, sombre, ou comme Windows.</summary>
    public ChoixTheme Theme { get; set; }

    /// <summary>« fr », « en » ; vide, celle de Windows.</summary>
    public string Langue { get; set; } = "";

    /// <summary>Taille de l'affichage, en pour cent ; 0 suit la taille de texte de Windows.</summary>
    public int Taille { get; set; }

    /// <summary>Quatre gros boutons à la place du menu.</summary>
    public bool AffichageSimple { get; set; }

    /// <summary>Pages épinglées en haut du menu, telles que les liens les nomment : « Sauvegarde › Retrouver ».</summary>
    public List<string> Epinglees { get; set; } = [];

    /// <summary>Le jour où chaque onglet est apparu ; nul dès qu'il a été ouvert une fois.</summary>
    public Dictionary<string, DateTime?> OngletsVus { get; set; } = [];

    /// <summary>Onglets que l'utilisateur a rangés lui-même sous « Plus ».</summary>
    public List<string> OngletsRanges { get; set; } = [];

    /// <summary>Ne rien ranger sous « Plus ».</summary>
    public bool TousLesOnglets { get; set; }

    /// <summary>Place de la fenêtre à la dernière fermeture ; nulle, elle s'ouvre au milieu de l'écran.</summary>
    public PlaceFenetre? Fenetre { get; set; }

    /// <summary>Icône dans la zone de notification, tant que l'application tourne.</summary>
    public bool IconeZone { get; set; } = true;

    /// <summary>La croix de la fenêtre la range dans la zone au lieu de quitter.</summary>
    public bool CroixRange { get; set; }

    public bool AlerteDisque { get; set; } = true;

    /// <summary>Part libre, en pourcentage, sous laquelle un lecteur est signalé.</summary>
    public int SeuilDisque { get; set; } = 10;

    /// <summary>Identifiants winget mis à jour par le passage planifié, sans intervention.</summary>
    public List<string> PaquetsPlanifies { get; set; } = [];

    /// <summary>Le passage planifié met à jour tout ce que la page propose, sauf <see cref="PaquetsLaisses"/>.</summary>
    public bool SuivreTout { get; set; }

    /// <summary>Identifiants winget que le passage planifié laisse de côté quand il suit tout.</summary>
    public List<string> PaquetsLaisses { get; set; } = [];

    /// <summary>Le passage planifié attend que personne ne se serve du PC, quatre heures au plus.</summary>
    public bool AttendreCalme { get; set; }

    /// <summary>Dernier échec du passage planifié, par identifiant : une version refusée ne se retente pas chaque jour.</summary>
    public Dictionary<string, Hygie.Coeur.Programmes.EchecMiseAJour> EchecsPlanifies { get; set; } = [];

    /// <summary>Le passage planifié ne touche pas à un logiciel ouvert.</summary>
    public bool LaisserOuverts { get; set; }

    /// <summary>Identifiants winget que la page Mises à jour ne propose plus.</summary>
    public List<string> MisesAJourEcartees { get; set; } = [];

    /// <summary>Dernière version posée par Hygie des logiciels qui ne déclarent pas la leur, par identifiant winget.</summary>
    public Dictionary<string, string> VersionsPosees { get; set; } = [];

    /// <summary>Programmes que la session de jeu ferme, puis rouvre : chemins complets des exécutables.</summary>
    public List<string> ProgrammesSession { get; set; } = [];

    /// <summary>Empreintes des certificats EFS dont la sauvegarde a été écrite et relue.</summary>
    public List<string> CertificatsExportes { get; set; } = [];

    /// <summary>Suggestions et éléments écartés, avec la date jusqu'à laquelle se taire ; nulle, c'est pour toujours.</summary>
    public Dictionary<string, DateTime?> SuggestionsEcartees { get; set; } = [];

    /// <summary>Conseils déjà compris, qui ne reviennent pas.</summary>
    public List<string> ConseilsCompris { get; set; } = [];

    /// <summary>Cases du Nettoyage qui s'écartent de celles d'origine, par identifiant de catégorie.</summary>
    public Dictionary<string, bool> CasesNettoyage { get; set; } = [];

    /// <summary>Demander chaque jour à GitHub si une nouvelle Hygie est publiée.</summary>
    public bool ChercherVersions { get; set; } = true;

    /// <summary>Installer sans clic les nouvelles Hygie, quand sa fenêtre est rangée et que rien ne travaille.</summary>
    public bool InstallerVersions { get; set; } = true;

    /// <summary>Version qu'Hygie a commencé à installer seule. Un échec ne se retente pas : il recommencerait à chaque ouverture.</summary>
    public string? VersionTentee { get; set; }

    public DateTime? DerniereRechercheVersion { get; set; }

    /// <summary>Demander quatre fois par jour à winget quels logiciels ont une version plus récente.</summary>
    public bool ChercherLogiciels { get; set; } = true;

    /// <summary>Dernière version d'Hygie annoncée par une notification : une seule suffit.</summary>
    public string? VersionAnnoncee { get; set; }

    /// <summary>Rafraîchir chaque jour la base de failles, une fois qu'elle a été prise.</summary>
    public bool ChercherFailles { get; set; } = true;

    /// <summary>Ce que la page Sécurité ne montre plus, et depuis quand : une faille publiée après y revient.</summary>
    public Dictionary<string, DateTime> SecuriteEcartee { get; set; } = [];

    /// <summary>Suivi détaillé de l'application, gardé trente jours sur ce PC.</summary>
    public bool SuiviDetaille { get; set; } = true;

    /// <summary>Les veilleurs tournent tant que l'application tourne.</summary>
    public bool SupervisionActive { get; set; } = true;

    public bool NotificationsSupervision { get; set; } = true;

    /// <summary>Durée de conservation du journal de supervision, en jours.</summary>
    public int JoursSupervision { get; set; } = 90;

    /// <summary>Veilleurs dont le réglage s'écarte de celui d'origine, par identifiant.</summary>
    public Dictionary<string, Supervision.ReglageVeilleur> Veilleurs { get; set; } = [];

    /// <summary>Dossiers dont l'utilisateur veut voir tout ce qui bouge.</summary>
    public List<string> DossiersSurveilles { get; set; } = [];

    /// <summary>Dernier moment où les événements ont été regardés : les suivants sont nouveaux.</summary>
    public DateTime? EvenementsVus { get; set; }

    /// <summary>Dire, dans les premiers jours du mois, que le rapport du mois passé est prêt.</summary>
    public bool AnnoncerRapport { get; set; } = true;

    /// <summary>Premier jour du dernier mois annoncé.</summary>
    public DateTime? RapportAnnonce { get; set; }

    /// <summary>Nulle tant que la page Sauvegarde n'a rien choisi.</summary>
    public Sauvegarde.ReglageSauvegarde? Sauvegarde { get; set; }

    /// <summary>Le second endroit où vont les mêmes dossiers ; nul si un seul suffit.</summary>
    public Sauvegarde.ReglageSauvegarde? SecondeSauvegarde { get; set; }

    /// <summary>Nul tant que ce PC ne dépose pas de résumé pour les autres PC de la maison.</summary>
    public Sauvegarde.ReglageFamille? Famille { get; set; }

    /// <summary>Clés de récupération mises à l'abri, par volume : leur identifiant et la date, jamais la clé.</summary>
    public Dictionary<string, Sauvegarde.CleNotee> ClesDeSecours { get; set; } = [];

    /// <summary>De quand date la clé USB de secours vue par Hygie ; nul si elle n'en a vu aucune.</summary>
    public DateTime? CleDeDemarrage { get; set; }

    /// <summary>Où vont les photos du téléphone ; vide, le dossier d'origine sous Images.</summary>
    public string DossierTelephone { get; set; } = "";

    /// <summary>Garanties dont Hygie a déjà annoncé la fin prochaine.</summary>
    public List<string> GarantiesRappelees { get; set; } = [];

    /// <summary>La version de Windows dont Hygie a déjà annoncé l'arrivée.</summary>
    public string WindowsAnnonce { get; set; } = "";

    /// <summary>« Céder ce PC » : les étapes que l'utilisateur dit faites.</summary>
    public List<string> CessionFaite { get; set; } = [];

    /// <summary>Ce qui s'est passé, d'après l'utilisateur, sur la page « Une arnaque ? » ; et les gestes qu'il y a cochés.</summary>
    public Hygie.Coeur.Securite.CasArnaque ArnaqueCas { get; set; }

    public List<string> ArnaqueFaite { get; set; } = [];

    /// <summary>Les sauvegardes réglées, la première d'abord.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IEnumerable<Sauvegarde.ReglageSauvegarde> Sauvegardes => new[] { Sauvegarde, SecondeSauvegarde }.OfType<Sauvegarde.ReglageSauvegarde>();

    internal static System.Text.Json.Nodes.JsonObject EnJson(Preferences p) => JsonSerializer.SerializeToNode(p, Options)!.AsObject();

    internal static Preferences DepuisJson(System.Text.Json.Nodes.JsonObject json) => Propres(json.Deserialize<Preferences>(Options));

    private static readonly System.Reflection.PropertyInfo[] Listes = [.. typeof(Preferences).GetProperties()
        .Where(p => p.CanWrite && p.PropertyType.IsAssignableTo(typeof(System.Collections.ICollection)))];

    /// <summary>Un « null » écrit à la place d'une liste, ou dedans, empêcherait toutes les pages de s'ouvrir.</summary>
    private static Preferences Propres(Preferences? lues)
    {
        if (lues is null)
            return new();
        foreach (var liste in Listes)
            if (liste.GetValue(lues) is null)
                liste.SetValue(lues, Activator.CreateInstance(liste.PropertyType));
            else if (liste.GetValue(lues) is List<string> textes)
                textes.RemoveAll(t => t is null);
        foreach (var s in lues.Sauvegardes)
            (s.Dossiers, s.Volume, s.Reussies) = ([.. (s.Dossiers ?? []).Where(d => d is not null)], s.Volume ?? "", s.Reussies ?? []);
        foreach (var (volume, cle) in lues.ClesDeSecours.ToList())
            if (cle?.Identifiant is null)
                lues.ClesDeSecours.Remove(volume);
        if (lues.Famille is { } f)
            (f.Dossier, f.Nom) = (f.Dossier ?? "", f.Nom ?? "");
        return lues;
    }

    public static string Fichier { get; set; } = Path.Combine(Produit.Donnees, "preferences.json");

    // Une seule lecture ou écriture à la fois : la fenêtre, la supervision et un passage planifié (autre
    // processus) règlent chacun leur part, et le dernier écrit ne doit pas effacer ce que l'autre vient d'écrire.
    private static readonly Lock Verrou = new();
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(3);

    public static Preferences Lire()
    {
        lock (Verrou)
        {
            try { return Insister(Charger); }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
            {
                return new();
            }
        }
    }

    private static Preferences Charger()
    {
        if (!File.Exists(Fichier))
            return new();
        // Partage complet : être lu n'empêche pas une autre Hygie de remplacer le fichier.
        using var flux = new FileStream(Fichier, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Propres(JsonSerializer.Deserialize<Preferences>(flux, Options));
    }

    /// <summary>Recommence tant que le fichier est pris par un autre, le temps qu'il le rende.</summary>
    private static T Insister<T>(Func<T> geste)
    {
        long depart = System.Diagnostics.Stopwatch.GetTimestamp();
        while (true)
        {
            try { return geste(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException
                && e is not (FileNotFoundException or DirectoryNotFoundException) && System.Diagnostics.Stopwatch.GetElapsedTime(depart) < Patience)
            {
                Thread.Sleep(40);
            }
        }
    }

    /// <summary>
    /// Relit, modifie, réécrit : deux pages qui règlent chacune leur option ne s'écrasent pas. Un fichier
    /// occupé lève l'erreur au lieu de tout remettre à zéro ; un fichier abîmé est mis de côté.
    /// </summary>
    public static Preferences Modifier(Action<Preferences> changement)
    {
        lock (Verrou)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Fichier)!);
            using var autres = Insister(() => new FileStream(Fichier + ".verrou", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose));
            Preferences p;
            try { p = Insister(Charger); }
            catch (JsonException)
            {
                File.Move(Fichier, Fichier + ".abime", overwrite: true);
                p = new();
            }
            var avant = Suivi.Actif ? JsonSerializer.SerializeToNode(p, Options)!.AsObject() : null;
            changement(p);
            var temporaire = Fichier + ".tmp";
            Insister(() =>
            {
                DossierDonnees.Ecrire(temporaire, JsonSerializer.Serialize(p, Options));
                File.Move(temporaire, Fichier, overwrite: true);
                return true;
            });
            if (avant is not null)
                foreach (var (nom, valeur) in JsonSerializer.SerializeToNode(p, Options)!.AsObject())
                    // Une centaine d'onglets à chaque fois, et rien à y apprendre.
                    if (nom != nameof(OngletsVus) && valeur?.ToJsonString() != avant[nom]?.ToJsonString())
                        Suivi.Noter("réglage", $"{nom} : {avant[nom]?.ToJsonString()} -> {valeur?.ToJsonString()}");
            return p;
        }
    }
}
