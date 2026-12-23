using System.Diagnostics.Eventing.Reader;
using System.Globalization;

namespace Hygie.Coeur.Supervision;

/// <remarks>« Revenu » : ce veilleur a déjà vu cette même valeur, et l'a déjà dite.</remarks>
public enum NatureChangement { Apparu, Disparu, Modifie, Revenu }

public sealed record Changement(NatureChangement Nature, string Cle, string Avant, string Apres);

/// <summary>Plusieurs sondes pour un même veilleur ; chacune a son fichier d'état.</summary>
public sealed class SondesReunies(params Sonde[] sondes) : Sonde
{
    public override bool ARelire => sondes.Any(s => s.ARelire);

    public override IEnumerable<Vu> Observer(DateTime maintenant) => sondes.SelectMany(s => s.Observer(maintenant)).ToList();

    public override void Dispose()
    {
        foreach (var sonde in sondes)
            sonde.Dispose();
    }
}

/// <summary>
/// Compare un état de Windows au précédent, gardé sur le disque : ce qui a changé pendant que l'application était
/// fermée se voit donc aussi. Le premier passage ne fait que prendre ses repères.
/// </summary>
/// <param name="auDepart">Ce qui mérite d'être dit dès le premier passage (un pare-feu déjà coupé).</param>
/// <param name="memeValeur">Deux valeurs différentes qui disent la même chose, comme un chemin dont seul le numéro de version bouge.</param>
/// <param name="rapprocher">Relit un changement à la lumière des deux états : le transforme, ou le tait en rendant nul.</param>
/// <param name="confirmer">Une disparition n'est dite qu'à la seconde lecture : une mise à jour retire puis remet.</param>
/// <param name="seSouvenir">Retient les valeurs passées : ce qui part et revient à l'identique devient « revenu », et non « apparu ».</param>
public sealed class SondeEtat(Contexte contexte, Func<IReadOnlyDictionary<string, string>> lire, Func<Changement, Vu?> decrire,
    Func<string, string, Vu?>? auDepart = null, Func<string, string, bool>? memeValeur = null, bool confirmer = true,
    Func<Changement, IReadOnlyDictionary<string, string>, IReadOnlyDictionary<string, string>, Changement?>? rapprocher = null,
    bool seSouvenir = false) : Sonde
{
    /// <summary>Assez pour une tâche recréée à chaque mise à jour ou quelques Wi-Fi habituels.</summary>
    private const int ValeursRetenues = 8;

    private Dictionary<string, List<string>>? _passe;

    internal const string Fermee = "Arrivé pendant qu'Hygie ne tournait pas.";

    private readonly HashSet<string> _absents = [];
    private Dictionary<string, string>? _avant;

    public override bool ARelire => _absents.Count > 0;

    public override IEnumerable<Vu> Observer(DateTime maintenant)
    {
        var actuel = lire();
        bool reprise = _avant is null;
        _avant ??= contexte.Charger<Dictionary<string, string>>();
        if (_avant is null)
        {
            _avant = new(actuel);
            contexte.Garder(_avant);
            return auDepart is null ? [] : actuel.Select(e => auDepart(e.Key, e.Value)).OfType<Vu>().ToList();
        }
        // Une source qui rend tout à coup zéro élément est en panne, pas vidée.
        if (actuel.Count == 0 && _avant.Count > 1)
            return [];

        var changements = new List<Changement>();
        foreach (var (cle, valeur) in actuel)
        {
            _absents.Remove(cle);
            if (!_avant.TryGetValue(cle, out var avant))
                changements.Add(new(NatureChangement.Apparu, cle, "", valeur));
            else if (avant != valeur && memeValeur?.Invoke(avant, valeur) != true)
                changements.Add(new(NatureChangement.Modifie, cle, avant, valeur));
        }
        foreach (var (cle, avant) in _avant.Where(a => !actuel.ContainsKey(a.Key)))
            if (!confirmer || !_absents.Add(cle))
                changements.Add(new(NatureChangement.Disparu, cle, avant, ""));
        if (changements.Count == 0)
            return [];
        if (seSouvenir)
            changements = changements.Select(Reconnaitre).ToList();
        var aDire = rapprocher is null ? changements : changements.Select(c => rapprocher(c, _avant, actuel)).OfType<Changement>().ToList();
        foreach (var c in changements)
            if (c.Nature == NatureChangement.Disparu)
            {
                _avant.Remove(c.Cle);
                _absents.Remove(c.Cle);
            }
            else
                _avant[c.Cle] = c.Apres;
        contexte.Garder(_avant);
        if (seSouvenir)
            contexte.Annexe.Garder(_passe!);
        return aDire.Select(decrire).OfType<Vu>()
            .Select(v => reprise ? v with { Detail = $"{v.Detail} {Fermee}".Trim() } : v).ToList();
    }

    private Changement Reconnaitre(Changement c)
    {
        _passe ??= contexte.Annexe.Charger<Dictionary<string, List<string>>>() ?? [];
        if (!_passe.TryGetValue(c.Cle, out var valeurs))
            _passe[c.Cle] = valeurs = [];
        if (c.Avant.Length > 0)
        {
            valeurs.Remove(c.Avant);
            valeurs.Add(c.Avant);
            if (valeurs.Count > ValeursRetenues)
                valeurs.RemoveAt(0);
        }
        if (c.Nature == NatureChangement.Disparu)
            return c;
        if (valeurs.Any(v => v == c.Apres || memeValeur?.Invoke(v, c.Apres) == true))
            return c with { Nature = NatureChangement.Revenu };
        // Parti avec une valeur, revenu avec une autre : c'est elle qu'il faut montrer.
        return c.Nature == NatureChangement.Apparu && valeurs.Count > 0 ? c with { Nature = NatureChangement.Modifie, Avant = valeurs[^1] } : c;
    }
}

