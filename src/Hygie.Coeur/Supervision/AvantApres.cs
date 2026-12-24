using System.Text.Json;
using Hygie.Coeur.Demarrage;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Supervision;

/// <summary>Dans l'ordre où on veut les lire : ce qui tourne sans qu'on le demande d'abord.</summary>
public enum GenreAjout { Demarrage, Tache, Service, Pilote, Accroche, Certificat, Programme, Extension, Association }

/// <summary>L'état du PC à un instant : pour chaque genre, une clé et une valeur par chose.</summary>
/// <param name="Automatique">Noté par Hygie avant de mettre des logiciels à jour, et non à la demande.</param>
public sealed record EtatPc(DateTime Date, bool Automatique, Dictionary<GenreAjout, Dictionary<string, string>> Parties);

/// <param name="Cle">Ce qui désigne la chose dans Windows, telle qu'elle est maintenant ; pour une chose disparue, telle qu'elle était.</param>
public sealed record Ajout(GenreAjout Genre, NatureChangement Nature, string Cle, string Avant, string Apres)
{
    /// <summary>Le nom à montrer : une clé porte parfois sa provenance devant.</summary>
    public string Nom => Genre switch
    {
        GenreAjout.Demarrage => Cle.Split(Releves.Separateur)[^1],
        GenreAjout.Tache => Cle.Split('\\')[^1],
        GenreAjout.Extension or GenreAjout.Certificat => (Apres.Length > 0 ? Apres : Avant) is { Length: > 0 } nom ? nom : Cle.Split(Releves.Separateur)[^1],
        _ => Cle,
    };

    public string Titre => (Genre, Nature) switch
    {
        (GenreAjout.Programme, NatureChangement.Apparu) => $"Installé : {Nom}",
        (GenreAjout.Programme, NatureChangement.Disparu) => $"Désinstallé : {Nom}",
        (GenreAjout.Programme, _) => $"Mis à jour : {Nom}",
        (GenreAjout.Demarrage, NatureChangement.Apparu) => $"{Nom} se lance maintenant au démarrage",
        (GenreAjout.Demarrage, NatureChangement.Disparu) => $"{Nom} ne se lance plus au démarrage",
        (GenreAjout.Demarrage, _) => $"{Nom}, au démarrage, ne lance plus la même chose",
        (GenreAjout.Tache, NatureChangement.Apparu) => $"Nouvelle tâche planifiée : {Nom}",
        (GenreAjout.Tache, NatureChangement.Disparu) => $"Tâche planifiée retirée : {Nom}",
        (GenreAjout.Tache, _) => $"Tâche planifiée modifiée : {Nom}",
        (GenreAjout.Service, NatureChangement.Apparu) => $"Nouveau service : {Nom}",
        (GenreAjout.Service, NatureChangement.Disparu) => $"Service retiré : {Nom}",
        (GenreAjout.Service, _) => $"Service modifié : {Nom}",
        (GenreAjout.Pilote, NatureChangement.Apparu) => $"Nouveau pilote : {Nom}",
        (GenreAjout.Pilote, NatureChangement.Disparu) => $"Pilote retiré : {Nom}",
        (GenreAjout.Pilote, _) => $"Pilote modifié : {Nom}",
        (GenreAjout.Extension, NatureChangement.Apparu) => $"Nouvelle extension dans {Cle.Split(Releves.Separateur)[0]} : {Nom}",
        (GenreAjout.Extension, NatureChangement.Disparu) => $"Extension retirée de {Cle.Split(Releves.Separateur)[0]} : {Nom}",
        (GenreAjout.Extension, _) => $"Extension renommée dans {Cle.Split(Releves.Separateur)[0]} : {Nom}",
        (GenreAjout.Certificat, NatureChangement.Apparu) => $"Nouveau certificat de confiance : {Nom}",
        (GenreAjout.Certificat, _) => $"Certificat de confiance retiré : {Nom}",
        (GenreAjout.Association, _) => $"{Nom} : l'application par défaut a changé",
        (_, NatureChangement.Apparu) => $"Ajouté : {Nom}",
        (_, NatureChangement.Disparu) => $"Retiré : {Nom}",
        _ => $"Modifié : {Nom}",
    };

    public string Detail => Genre switch
    {
        GenreAjout.Extension => "",
        GenreAjout.Certificat => Nature == NatureChangement.Apparu ? "Avec lui, son propriétaire peut lire des connexions chiffrées. Un antivirus ou un outil de travail en pose parfois un ; un jeu, jamais." : "",
        GenreAjout.Programme => Nature == NatureChangement.Modifie ? $"{Avant} → {Apres}" : Apres.Length > 0 ? $"Version {Apres}." : "",
        GenreAjout.Association => Avant.Length == 0 ? Apres : $"{Avant} → {Apres}",
        _ => Nature == NatureChangement.Modifie ? $"{Avant} → {Apres}" : Apres.Length > 0 ? Apres : Avant,
    };
}

