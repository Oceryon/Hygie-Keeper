using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Supervision;

/// <summary>
/// Chaque coupure d'Internet, avec sa durée, sa cause si l'antenne la connaît, et la connexion qui a pris le relais.
/// Quand elles s'enchaînent, une seule alerte, puis un bilan une fois le calme revenu : personne ne lit trente lignes.
/// </summary>
/// <param name="passages">Ce que chaque carte a gagné ou perdu depuis un instant.</param>
/// <param name="connexions">Les connexions du moment, par carte.</param>
/// <param name="cause">Ce que l'antenne dit d'une coupure, entre deux instants ; vide si elle n'en sait rien.</param>
/// <param name="compter">Nombre de coupures entre deux instants, pour dire l'habitude ; nul si on ne peut pas savoir.</param>
/// <param name="noter">Reçoit chaque coupure finie, pour l'historique.</param>
/// <param name="box">Dit où est la panne ; nul, la question ne se pose pas.</param>
public sealed class SondeCoupures(Contexte contexte, Func<DateTime, IReadOnlyList<PassageReseau>> passages, Func<IReadOnlyDictionary<string, ReseauActif>> connexions,
    Func<DateTime, DateTime, string> cause, Func<DateTime, DateTime, int?> compter, Action<CoupurePassee>? noter = null, VigieBox? box = null) : Sonde
{
    internal static readonly TimeSpan Longue = TimeSpan.FromMinutes(5), Calme = TimeSpan.FromHours(1), Absence = TimeSpan.FromMinutes(2);
    private const int Habitude = 30;

    internal sealed record Coupure(DateTime Debut, DateTime Fin, string Nom, string Cause, string Relais, bool Limitee, string Lieu = "")
    {
        public TimeSpan Duree => Fin - Debut;
    }

    internal sealed record Memoire(List<Coupure> Coupures, bool Instable);

    private readonly Dictionary<string, ReseauActif> _noms = [];
    private readonly FilDesCoupures _fil = new();
    private readonly List<string> _lieux = [];
    private Memoire? _memoire;
    private DateTime _dernier, _lu;
    private bool _dite;

    public override IEnumerable<Vu> Observer(DateTime maintenant)
    {
        _memoire ??= contexte.Charger<Memoire>() ?? new([], false);
        // Au premier passage et après une veille, on repart du présent : une nuit éteinte n'est pas une coupure.
        if (maintenant - _dernier > Absence)
        {
            Nommer();
            _fil.Reprendre(_noms.Where(c => c.Value.Internet).Select(c => c.Key));
            _lieux.Clear();
            Apprendre();
            // Seulement maintenant : si Windows n'a pas répondu, la reprise est à refaire, pas à croire faite.
            _dernier = _lu = maintenant;
            return Calmer(maintenant);
        }
        _dernier = maintenant;
        var vus = new List<Vu>();
        var lus = passages(_lu);
        if (lus.Count > 0)
            Nommer();
        foreach (var p in lus)
        {
            if (p.Quand > _lu)
                _lu = p.Quand;
            bool enCours = _fil.EnCours is not null;
            if (_fil.Suivre(p) is { } finie)
                vus.AddRange(Finir(finie));
            else if (!enCours)
                _dite = false;
        }
        if (_fil.EnCours is { } panne)
        {
            if (box?.Situer(panne.Carte) is { Length: > 0 } lieu)
                _lieux.Add(lieu);
        }
        // Une box remplacée, ou un autre Wi-Fi.
        else if (lus.Count > 0)
            Apprendre();
        if (_fil is { EnCours: { } c, Relais: null } && !_dite && maintenant - c.Debut >= Longue)
        {
            _dite = true;
            vus.Add(new(Gravite.Attention, $"Plus d'Internet depuis {Mots.Duree(maintenant - c.Debut)}", Phrase($"{Nom(c.Carte)}, à {c.Debut:HH:mm}", LieuPanne.Phrase(LieuPanne.Retenir(_lieux)), CauseDite(cause(c.Debut, maintenant)))));
        }
        vus.AddRange(Calmer(maintenant));
        return vus;
    }

    private void Apprendre() => box?.Apprendre(_noms.Where(c => c.Value.Internet).Select(c => c.Key));

    /// <summary>Retient aussi les connexions parties : le téléphone qui a servi trente secondes garde son nom.</summary>
    private void Nommer()
    {
        foreach (var carte in _noms.Keys.ToList())
            _noms[carte] = _noms[carte] with { Internet = false };
        foreach (var (carte, connexion) in connexions())
            _noms[carte] = connexion;
    }

    private string Nom(string carte) => _noms.TryGetValue(carte, out var c) && c.Nom.Length > 0 ? c.Nom : "Internet";

    private IEnumerable<Vu> Finir(CoupureCarte finie)
    {
        var (debut, fin, carte, relais) = finie;
        bool limitee = relais is not null && _noms.GetValueOrDefault(relais) is { Limitee: true };
        var coupure = new Coupure(debut, fin, Nom(carte), cause(debut, fin), relais is null ? "" : _noms.TryGetValue(relais, out var r) ? $"« {r.Nom} »" : "une autre connexion", limitee, LieuPanne.Retenir(_lieux));
        _lieux.Clear();
        noter?.Invoke(new(debut, fin, coupure.Nom, coupure.Cause, coupure.Relais, coupure.Lieu));
        if (!_memoire!.Instable)
            _memoire.Coupures.RemoveAll(c => fin - c.Fin > Calme);
        _memoire.Coupures.Add(coupure);
        var vus = new List<Vu>();
        // Pendant une série, seule une longue coupure déjà annoncée a droit à sa ligne de retour.
        if (!_memoire.Instable || _dite)
            vus.Add(Dire(coupure));
        if (!_memoire.Instable && _memoire.Coupures.Count >= contexte.Seuil)
        {
            _memoire = _memoire with { Instable = true };
            vus.Add(new(Gravite.Attention, $"Connexion instable : {Mots.Nombre(_memoire.Coupures.Count, "coupure")} en une heure",
                Phrase(Causes(_memoire.Coupures), Avant(_memoire.Coupures[0].Debut), "Les suivantes seront comptées ensemble")));
        }
        contexte.Garder(_memoire);
        return vus;
    }

    private static Vu Dire(Coupure c)
    {
        var duree = Precise(c.Duree);
        var quand = $"De {c.Debut:HH:mm:ss} à {c.Fin:HH:mm:ss}";
        return c.Relais.Length == 0
            ? new(Gravite.Information, $"Internet coupé pendant {duree}", Phrase(c.Nom == "Internet" ? quand : $"{c.Nom}, {quand.ToLowerInvariant()}", LieuDit(c.Lieu), CauseDite(c.Cause)))
            : new(Gravite.Information, $"{c.Nom} coupé pendant {duree}, relais par {c.Relais}",
                Phrase(quand, LieuDit(c.Lieu), CauseDite(c.Cause), c.Limitee ? "Cette connexion est comptée : c'est son forfait qui a servi" : ""));
    }

    /// <summary>À la seconde près pour une coupure courte : la plupart le sont.</summary>
    public static string Precise(TimeSpan d) => d is { TotalMinutes: >= 1 and < 10, Seconds: > 0 } ? $"{d.Minutes} min {d.Seconds:00}" : Mots.Duree(d);

    private static string Majuscule(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    private static string LieuDit(string lieu) => lieu.Length == 0 ? "" : $"Où : {lieu}";

    private static string CauseDite(string cause) => cause.Length == 0 ? "" : $"Cause : {cause}";

    /// <summary>Une heure sans coupure : la série est finie, on en fait le bilan.</summary>
    private IReadOnlyList<Vu> Calmer(DateTime maintenant)
    {
        if (_memoire is not { Instable: true, Coupures: { Count: > 0 } coupures } || _fil.EnCours is not null || maintenant - coupures[^1].Fin < Calme)
            return [];
        var total = TimeSpan.FromTicks(coupures.Sum(c => c.Duree.Ticks));
        var relais = coupures.Where(c => c.Relais.Length > 0).GroupBy(c => c.Relais).Select(g => $"{g.Key} a pris le relais {g.Count()} fois");
        var bilan = new Vu(Gravite.Information, $"Connexion de nouveau stable, après {Mots.Nombre(coupures.Count, "coupure")}",
            Phrase($"{Periode(coupures[0].Debut, coupures[^1].Fin)}, {Precise(total)} en tout, la plus longue de {Precise(coupures.Max(c => c.Duree))}",
                Causes(coupures), Majuscule(string.Join(", ", relais))));
        _memoire = new([], false);
        contexte.Garder(_memoire);
        return [bilan];
    }

    private static string Periode(DateTime debut, DateTime fin) => debut.Date == fin.Date ? $"Le {debut:dd/MM}, de {debut:HH:mm} à {fin:HH:mm}"
        : $"Du {debut:dd/MM} à {debut:HH:mm} au {fin:dd/MM} à {fin:HH:mm}";

    private static string Causes(IReadOnlyList<Coupure> coupures)
    {
        var connues = coupures.Where(c => c.Cause.Length > 0).GroupBy(c => c.Cause).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} ({g.Count()})").ToList();
        return connues.Count == 0 ? "" : $"{Mots.Accorder(connues.Count, "Cause")} : {string.Join(", ", connues)}";
    }

    private string Avant(DateTime debut) => compter(debut.Date.AddDays(-Habitude), debut.Date) switch
    {
        null => "",
        0 => $"Aucune dans les {Habitude} jours d'avant",
        { } n => $"{Mots.Nombre(n, "coupure")} en tout dans les {Habitude} jours d'avant",
    };

    private static string Phrase(params string[] phrases) => string.Concat(phrases.Where(p => p.Length > 0).Select(p => $"{p}. ")).TrimEnd();

    /// <summary>La cause la plus longue parmi ce que l'antenne a noté pendant la coupure. Windows s'en aperçoit avec un peu de retard, d'où la marge.</summary>
    /// <param name="notees">Nul si l'antenne, pourtant connue, ne répond plus.</param>
    internal static string CauseParmi(IReadOnlyList<CoupureAntenne>? notees, DateTime debut, DateTime fin) =>
        notees is null ? "antenne injoignable, donc son câble, son alimentation ou le routeur" : notees.Where(c => c.Cause.Length > 0 && c.Debut < fin && c.Debut + c.Duree > debut - Retard)
            .GroupBy(c => c.Cause).MaxBy(g => g.Sum(c => c.Duree.Ticks))?.Key ?? "";

    private static readonly TimeSpan Retard = TimeSpan.FromSeconds(30);
}