/// <summary>
/// Signale ce qu'on n'avait jamais vu, une seule fois pour toutes. Les premiers jours, presque tout est nouveau :
/// elle apprend en silence, sauf ce qui est suspect de soi-même.
/// </summary>
/// <param name="reunir">Rassemble ce qui arrive d'un coup ; nul, chacun a sa ligne.</param>
public sealed class SondeNouveaute(Contexte contexte, Func<IEnumerable<(string Cle, Vu Vu)>> lire, Func<IReadOnlyList<Vu>, IEnumerable<Vu>>? reunir = null) : Sonde
{
    internal static readonly TimeSpan Apprentissage = TimeSpan.FromDays(3);

    internal sealed record Memoire(DateTime Depuis, List<string> Connus);

    private HashSet<string>? _connus;
    private DateTime _depuis;

    public override IEnumerable<Vu> Observer(DateTime maintenant)
    {
        bool premier = false;
        if (_connus is null)
        {
            var memoire = contexte.Charger<Memoire>();
            premier = memoire is null;
            _depuis = memoire?.Depuis ?? maintenant;
            _connus = new(memoire?.Connus ?? [], StringComparer.OrdinalIgnoreCase);
        }
        var nouveaux = lire().Where(x => _connus.Add(x.Cle)).Select(x => x.Vu).ToList();
        if (nouveaux.Count > 0 || premier)
            contexte.Garder(new Memoire(_depuis, _connus.ToList()));
        if (premier)
            return [];
        var aDire = maintenant - _depuis < Apprentissage ? nouveaux.Where(v => v.Gravite != Gravite.Information).ToList() : nouveaux;
        return reunir is null ? aDire : reunir(aDire);
    }
}

/// <summary>Signale ce qui reste au-dessus du seuil assez longtemps, puis se tait six heures sur le même sujet.</summary>
public sealed class SondeDepassement(Contexte contexte, TimeSpan duree, Func<IReadOnlyDictionary<string, double>> mesurer, Func<string, double, Vu> decrire) : Sonde
{
    internal static readonly TimeSpan Repos = TimeSpan.FromHours(6);
    private readonly Dictionary<string, (DateTime Depuis, double Somme, int Nombre)> _hauts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _dits = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _dernier;

    public override IEnumerable<Vu> Observer(DateTime maintenant)
    {
        // Après une veille du PC, la durée écoulée ne prouve rien.
        if (maintenant - _dernier > TimeSpan.FromMinutes(1))
            _hauts.Clear();
        _dernier = maintenant;
        var mesures = mesurer();
        foreach (var cle in _hauts.Keys.Where(c => mesures.GetValueOrDefault(c) < contexte.Seuil).ToList())
            _hauts.Remove(cle);
        var vus = new List<Vu>();
        foreach (var (cle, valeur) in mesures.Where(m => m.Value >= contexte.Seuil))
        {
            var (depuis, somme, nombre) = _hauts.TryGetValue(cle, out var haut) ? haut : (maintenant, 0, 0);
            _hauts[cle] = (depuis, somme + valeur, nombre + 1);
            if (maintenant - depuis < duree || _dits.TryGetValue(cle, out var dit) && maintenant - dit < Repos)
                continue;
            _dits[cle] = maintenant;
            vus.Add(decrire(cle, (somme + valeur) / (nombre + 1)));
        }
        return vus;
    }
}

/// <summary>Additionne sur une heure glissante des compteurs qui ne font que monter, et signale le groupe qui passe le seuil, en gigaoctets.</summary>
public sealed class SondeQuota(Contexte contexte, Func<IReadOnlyDictionary<(string Groupe, string Instance), long>> lire, Func<string, long, Vu> decrire) : Sonde
{
    private static readonly TimeSpan Fenetre = TimeSpan.FromHours(1);
    private readonly Queue<(DateTime Quand, Dictionary<string, long> Octets)> _tranches = new();
    private readonly Dictionary<string, DateTime> _dits = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyDictionary<(string Groupe, string Instance), long>? _avant;

