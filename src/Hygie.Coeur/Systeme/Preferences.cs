using System.Text.Json;

namespace Hygie.Coeur.Systeme;

/// <summary>Réglages de l'application, dans preferences.json. Un fichier illisible rend les valeurs d'origine.</summary>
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

    /// <summary>Programmes que la session de jeu ferme, puis rouvre : chemins complets des exécutables.</summary>
    public List<string> ProgrammesSession { get; set; } = [];

    /// <summary>Empreintes des certificats EFS dont la sauvegarde a été écrite et relue.</summary>
    public List<string> CertificatsExportes { get; set; } = [];

    public static string Fichier { get; set; } = Path.Combine(Produit.Donnees, "preferences.json");

    public static Preferences Lire()
    {
        try
        {
            return File.Exists(Fichier) ? JsonSerializer.Deserialize<Preferences>(File.ReadAllText(Fichier)) ?? new() : new();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return new();
        }
    }

    /// <summary>Relit, modifie, réécrit : deux pages qui règlent chacune leur option ne s'écrasent pas.</summary>
    public static Preferences Modifier(Action<Preferences> changement)
    {
        var p = Lire();
        changement(p);
        Directory.CreateDirectory(Path.GetDirectoryName(Fichier)!);
        var temporaire = Fichier + ".tmp";
        File.WriteAllText(temporaire, JsonSerializer.Serialize(p, Options));
        File.Move(temporaire, Fichier, overwrite: true);
        return p;
    }
}
