using System.Text.Json;

namespace Hygie.Coeur.Systeme;

/// <summary>
/// Réglages de l'application, dans preferences.json. Un fichier illisible rend les valeurs d'origine à
/// la lecture, mais n'est jamais écrasé par elles.
/// </summary>
public sealed class Preferences
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>Icône dans la zone de notification, tant que l'application tourne.</summary>
    public bool IconeZone { get; set; } = true;

    /// <summary>La croix de la fenêtre la range dans la zone au lieu de quitter.</summary>
    public bool CroixRange { get; set; }

    public bool AlerteDisque { get; set; } = true;

    /// <summary>Part libre, en pourcentage, sous laquelle un lecteur est signalé.</summary>
    public int SeuilDisque { get; set; } = 10;

    /// <summary>Identifiants winget mis à jour chaque semaine sans intervention.</summary>
    public List<string> PaquetsPlanifies { get; set; } = [];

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

    public static string Fichier { get; set; } = Path.Combine(Produit.Donnees, "preferences.json");

    public static Preferences Lire()
    {
        try { return Charger(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return new();
        }
    }

    private static Preferences Charger() =>
        File.Exists(Fichier) ? JsonSerializer.Deserialize<Preferences>(File.ReadAllText(Fichier)) ?? new() : new();

    /// <summary>
    /// Relit, modifie, réécrit : deux pages qui règlent chacune leur option ne s'écrasent pas. Un fichier
    /// occupé lève l'erreur au lieu de tout remettre à zéro ; un fichier abîmé est mis de côté.
    /// </summary>
    public static Preferences Modifier(Action<Preferences> changement)
    {
        Preferences p;
        try { p = Charger(); }
        catch (JsonException)
        {
            File.Move(Fichier, Fichier + ".abime", overwrite: true);
            p = new();
        }
        var avant = Suivi.Actif ? JsonSerializer.SerializeToNode(p)!.AsObject() : null;
        changement(p);
        Directory.CreateDirectory(Path.GetDirectoryName(Fichier)!);
        var temporaire = Fichier + ".tmp";
        File.WriteAllText(temporaire, JsonSerializer.Serialize(p, Options));
        File.Move(temporaire, Fichier, overwrite: true);
        if (avant is not null)
            foreach (var (nom, valeur) in JsonSerializer.SerializeToNode(p)!.AsObject())
                if (valeur?.ToJsonString() != avant[nom]?.ToJsonString())
                    Suivi.Noter("réglage", $"{nom} : {avant[nom]?.ToJsonString()} -> {valeur?.ToJsonString()}");
        return p;
    }
}
