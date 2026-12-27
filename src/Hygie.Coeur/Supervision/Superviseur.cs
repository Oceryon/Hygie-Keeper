using System.Diagnostics;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Supervision;

/// <param name="Panne">Pourquoi le dernier passage a échoué ; nul s'il s'est bien passé.</param>
public sealed record EtatVeilleur(DateTime Dernier, string? Panne, double DureeMs);

/// <summary>
/// Fait passer chaque veilleur actif à son rythme, dans un seul fil de faible priorité. Un veilleur qui échoue
/// n'arrête pas les autres : il est signalé, et repasse de moins en moins souvent.
/// </summary>
public sealed class Superviseur(IReadOnlyList<Veilleur> catalogue, JournalSupervision journal, Func<IReadOnlyList<string>>? proteges = null) : IDisposable
{
    private static readonly TimeSpan Pas = TimeSpan.FromSeconds(5);
    private const int EnMasse = 20;
    private static readonly TimeSpan Relecture = TimeSpan.FromMinutes(1);

    private sealed class Poste(Veilleur veilleur, Sonde sonde, DateTime prochain)
    {
        public Veilleur Veilleur => veilleur;
        public Sonde Sonde => sonde;
        public DateTime Prochain { get; set; } = prochain;
        public int Echecs { get; set; }
    }

    private readonly Lock _verrou = new();
    private readonly Dictionary<string, Poste> _postes = [];
    private readonly Dictionary<string, EtatVeilleur> _etats = [];
    private readonly MesuresCommunes _mesures = new();
    private readonly ManualResetEvent _arret = new(false);
    private volatile Preferences _preferences = new() { SupervisionActive = false };
    private Thread? _fil;
    private DateTime _menage, _tour;

    public IReadOnlyList<Veilleur> Catalogue => catalogue;
    public JournalSupervision Journal => journal;

    /// <summary>Levé dans le fil du superviseur, avec les seuls événements à montrer en notification.</summary>
    public event Action<Veilleur, IReadOnlyList<Evenement>>? Prevenir;

    /// <summary>Levé dans le fil du superviseur quand le journal s'allonge.</summary>
    public event Action? Arrivee;

    public EtatVeilleur? Etat(string id)
    {
        lock (_etats)
            return _etats.GetValueOrDefault(id);
    }

    /// <summary>
    /// Suit les réglages. Les veilleurs se lancent et s'arrêtent au tour suivant, dans le fil du superviseur :
    /// une case cochée ne fait jamais attendre la fenêtre.
    /// </summary>
    public void Appliquer(Preferences preferences) => _preferences = preferences;