/// <summary>
/// Une antenne Starlink que le vent, un choc ou quelqu'un a déplacée. Elle-même n'en dit rien tant que son mât ne
/// penche pas franchement : Hygie retient donc là où elle vise d'ordinaire, et compare. Une position n'est retenue
/// que si elle est bonne, ou si elle dure : apprendre l'antenne de travers rendrait l'alerte inutile.
/// </summary>
/// <param name="lacher">Appelé quand ce veilleur est coupé : plus rien ne doit alors interroger l'antenne.</param>
public sealed class SondeAntenne(Contexte contexte, Func<EtatAntenne?> lire, Action? lacher = null) : Sonde
{
    internal static readonly TimeSpan Confirmation = TimeSpan.FromMinutes(2), Installee = TimeSpan.FromMinutes(10), Adoptee = TimeSpan.FromDays(3), SansAntenne = TimeSpan.FromHours(1);

    /// <summary>Écart toléré avec ce que Starlink demande, et tremblement ordinaire de la mesure, en degrés.</summary>
    private const double Acceptable = 10, Tremblement = 2;

    internal sealed record Memoire
    {
        public Orientation? Reference { get; init; }
        public Orientation? Actuelle { get; init; }
        public DateTime Depuis { get; init; }
        public bool Deplacee { get; init; }
        public bool MalOrienteeDite { get; init; }
        public List<string> Alertes { get; init; } = [];
    }