/// <summary>
/// Avant une installation, Hygie note l'état du PC ; après, elle dit ce qui a été ajouté, bien au-delà de ce que
/// l'installateur annonce. Rien ne s'installe ni ne s'efface ici : couper un lancement se fait et se défait d'un clic.
/// </summary>
public static class AvantApres
{
    public static string Fichier { get; set; } = Path.Combine(Produit.Donnees, "avant-apres.json");

    /// <summary>Un état noté à la demande vaut mieux que celui d'une mise à jour, tant qu'il a moins d'une semaine.</summary>
    private static readonly TimeSpan Priorite = TimeSpan.FromDays(7);

    private static readonly (GenreAjout Genre, string Quoi, Func<Dictionary<string, string>> Lire)[] Lecteurs =
    [
        // L'état activé ou non n'est pas ce que l'on compare : le couper ici ne doit pas passer pour un changement.
        (GenreAjout.Demarrage, "les programmes du démarrage", () => Releves.Demarrage().ToDictionary(e => e.Key, e => e.Value[(e.Value.IndexOf(Releves.Separateur, StringComparison.Ordinal) + Releves.Separateur.Length)..])),
        (GenreAjout.Tache, "les tâches planifiées", TachesPlanifiees.Actions),
        (GenreAjout.Service, "les services", () => Releves.Services().Where(s => s.Value.StartsWith("service", StringComparison.Ordinal)).ToDictionary(s => s.Key, Image)),
        (GenreAjout.Pilote, "les pilotes", () => Releves.Services().Where(s => s.Value.StartsWith("pilote", StringComparison.Ordinal)).ToDictionary(s => s.Key, Image)),
        (GenreAjout.Accroche, "les réglages qui touchent tout Windows", Releves.Accroches),
        (GenreAjout.Certificat, "les certificats de confiance", Releves.Racines),
        (GenreAjout.Programme, "les programmes", Releves.Programmes),
        (GenreAjout.Extension, "les extensions de navigateur", Releves.Extensions),
        (GenreAjout.Association, "les applications par défaut", Releves.Associations),
    ];

    private static string Image(KeyValuePair<string, string> service) => service.Value[(service.Value.IndexOf(Releves.Separateur, StringComparison.Ordinal) + Releves.Separateur.Length)..];

    /// <summary>Lit l'état du moment. Ce que Windows n'a pas laissé lire manque, et ne se compare pas.</summary>
    public static (EtatPc Etat, IReadOnlyList<string> Manquees) Observer(DateTime maintenant, bool automatique = false)
    {
        var lectures = new Lectures("avant-après");
        var parties = new Dictionary<GenreAjout, Dictionary<string, string>>();
        foreach (var (genre, quoi, lire) in Lecteurs)
            if (lectures.Essayer<Dictionary<string, string>?>(quoi, lire, null) is { } lu)
                parties[genre] = lu;
        return (new(maintenant, automatique, parties), lectures.Manquees);
    }

    /// <summary>Note l'état avant que des logiciels se mettent à jour, sauf si l'on attend déjà de comparer avec un autre.</summary>
    public static void GarderAvantMiseAJour(EtatPc etat)
    {
        if (Lire() is not { } deja || ARemplacer(deja, etat.Date))
            Garder(etat);
    }

    internal static bool ARemplacer(EtatPc deja, DateTime maintenant) => deja.Automatique || maintenant - deja.Date > Priorite || deja.Date > maintenant;

    public static EtatPc? Lire()
    {
        try
        {
            return File.Exists(Fichier) && JsonSerializer.Deserialize<EtatPc>(File.ReadAllText(Fichier)) is { Parties: not null } lu
                && lu.Parties.Values.All(p => p is not null && p.Values.All(v => v is not null)) ? lu : null;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or NotSupportedException) { return null; }
    }

