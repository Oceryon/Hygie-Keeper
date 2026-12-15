using Microsoft.Win32;
using Hygie.Coeur.Nettoyage;

namespace Hygie.Coeur.Confidentialite;

/// <summary>
/// Historiques que Windows garde dans le registre (boîte Exécuter, chemins tapés, recherches de
/// l'Explorateur). On efface les valeurs, jamais les clés : Windows les recrée vides au besoin.
/// <paramref name="sousCles"/> étend l'effacement aux valeurs des sous-clés (historique des dialogues).
/// </summary>
public sealed class CategorieValeursRegistre(
    string id,
    string nom,
    string description,
    RegistryKey racine,
    string cle,
    bool sousCles = false,
    bool cocheeParDefaut = true) : ICategorieNettoyage
{
    public string Id => id;
    public string Nom => nom;
    public string Description => description;
    public string Groupe => "Windows";
    public bool CocheeParDefaut => cocheeParDefaut;
    public bool NecessiteAdmin => false;
    public IReadOnlyList<string> ProcessusBloquants => [];

    public bool EstPresente
    {
        get
        {
            using var k = racine.OpenSubKey(cle);
            return k is not null;
        }
    }

    private IEnumerable<(string Cle, string Valeur)> Valeurs()
    {
        var aVisiter = new Stack<string>();
        aVisiter.Push(cle);
        while (aVisiter.Count > 0)
        {
            var courante = aVisiter.Pop();
            using var k = racine.OpenSubKey(courante);
            if (k is null)
                continue;
            foreach (var v in k.GetValueNames().Where(v => v.Length > 0))
                yield return (courante, v);
            if (sousCles)
                foreach (var s in k.GetSubKeyNames())
                    aVisiter.Push($@"{courante}\{s}");
        }
    }

    public ResultatAnalyse Analyser(CancellationToken jeton)
    {
        var elements = Valeurs().Select(v => new ElementNettoyable($@"{racine.Name}\{v.Cle}\{v.Valeur}", 0)).ToList();
        return ResultatAnalyse.Depuis(elements);
    }

    public ResultatNettoyage Nettoyer(ResultatAnalyse analyse, JournalNettoyage? journal, CancellationToken jeton)
    {
        int supprimes = 0, ignores = 0;
        foreach (var groupe in Valeurs().ToList().GroupBy(v => v.Cle))
        {
            if (jeton.IsCancellationRequested)
                return new ResultatNettoyage(supprimes, ignores, 0, Interrompu: true);
            using var k = racine.OpenSubKey(groupe.Key, writable: true);
            foreach (var (_, valeur) in groupe)
            {
                try
                {
                    k?.DeleteValue(valeur, throwOnMissingValue: false);
                    supprimes++;
                    journal?.Ecrire($"effacé\t0\t{racine.Name}\\{groupe.Key}\\{valeur}");
                }
                catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException)
                {
                    ignores++;
                }
            }
        }
        return new ResultatNettoyage(supprimes, ignores, 0);
    }
}