    private Memoire? _memoire;
    private bool _connue;
    private DateTime _prochaine;
    private int _sansReponse;
    private DateTime? _hors;

    public override IEnumerable<Vu> Observer(DateTime maintenant)
    {
        if (_memoire is null)
        {
            var gardee = contexte.Charger<Memoire>();
            _connue = gardee is not null;
            _memoire = gardee ?? new();
        }
        if (maintenant < _prochaine)
            return [];
        if (lire() is not { } etat)
        {
            // Jamais vue, ou muette depuis une heure : inutile d'insister à chaque minute.
            if (!_connue || ++_sansReponse > 60)
                _prochaine = maintenant + SansAntenne;
            _hors = null;
            return [];
        }
        bool premiere = !_connue;
        (_connue, _sansReponse) = (true, 0);
        var avant = _memoire;
        var vus = etat.Alertes.Except(_memoire.Alertes).Select(a => new Vu(Gravite.Attention, $"Antenne Starlink : {a}", "C'est elle qui le signale.")).ToList();
        _memoire = _memoire with { Alertes = etat.Alertes.SequenceEqual(_memoire.Alertes) ? _memoire.Alertes : [.. etat.Alertes] };
        // Motorisée, elle bouge d'elle-même ; perdue, elle ne sait pas où elle vise.
        if (etat is { Motorisee: false, Fiable: true } && Comparer(etat, maintenant) is { } vu)
            vus.Add(vu);
        // Dès la première réponse, même sans rien à retenir : c'est à ce fichier qu'Hygie sait qu'il y a une antenne ici.
        if (premiere || _memoire != avant)
            contexte.Garder(_memoire);
        return vus;
    }

