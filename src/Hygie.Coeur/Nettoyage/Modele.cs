namespace Hygie.Coeur.Nettoyage;

/// <summary>Un fichier repéré par l'analyse, candidat à la suppression.</summary>
public sealed record ElementNettoyable(string Chemin, long Taille);

/// <summary>
/// Ce que l'analyse d'une catégorie a trouvé. La taille et le nombre sont portés à part
/// parce que certaines catégories (la corbeille) ne listent pas leurs fichiers.
/// </summary>
public sealed record ResultatAnalyse(long Taille, int Nombre, IReadOnlyList<ElementNettoyable> Elements)
{
    public static ResultatAnalyse Vide { get; } = new(0, 0, []);

    public static ResultatAnalyse Depuis(IReadOnlyList<ElementNettoyable> elements) =>
        new(elements.Sum(e => e.Taille), elements.Count, elements);
}

/// <summary>Bilan d'un nettoyage : un fichier verrouillé ou protégé est « ignoré », jamais forcé.</summary>
public sealed record ResultatNettoyage(int Supprimes, int Ignores, long OctetsLiberes, bool Interrompu = false);

/// <summary>Une ligne cochable de l'écran de nettoyage.</summary>
public interface ICategorieNettoyage
{
    string Id { get; }
    string Nom { get; }
    string Description { get; }
    string Groupe { get; }
    bool CocheeParDefaut { get; }
    bool NecessiteAdmin { get; }

    /// <summary>Noms de processus (sans .exe) qui verrouillent ces fichiers quand ils tournent.</summary>
    IReadOnlyList<string> ProcessusBloquants { get; }

    /// <summary>Faux quand le logiciel concerné n'est pas installé : la catégorie n'est pas affichée.</summary>
    bool EstPresente { get; }

    /// <summary>
    /// Vrai quand effacer pendant que le logiciel tourne risquerait d'abîmer ses données (bases SQLite
    /// d'un navigateur) : la catégorie est alors sautée tant qu'un de ses processus est ouvert.
    /// </summary>
    bool ExigeFermeture => false;

    ResultatAnalyse Analyser(CancellationToken jeton);

    ResultatNettoyage Nettoyer(ResultatAnalyse analyse, JournalNettoyage? journal, CancellationToken jeton);
}
