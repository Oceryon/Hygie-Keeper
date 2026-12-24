namespace Hygie.Coeur.Systeme;

/// <summary>
/// Plusieurs lectures de Windows pour une même page : l'une peut échouer sans emporter les autres. Ce qui manque est
/// retenu, pour que la page le dise au lieu de laisser croire qu'il n'y a rien.
/// </summary>
public sealed class Lectures(string sujet)
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> Dites = new();

    private readonly List<string> _manquees = [];

    /// <summary>Ce qui n'a pas été lu, tel que <see cref="Essayer"/> l'a reçu.</summary>
    public IReadOnlyList<string> Manquees => _manquees;

    /// <param name="quoi">Avec son article, pour finir une phrase : « les services ».</param>
    public T Essayer<T>(string quoi, Func<T> lire, T vide)
    {
        try { return lire(); }
        catch (Exception e) when (ErreurWindows.Est(e) || e is System.Security.Cryptography.CryptographicException or System.Diagnostics.Eventing.Reader.EventLogException
            or InvalidDataException or System.Xml.XmlException or FormatException)
        {
            // La même panne revient à chaque visite de la page : le détail une fois, puis une ligne.
            if (Dites.TryAdd($"{sujet} {quoi} {e.GetType().Name} {e.Message}", 0))
                Suivi.NoterErreur(sujet, e);
            else
                Suivi.Noter(sujet, $"{quoi} : encore {e.GetType().Name}");
            _manquees.Add(quoi);
            return vide;
        }
    }

    /// <summary>« Windows n'a pas laissé lire : les services, les tâches. », ou vide.</summary>
    public static string Dire(IReadOnlyCollection<string> manquees) => manquees.Count == 0 ? "" : $"Windows n'a pas laissé lire : {string.Join(", ", manquees)}.";
}