    private Vu? Comparer(EtatAntenne etat, DateTime maintenant)
    {
        var vise = etat.Vise;
        if (_memoire!.Actuelle is not { } actuelle || vise.Ecart(actuelle) > Tremblement)
            _memoire = _memoire with { Actuelle = vise, Depuis = maintenant };
        var immobile = maintenant - _memoire.Depuis;
        double? manque = etat.Voulue?.Ecart(vise);
        bool bonne = manque is null or <= Acceptable, retenir = bonne ? immobile >= Installee : immobile >= Adoptee;

        if (_memoire.Reference is not { } reference)
        {
            if (retenir)
                return Retenir(vise, "Position de l'antenne Starlink retenue", bonne);
            if (bonne || _memoire.MalOrienteeDite || immobile < Confirmation)
                return null;
            _memoire = _memoire with { MalOrienteeDite = true };
            return new(Gravite.Attention, $"Antenne Starlink mal orientée : {manque:N0}° d'écart", $"{Remede(vise, etat.Voulue!)} Sa position ne sera retenue qu'une fois remise.");
        }

        double ecart = vise.Ecart(reference);
        if (ecart <= contexte.Seuil)
        {
            _hors = null;
            if (!_memoire.Deplacee)
                return null;
            _memoire = _memoire with { Deplacee = false };
            return new(Gravite.Information, "L'antenne Starlink a retrouvé sa place");
        }
        if (_memoire.Deplacee)
            return retenir ? Retenir(vise, "Nouvelle position de l'antenne Starlink retenue", bonne) : null;
        _hors ??= maintenant;
        if (maintenant - _hors < Confirmation)
            return null;
        _hors = null;
        _memoire = _memoire with { Deplacee = true };
        if (manque < etat.Voulue?.Ecart(reference))
            return new(Gravite.Information, $"L'antenne Starlink a tourné de {ecart:N0}°", "Elle vise maintenant plus près de la bonne direction.");
        return bonne
            ? new(Gravite.Attention, $"L'antenne Starlink a bougé de {ecart:N0}°", "Elle vise encore à peu près où il faut. Vérifie sa fixation.")
            : new(Gravite.Alerte, $"L'antenne Starlink a bougé de {ecart:N0}°", $"Le vent, un choc, ou quelqu'un. {Remede(vise, etat.Voulue!)}");
    }

    private Vu Retenir(Orientation vise, string titre, bool bonne)
    {
        _memoire = _memoire! with { Reference = vise, Deplacee = false, MalOrienteeDite = false };
        return new(Gravite.Information, titre, bonne ? $"Hygie préviendra si elle s'en écarte de plus de {contexte.Seuil}°."
            : "Elle n'est pas dans la direction que Starlink demande, mais elle n'a pas bougé depuis trois jours.");
    }

    public override void Dispose() => lacher?.Invoke();

    /// <summary>Le geste à faire, tel qu'on le ferait au pied du mât.</summary>
    internal static string Remede(Orientation vise, Orientation voulue)
    {
        var gestes = new List<string>();
        double tourner = vise.Rotation(voulue), lever = voulue.Hauteur - vise.Hauteur;
        // Presque à la verticale, tourner ne change rien.
        if (Math.Abs(tourner) >= 5 && Math.Max(vise.Hauteur, voulue.Hauteur) < 85)
            gestes.Add($"la tourner d'environ {Math.Abs(tourner):N0}° dans le sens {(tourner > 0 ? "" : "inverse ")}des aiguilles d'une montre, vue du dessus");
        if (Math.Abs(lever) >= 3)
            gestes.Add($"la faire viser {Math.Abs(lever):N0}° plus {(lever > 0 ? "haut" : "bas")}");
        return gestes.Count == 0 ? "" : $"Pour la remettre : {string.Join(", et ", gestes)}. Attends que le vent tombe.";
    }
}