    private void Ajuster(DateTime maintenant)
    {
        var preferences = _preferences;
        int rang = 0;
        foreach (var v in catalogue)
        {
            bool voulu = preferences.SupervisionActive && v.Reglage(preferences).Actif && (!v.NecessiteAdmin || Privileges.EstAdministrateur());
            if (voulu && !_postes.ContainsKey(v.Id))
            {
                // Les premiers passages s'étalent, pour ne pas peser sur l'ouverture.
                try { _postes[v.Id] = new Poste(v, v.Creer(Contexte(v)), maintenant + TimeSpan.FromSeconds(1.5 * rang++)); }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    _postes[v.Id] = new Poste(v, new SondeMuette(), DateTime.MaxValue);
                    Noter(v, maintenant, e.Message.Trim(), 0);
                }
            }
            else if (!voulu && _postes.Remove(v.Id, out var poste))
            {
                poste.Sonde.Dispose();
                // La supervision entière en pause garde ses repères ; un veilleur coupé les perd.
                if (preferences.SupervisionActive)
                    Contexte(v).Oublier();
                lock (_etats)
                    _etats.Remove(v.Id);
            }
        }
    }

    private Contexte Contexte(Veilleur v) =>
        new(Path.Combine(journal.Dossier, "reperes"), v.Id, () => v.Reglage(_preferences).Seuil, _mesures, () => _preferences.DossiersSurveilles);

    public void Demarrer()
    {
        if (_fil is not null)
            return;
        _fil = new Thread(Boucle) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Supervision" };
        _fil.Start();
    }

    private void Boucle()
    {
        do
        {
            try { Passer(DateTime.Now); }
            catch (Exception e) when (e is not OutOfMemoryException) { Suivi.NoterErreur("supervision", e); }
        }
        while (!_arret.WaitOne(Pas));
    }

    /// <summary>Un tour : les veilleurs dont l'heure est venue.</summary>
    internal void Passer(DateTime maintenant)
    {
        lock (_verrou)
        {
            // L'heure d'hiver ou une remise à l'heure recule l'horloge : sans cela, chacun attendrait qu'elle revienne.
            if (maintenant < _tour)
                foreach (var poste in _postes.Values.Where(p => p.Prochain < DateTime.MaxValue))
                    poste.Prochain = maintenant;
            _tour = maintenant;
            Ajuster(maintenant);
            foreach (var poste in _postes.Values.Where(p => p.Prochain <= maintenant).ToList())
            {
                if (_arret.WaitOne(0))
                    return;
                Observer(poste, maintenant);
            }
            if (maintenant - _menage > TimeSpan.FromHours(12))
            {
                _menage = maintenant;
                journal.Oublier(maintenant.AddDays(-_preferences.JoursSupervision));
            }
        }
    }

    private void Observer(Poste poste, DateTime maintenant)
    {
        var v = poste.Veilleur;
        long depart = Stopwatch.GetTimestamp();
        IReadOnlyList<Evenement> vus = [];
        try
        {
            vus = poste.Sonde.Observer(maintenant).Select(x => new Evenement(x.Date ?? maintenant, v.Id, x.Gravite, x.Titre, x.Detail, x.Chemin)).ToList();
            // Quel que soit le veilleur, rien de ce qui touche un dossier protégé ne s'écrit ni ne se notifie.
            if (vus.Count > 0 && (proteges ?? SondeDossiers.Proteges)() is { Count: > 0 } caches)
                vus = vus.Where(e => !JournalSupervision.Nomme(e, caches)).ToList();
            // Une grande mise à jour de Windows change cent services à la fois : une ligne la dit mieux que cent.
            if (poste.Sonde is SondeEtat && vus.Count > EnMasse)
                vus = [new Evenement(maintenant, v.Id, vus.Max(x => x.Gravite), $"{v.Nom} : {vus.Count} changements d'un coup",
                    $"Souvent une mise à jour de Windows. {string.Join(" ; ", vus.OrderByDescending(x => x.Gravite).Take(8).Select(x => x.Titre))}…")];
            journal.Ajouter(vus);
            poste.Echecs = 0;
            Noter(v, maintenant, null, Stopwatch.GetElapsedTime(depart).TotalMilliseconds);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // Tout est attrapé exprès : une sonde lit Windows par dix chemins différents, aucune ne doit arrêter la ronde.
            poste.Echecs++;
            Noter(v, maintenant, e.Message.Trim(), Stopwatch.GetElapsedTime(depart).TotalMilliseconds);
            Suivi.Noter("supervision", $"{v.Id} en échec : {e.GetType().Name}, {e.Message}", Suivi.Absorbee);
        }
        if (Stopwatch.GetElapsedTime(depart).TotalSeconds > 2)
            Suivi.NoterDuree("supervision", v.Id, depart, 2);
        var attente = poste.Sonde.ARelire && v.Periode > Relecture ? Relecture : v.Periode;
        poste.Prochain = maintenant + attente * Math.Pow(2, Math.Min(poste.Echecs, 6));
        if (vus.Count == 0)
            return;
        Arrivee?.Invoke();
        if (_preferences.NotificationsSupervision && v.Reglage(_preferences).Notifier
            && vus.Where(x => x.Gravite != Gravite.Information).ToList() is { Count: > 0 } aDire)
            Prevenir?.Invoke(v, aDire);
    }

    private void Noter(Veilleur v, DateTime maintenant, string? panne, double duree)
    {
        lock (_etats)
            _etats[v.Id] = new EtatVeilleur(maintenant, panne, duree);
    }

    public void Dispose()
    {
        _arret.Set();
        // Une sonde peut attendre Windows : on ne retient pas la fermeture pour elle, le fil est d'arrière-plan.
        if (_fil?.Join(TimeSpan.FromSeconds(2)) == false)
            return;
        foreach (var p in _postes.Values)
            p.Sonde.Dispose();
        _postes.Clear();
        _mesures.Dispose();
    }

    /// <summary>Tient la place d'un veilleur que ce PC ne permet pas (pas de carte graphique mesurable…).</summary>
    private sealed class SondeMuette : Sonde
    {
        public override IEnumerable<Vu> Observer(DateTime maintenant) => [];
    }
}

/// <summary>Quelques notifications par heure, pas davantage : la suivante renvoie à la page, puis c'est le silence.</summary>
public sealed class Retenue(int parHeure = 6)
{
    private readonly Queue<DateTime> _envois = new();

    /// <returns>Vrai pour envoyer, nul pour envoyer le renvoi à la page, faux pour se taire.</returns>
    public bool? Demander(DateTime maintenant)
    {
        while (_envois.Count > 0 && (maintenant - _envois.Peek() > TimeSpan.FromHours(1) || _envois.Peek() > maintenant))
            _envois.Dequeue();
        if (_envois.Count > parHeure)
            return false;
        _envois.Enqueue(maintenant);
        return _envois.Count <= parHeure ? true : null;
    }
}