    public static void Garder(EtatPc etat)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Fichier)!);
        DossierDonnees.Ecrire(Fichier + ".tmp", JsonSerializer.Serialize(etat));
        File.Move(Fichier + ".tmp", Fichier, overwrite: true);
    }

    public static void Oublier() => File.Delete(Fichier);

    /// <summary>Ce qui sépare deux états, genre par genre. « Outil 1.2 » devenu « Outil 1.3 » est une mise à jour, pas un ajout.</summary>
    public static IReadOnlyList<Ajout> Comparer(EtatPc avant, EtatPc apres)
    {
        var liste = new List<Ajout>();
        foreach (var genre in Enum.GetValues<GenreAjout>())
        {
            if (!avant.Parties.TryGetValue(genre, out var a) || !apres.Parties.TryGetValue(genre, out var b))
                continue;
            var (debut, fin) = (ParCle(a), ParCle(b));
            foreach (var (cle, (nom, valeur)) in fin)
                if (!debut.TryGetValue(cle, out var ancien))
                    liste.Add(new(genre, NatureChangement.Apparu, nom, "", valeur));
                else if (genre == GenreAjout.Programme ? !(ancien.Cle + ancien.Valeur).Equals(nom + valeur, StringComparison.OrdinalIgnoreCase) : !Releves.AVersionPres(ancien.Valeur, valeur))
                    liste.Add(new(genre, NatureChangement.Modifie, nom, ancien.Valeur, valeur));
            liste.AddRange(debut.Where(d => !fin.ContainsKey(d.Key)).Select(d => new Ajout(genre, NatureChangement.Disparu, d.Value.Cle, d.Value.Valeur, "")));
        }
        // Hygie se reconnaît à sa commande exacte, jamais à un nom que n'importe qui peut prendre.
        return liste.Where(x => !CatalogueSupervision.EstHygie(new(x.Nature, x.Cle, x.Avant, x.Apres))).OrderBy(x => x.Nature == NatureChangement.Disparu).ThenBy(x => x.Genre)
            .ThenBy(x => x.Nature).ThenBy(x => x.Nom, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static Dictionary<string, (string Cle, string Valeur)> ParCle(Dictionary<string, string> partie)
    {
        var liste = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
        // Deux noms qui ne diffèrent que par la version, posés côte à côte, restent deux choses.
        foreach (var (cle, valeur) in partie.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
            if (!liste.TryAdd(Releves.SansVersion(cle) is { Length: > 0 } nu ? nu : cle, (cle, valeur)))
                liste[cle] = (cle, valeur);
        return liste;
    }

    /// <summary>Combien de choses nouvelles se lancent toutes seules : ce qu'une mise à jour devrait dire et ne dit pas.</summary>
    public static int Lancements(IEnumerable<Ajout> ajouts) => ajouts.Count(a => a.Nature == NatureChangement.Apparu && a.Genre is (GenreAjout.Demarrage or GenreAjout.Tache or GenreAjout.Service));
}

/// <summary>Ce qui a été ajouté et se lance tout seul, tel que Windows le voit en ce moment : de quoi le couper, et le remettre.</summary>
public sealed class LancementAjoute
{
    private readonly ElementDemarrage? _element;
    private readonly ServiceTiers? _service;

    private readonly GestionnaireDemarrage? _gestion;

    private LancementAjoute(ElementDemarrage? element, ServiceTiers? service, GestionnaireDemarrage? gestion) => (_element, _service, _gestion, Actif) = (element, service, gestion, element?.EstActif ?? service!.Demarrage == TypeDemarrageService.Automatique);

    public bool Actif { get; private set; }

    /// <summary>Pour un service, « couper » le met en manuel : il démarre encore si un programme le demande.</summary>
    public bool EstService => _service is not null;
    public bool NecessiteAdmin => _service is not null || _element!.NecessiteAdmin;

    /// <summary>Pour la démonstration : rien n'existe derrière, et rien ne se change.</summary>
    public static LancementAjoute Fictif(Ajout a) => new(new(a.Nom, a.Cle, a.Apres, null, null, OrigineDemarrage.RegistreUtilisateur, true, false), null, null);

    /// <summary>Nul si cet ajout ne se lance pas tout seul, ou plus.</summary>
    public static Func<Ajout, LancementAjoute?> Chercheur() => Chercheur(new GestionnaireDemarrage(SourcesDemarrage.Systeme()));

    internal static Func<Ajout, LancementAjoute?> Chercheur(GestionnaireDemarrage gestion)
    {
        var demarrage = new Lazy<IReadOnlyList<ElementDemarrage>>(gestion.Lister);
        var services = new Lazy<IReadOnlyList<ServiceTiers>>(() => ServicesTiers.Lister());
        return a => a.Nature == NatureChangement.Disparu ? null : a.Genre switch
        {
            GenreAjout.Demarrage => demarrage.Value.FirstOrDefault(e => a.Cle.Equals($"{e.Origine}{Releves.Separateur}{Releves.SansVersion(e.Nom)}", StringComparison.OrdinalIgnoreCase)) is { } e ? new(e, null, gestion) : null,
            GenreAjout.Tache => TachesPlanifiees.EstActive(a.Cle) is { } active ? new(new(a.Nom, "\\" + a.Cle, a.Apres, null, null, OrigineDemarrage.TachePlanifiee, active, false), null, gestion) : null,
            // Un service que rien ne lance au démarrage ne gêne personne.
            GenreAjout.Service => services.Value.FirstOrDefault(s => s.Nom.Equals(a.Cle, StringComparison.OrdinalIgnoreCase) && s.Demarrage == TypeDemarrageService.Automatique) is { } s ? new(null, s, gestion) : null,
            _ => null,
        };
    }

    public void Changer(bool actif)
    {
        if (_gestion is null)
        {
        }
        else if (_service is not null)
            ServicesTiers.ChangerDemarrage(_service.Nom, actif ? TypeDemarrageService.Automatique : TypeDemarrageService.Manuel);
        else if (_element!.Origine == OrigineDemarrage.TachePlanifiee)
            TachesPlanifiees.ChangerEtat(_element, actif);
        else
            _gestion.ChangerEtat(_element, actif);
        Actif = actif;
    }
}
