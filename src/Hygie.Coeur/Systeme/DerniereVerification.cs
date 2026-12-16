using System.Text.Json;

namespace Hygie.Coeur.Systeme;

/// <summary>Le dernier « Tout vérifier », gardé pour que l'Accueil ne soit pas muet à chaque ouverture.</summary>
public sealed record DerniereVerification(DateTime Date, IReadOnlyList<PointVerifie> Points)
{
    /// <summary>Passé ce délai, un « rien à faire » ne veut plus rien dire : l'Accueil propose de recommencer.</summary>
    public static readonly TimeSpan Validite = TimeSpan.FromDays(7);

    public static string Fichier { get; set; } = Path.Combine(Produit.Donnees, "verification.json");

    public bool EstAncienne(DateTime maintenant) => maintenant - Date > Validite;

    public static DerniereVerification? Lire()
    {
        try
        {
            return File.Exists(Fichier) && JsonSerializer.Deserialize<DerniereVerification>(File.ReadAllText(Fichier)) is { Points: not null } lue
                && lue.Points.All(p => p is { Sujet: not null, Detail: not null, Page: not null }) ? lue : null;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or NotSupportedException) { return null; }
    }

    /// <summary>Un confort : s'il ne peut pas s'écrire, la vérification reste affichée et rien d'autre n'est perdu.</summary>
    public void Enregistrer()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Fichier)!);
            File.WriteAllText(Fichier, JsonSerializer.Serialize(this));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Suivi.NoterErreur("vérification", e); }
    }
}
