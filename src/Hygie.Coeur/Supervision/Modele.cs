using System.Text.Json;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Supervision;

public enum Gravite { Information, Attention, Alerte }

/// <summary>Une ligne du journal de supervision.</summary>
/// <param name="Chemin">Fichier ou dossier concerné, pour pouvoir le montrer ; nul sinon.</param>
public sealed record Evenement(DateTime Date, string Veilleur, Gravite Gravite, string Titre, string Detail = "", string? Chemin = null)
{
    /// <summary>Les mêmes réunis sous le premier reçu, dans l'ordre reçu : « Code PIN refusé » cinq fois ne fait qu'une ligne.</summary>
    public static IReadOnlyList<(Evenement Premier, int Fois)> Regrouper(IReadOnlyList<Evenement> evenements) =>
        evenements.GroupBy(e => (e.Veilleur, e.Titre)).Select(g => (g.First(), g.Count())).ToList();

    /// <summary>Ce qu'une notification en dit, trois lignes au plus.</summary>
    public static string Resumer(IReadOnlyList<Evenement> evenements)
    {
        var groupes = Regrouper(evenements);
        var lignes = groupes.Take(3).Select(g => g.Fois == 1 ? g.Premier.Titre : $"{g.Premier.Titre} ({g.Fois} fois)");
        // Un seul fait répété : son explication tient encore.
        return string.Join("\n", groupes is [var seul] && seul.Premier.Detail.Length > 0 ? lignes.Append(seul.Premier.Detail) : lignes);
    }
}

/// <summary>Ce qu'une sonde vient de voir ; le superviseur y ajoute le veilleur et, à défaut, l'heure.</summary>
public sealed record Vu(Gravite Gravite, string Titre, string Detail = "", string? Chemin = null, DateTime? Date = null);

/// <summary>Choix de l'utilisateur pour un veilleur.</summary>
public sealed record ReglageVeilleur(bool Actif, bool Notifier, int Seuil = 0);

/// <summary>Un type de surveillance, avec ses réglages d'origine. Chacun s'active, se coupe et se règle seul.</summary>
public sealed record Veilleur(string Id, string Groupe, string Nom, string Description, TimeSpan Periode, Func<Contexte, Sonde> Creer)
{
    /// <summary>Son seuil et sa notification sont ceux de l'alerte de disque, plus ancienne que la supervision.</summary>
    internal const string Place = "place";

    /// <summary>Celui dont l'utilisateur choisit les dossiers.</summary>
    public const string Dossiers = "dossiers";

    public bool ActifDOrigine { get; init; } = true;
    public bool NotifieDOrigine { get; init; }
    public int SeuilDOrigine { get; init; }

    /// <summary>Seuils proposés ; vide pour un veilleur qui n'en a pas.</summary>
    public IReadOnlyList<int> Seuils { get; init; } = [];
    public string Unite { get; init; } = "";
    public bool NecessiteAdmin { get; init; }

    /// <summary>Page d'Hygie où agir sur ce que ce veilleur signale ; vide s'il n'y en a pas.</summary>
    public string Page { get; init; } = "";

    /// <summary>Faux pour un veilleur qui n'a rien à surveiller sur ce PC ; nul, il sert partout.</summary>
    internal Func<bool>? Utile { get; init; }

    /// <summary>Un veilleur que l'utilisateur a réglé reste montré : il doit pouvoir revenir dessus.</summary>
    public bool EstMontre(Preferences p) => Utile is null || p.Veilleurs.ContainsKey(Id) || Utile();

    public ReglageVeilleur DOrigine => new(ActifDOrigine, NotifieDOrigine, SeuilDOrigine);

    public ReglageVeilleur Reglage(Preferences p)
    {
        var r = p.Veilleurs.GetValueOrDefault(Id) ?? DOrigine;
        return Id == Place ? r with { Notifier = p.AlerteDisque, Seuil = p.SeuilDisque } : r;
    }

    /// <summary>Ne garde que ce qui s'écarte de l'origine : un réglage d'origine qui change profite à qui n'y a pas touché.</summary>
    public void Regler(Preferences p, ReglageVeilleur voulu)
    {
        if (Id == Place)
            (p.AlerteDisque, p.SeuilDisque) = (voulu.Notifier, voulu.Seuil);
        if (voulu == DOrigine)
            p.Veilleurs.Remove(Id);
        else
            p.Veilleurs[Id] = voulu;
    }
}

/// <summary>Ce dont une sonde dispose : son seuil du moment, son fichier d'état, les mesures communes.</summary>
public sealed class Contexte(string dossier, string id, Func<int> seuil, MesuresCommunes mesures, Func<IReadOnlyList<string>> dossiers)
{
    public int Seuil => seuil();
    public MesuresCommunes Mesures => mesures;

    /// <summary>Dossiers que l'utilisateur a choisi de faire surveiller.</summary>
    public IReadOnlyList<string> DossiersChoisis => dossiers();

    private string Fichier => Path.Combine(dossier, id + ".json");

    /// <summary>Second fichier d'état du même veilleur, oublié avec lui.</summary>
    internal Contexte Annexe => new(dossier, id + Suite, seuil, mesures, dossiers);

    private const string Suite = ".passe";

    /// <summary>Nul au premier passage, ou si l'état est abîmé : la sonde reprend alors ses repères.</summary>
    public T? Charger<T>() where T : class
    {
        try { return File.Exists(Fichier) ? JsonSerializer.Deserialize<T>(File.ReadAllText(Fichier)) : null; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    public void Garder<T>(T etat)
    {
        Directory.CreateDirectory(dossier);
        var temporaire = Fichier + ".tmp";
        Hygie.Coeur.Systeme.DossierDonnees.Ecrire(temporaire, JsonSerializer.Serialize(etat));
        File.Move(temporaire, Fichier, overwrite: true);
    }

    /// <summary>Un veilleur coupé oublie ce qu'il savait : rallumé, il ne raconte pas ce qu'on lui avait demandé d'ignorer.</summary>
    public void Oublier()
    {
        try
        {
            File.Delete(Fichier);
            File.Delete(Path.Combine(dossier, id + Suite + ".json"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>Regarde une chose, quand le superviseur le lui demande. Toujours appelée par un seul fil à la fois.</summary>
public abstract class Sonde : IDisposable
{
    public abstract IEnumerable<Vu> Observer(DateTime maintenant);

    /// <summary>Vrai si un passage rapproché est utile, pour confirmer une disparition.</summary>
    public virtual bool ARelire => false;

    public virtual void Dispose() { }
}