    public override IEnumerable<Vu> Observer(DateTime maintenant)
    {
        var actuel = lire();
        if (_avant is not null)
        {
            var tranche = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (var (cle, total) in actuel)
                // Une instance inconnue a tout écrit depuis la dernière lecture ; un compteur qui recule est reparti de zéro.
                if (total - _avant.GetValueOrDefault(cle) is > 0 and var ecart)
                    tranche[cle.Groupe] = tranche.GetValueOrDefault(cle.Groupe) + ecart;
            _tranches.Enqueue((maintenant, tranche));
        }
        _avant = actuel;
        while (_tranches.Count > 0 && maintenant - _tranches.Peek().Quand > Fenetre)
            _tranches.Dequeue();
        var vus = new List<Vu>();
        foreach (var groupe in _tranches.SelectMany(t => t.Octets).GroupBy(o => o.Key, StringComparer.OrdinalIgnoreCase))
        {
            long octets = groupe.Sum(o => o.Value);
            if (octets < (long)contexte.Seuil << 30 || _dits.TryGetValue(groupe.Key, out var dit) && maintenant - dit < SondeDepassement.Repos)
                continue;
            _dits[groupe.Key] = maintenant;
            vus.Add(decrire(groupe.Key, octets));
        }
        return vus;
    }
}

/// <summary>Suit un journal de Windows depuis le premier passage, sans remonter le passé ; ce qui arrive application fermée est lu ensuite.</summary>
public sealed class SondeJournal(Contexte contexte, string journal, string filtre, Func<EventRecord, Vu?> decrire) : Sonde
{
    private const int Maximum = 30;

    internal sealed record Repere(DateTime Utc);

    private DateTime? _depuis;

    /// <summary>Numéro du dernier événement passé en revue, retenu ou non ; nul tant que cette session n'a rien lu.</summary>
    private long? _numero;

    public override IEnumerable<Vu> Observer(DateTime maintenant)
    {
        _depuis ??= contexte.Charger<Repere>()?.Utc;
        if (_depuis is not { } depuis)
        {
            _depuis = maintenant.ToUniversalTime();
            contexte.Garder(new Repere(_depuis.Value));
            return [];
        }
        // Pour chercher par date, Windows relit le journal entier : jusqu'à dix secondes, chaque minute, pour un journal de
        // sécurité bien rempli. Une fois un premier passage fait, on repart du numéro où il s'est arrêté.
        var fin = DernierNumero();
        if (_numero is not null && fin == _numero)
            return [];
        // Un journal effacé recommence plus bas : la date reprend alors la main.
        long? reprise = fin >= _numero ? _numero : null;
        using var lecteur = reprise is { } numero
            ? new EventLogReader(new EventLogQuery(journal, PathType.LogName, $"*[System[{filtre}]]"), Apres(numero))
            : new EventLogReader(new EventLogQuery(journal, PathType.LogName,
                $"*[System[({filtre}) and TimeCreated[@SystemTime > '{depuis.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture)}']]]"));
        var vus = new List<Vu>();
        var dernier = depuis;
        long? lu = null;
        int lus = 0;
        for (; lus < Maximum && lecteur.ReadEvent() is { } e; lus++)
            using (e)
            {
                lu = e.RecordId ?? lu;
                if (e.TimeCreated?.ToUniversalTime() is { } quand && quand > dernier)
                    dernier = quand;
                if (decrire(e) is { } vu)
                    vus.Add(vu with { Date = e.TimeCreated });
            }
        // Arrivé au maximum, la suite attend le prochain passage ; sinon, tout a été passé en revue jusqu'à la fin.
        _numero = lus == Maximum || lu > fin ? lu : fin;
        if (dernier != depuis)
        {
            _depuis = dernier;
            contexte.Garder(new Repere(dernier));
        }
        return vus;
    }

    /// <summary>Le numéro le plus récent du journal ; nul s'il est vide.</summary>
    private long? DernierNumero()
    {
        using var lecteur = new EventLogReader(new EventLogQuery(journal, PathType.LogName, "*") { ReverseDirection = true });
        using var e = lecteur.ReadEvent();
        return e?.RecordId;
    }

    /// <summary>Écrit à la main : celui d'un événement lu à rebours fait repartir en arrière.</summary>
    private EventBookmark Apres(long numero) =>
        new($"<BookmarkList><Bookmark Channel='{journal}' RecordId='{numero.ToString(CultureInfo.InvariantCulture)}' IsCurrent='true'/></BookmarkList>");

    /// <summary>Filtre XPath : des fournisseurs et leurs numéros d'événement.</summary>
    internal static string Filtre(params (string Fournisseur, int[] Numeros)[] sources) => string.Join(" or ", sources.Select(s =>
        $"(Provider[@Name='{s.Fournisseur}'] and ({string.Join(" or ", s.Numeros.Select(n => $"EventID={n}"))}))"));

    /// <summary>Première ligne du message de Windows ; vide si son fournisseur n'est plus installé.</summary>
    internal static string Message(EventRecord e)
    {
        try { return e.FormatDescription()?.ReplaceLineEndings("\n").Split('\n').FirstOrDefault(l => l.Trim().Length > 0)?.Trim() ?? ""; }
        catch (EventLogException) { return ""; }
    }

    internal static string Propriete(EventRecord e, int rang) =>
        rang < e.Properties.Count ? Convert.ToString(e.Properties[rang].Value, CultureInfo.InvariantCulture)?.Trim() ?? "" : "";
}
