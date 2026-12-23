using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Programmes;

/// <summary>Parmi les logiciels suivis, ceux qui ne sont plus sur ce PC : désinstallés, ou remplacés par une version au nom différent.</summary>
public static class SuivisAbsents
{
    public static async Task<IReadOnlyList<string>> ChercherAsync(IReadOnlyCollection<string> suivis, CancellationToken jeton = default)
    {
        var noms = new InventaireProgrammes(SourcesProgrammes.Systeme()).Lister().Select(p => p.Nom).ToList();
        return await ChercherAsync(suivis, id => MisesAJour.EstInstalleAsync(id, jeton), noms);
    }

    /// <param name="installe">Ce que winget en dit ; nul s'il n'a pas su répondre.</param>
    internal static async Task<IReadOnlyList<string>> ChercherAsync(IReadOnlyCollection<string> suivis, Func<string, Task<bool?>> installe, IReadOnlyList<string> programmes)
    {
        var plats = programmes.Select(Reduire).ToList();
        var absents = new List<string>();
        foreach (var id in suivis)
        {
            // winget perd parfois de vue un logiciel bien présent (Discord) : la liste de Windows a le dernier mot.
            var nom = Reduire(id[(id.IndexOf('.') + 1)..]);
            if (await installe(id) == false && !(nom.Length >= 4 && plats.Any(p => p.Contains(nom))))
                absents.Add(id);
        }
        return absents;
    }

    private static string Reduire(string nom) => string.Concat(RechercheTexte.Aplatir(nom).Where(char.IsLetterOrDigit));
}
