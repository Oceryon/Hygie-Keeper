using System.Collections.Concurrent;
using Hygie.Coeur.Protection;
using Hygie.Coeur.Suggestions;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Supervision;

/// <summary>Un lecteur qui perd beaucoup de place en une heure : le moment d'arrêter ce qui le remplit.</summary>
public sealed class SondeChuteDePlace(Contexte contexte, Func<IReadOnlyDictionary<string, long>>? libre = null) : Sonde
{
    private readonly Func<IReadOnlyDictionary<string, long>> _libre = libre ?? Libre;
    private readonly Queue<(DateTime Quand, IReadOnlyDictionary<string, long> Libre)> _releves = new();

    public override IEnumerable<Vu> Observer(DateTime maintenant)
    {
        var actuel = _libre();
        while (_releves.Count > 0 && maintenant - _releves.Peek().Quand > TimeSpan.FromHours(1))
            _releves.Dequeue();
        var vus = new List<Vu>();
        foreach (var (lecteur, libre) in actuel)
        {
            long avant = _releves.Select(r => r.Libre.GetValueOrDefault(lecteur)).DefaultIfEmpty(0).Max();
            if (avant - libre >= (long)contexte.Seuil << 30)
                vus.Add(new Vu(Gravite.Attention, $"{lecteur} a perdu {FormatTaille.Texte(avant - libre)} en moins d'une heure", $"{FormatTaille.Texte(libre)} libres. La page Espace disque dit où c'est passé.", lecteur + "\\"));
        }
        // Dit une fois, on repart de là : la suite devra franchir le seuil à nouveau.
        if (vus.Count > 0)
            _releves.Clear();
        _releves.Enqueue((maintenant, actuel));
        return vus;
    }

    private static Dictionary<string, long> Libre()
    {
        var liste = new Dictionary<string, long>();
        foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed))
            try { if (d.IsReady) liste[d.Name.TrimEnd('\\')] = d.AvailableFreeSpace; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return liste;
    }
}

/// <summary>Un disque presque plein se rappelle une fois par jour, pas à chaque passage.</summary>
public sealed class SondeDisquePlein(Contexte contexte) : Sonde
{
    private readonly Dictionary<string, DateTime> _dits = [];

    public override IEnumerable<Vu> Observer(DateTime maintenant)
    {
        foreach (var d in DisquesPleins.Chercher(contexte.Seuil))
            if (_dits.GetValueOrDefault(d.Nom) < maintenant.Date)
            {
                _dits[d.Nom] = maintenant.Date;
                yield return new Vu(Gravite.Alerte, $"{d.Nom} est presque plein", $"{FormatTaille.Texte(d.Libre)} libres sur {FormatTaille.Texte(d.Total)}.", d.Nom + "\\");
            }
    }
}

/// <summary>
/// Un programme dont la mémoire ne redescend jamais : son minimum de chaque heure monte, quatre heures de suite.
/// Le minimum, et pas la moyenne : un programme qui travaille monte et redescend, une fuite ne redescend pas.
/// </summary>
public sealed class SondeFuite(Contexte contexte, Func<IReadOnlyList<ProcessusVu>> lire) : Sonde
{
    private const int Heures = 4;
    private readonly Dictionary<(int, long), List<long>> _minimums = [];
    private readonly HashSet<(int, long)> _dits = [];
    private DateTime _heure;

    public override IEnumerable<Vu> Observer(DateTime maintenant)
    {
        var processus = lire();
        bool nouvelleHeure = maintenant - _heure >= TimeSpan.FromHours(1);
        if (nouvelleHeure)
            _heure = maintenant;
        var vivants = processus.Select(p => (p.Id, p.Creation)).ToHashSet();
        foreach (var mort in _minimums.Keys.Where(k => !vivants.Contains(k)).ToList())
            _minimums.Remove(mort);
        var vus = new List<Vu>();
        foreach (var p in processus)
        {
            var cle = (p.Id, p.Creation);
            if (!_minimums.TryGetValue(cle, out var minimums))
                _minimums[cle] = minimums = [p.MemoirePrivee];
            else if (nouvelleHeure)
            {
                long hausse = minimums[^1] - minimums[0];
                if (minimums.Count == Heures + 1 && minimums.Zip(minimums.Skip(1)).All(x => x.Second > x.First) && hausse >= (long)contexte.Seuil << 20 && _dits.Add(cle))
                    vus.Add(new Vu(Gravite.Attention, $"La mémoire de {p.Nom} ne fait que monter", $"{FormatTaille.Texte(hausse)} de plus en {Heures} heures, {FormatTaille.Texte(p.MemoirePrivee)} maintenant. Le relancer la rend.", Processus.Chemin(p.Id)));
                minimums.Add(p.MemoirePrivee);
                if (minimums.Count > Heures + 1)
                    minimums.RemoveAt(0);
            }
            else
                minimums[^1] = Math.Min(minimums[^1], p.MemoirePrivee);
        }
        return vus;
    }
}

/// <summary>Internet perdu, puis revenu, avec la durée. Dit au retour : pendant la coupure, une seule ligne suffit.</summary>
public sealed class SondeConnexion(Func<bool> connecte) : Sonde
{
    private bool? _avant;
    private DateTime _perdu;

    public override IEnumerable<Vu> Observer(DateTime maintenant)
    {
        bool actuel = connecte(), changement = _avant is not null && _avant != actuel;
        _avant = actuel;
        if (!changement)
            return [];
        if (!actuel)
        {
            _perdu = maintenant;
            return [new Vu(Gravite.Attention, "Connexion Internet perdue")];
        }
        return [new Vu(Gravite.Information, "Connexion Internet revenue", $"Coupure de {Duree(maintenant - _perdu)}.")];
    }

    internal static string Duree(TimeSpan d) => d.TotalMinutes < 1 ? $"{d.Seconds} s" : d.TotalHours < 1 ? $"{d.Minutes} min" : $"{(int)d.TotalHours} h {d.Minutes:00}";
}

/// <summary>Temps passé avec chaque programme au premier plan : son nom seulement, jamais le titre de la fenêtre. Un bilan par jour.</summary>
public sealed class SondeUsage(Contexte contexte, TimeSpan periode, Func<string?> premierPlan) : Sonde
{
    internal sealed record Journee(DateTime Jour, Dictionary<string, double> Minutes);

    private Journee? _journee;

    public override IEnumerable<Vu> Observer(DateTime maintenant)
    {
        _journee ??= contexte.Charger<Journee>() ?? new(maintenant.Date, []);
        var vus = new List<Vu>();
        if (_journee.Jour != maintenant.Date)
        {
            var haut = _journee.Minutes.Where(m => m.Value >= 1).OrderByDescending(m => m.Value).ToList();
            if (haut.Count > 0)
                vus.Add(new Vu(Gravite.Information, $"Temps d'écran du {_journee.Jour:dd/MM} : {SondeConnexion.Duree(TimeSpan.FromMinutes(haut.Sum(m => m.Value)))}",
                    string.Join(", ", haut.Take(8).Select(m => $"{m.Key} {SondeConnexion.Duree(TimeSpan.FromMinutes(m.Value))}")) + "."));
            _journee = new(maintenant.Date, []);
        }
        if (premierPlan() is { } nom)
            _journee.Minutes[nom] = _journee.Minutes.GetValueOrDefault(nom) + periode.TotalMinutes;
        contexte.Garder(_journee);
        return vus;
    }
}

/// <summary>Appareils branchés et débranchés ; un appareil jamais vu se distingue des habitués.</summary>
public sealed class SondeAppareils(Contexte contexte, Func<IReadOnlyDictionary<string, string>> lire) : Sonde
{
    internal sealed record Parc(Dictionary<string, string> Presents, HashSet<string> Connus);

    private Parc? _parc;

    public override IEnumerable<Vu> Observer(DateTime maintenant)
    {
        var actuel = new Dictionary<string, string>(lire(), StringComparer.OrdinalIgnoreCase);
        _parc ??= contexte.Charger<Parc>();
        if (_parc is null)
        {
            _parc = new(actuel, [.. actuel.Keys]);
            contexte.Garder(_parc);
            return [];
        }
        // Une clé USB apparaît deux fois (la prise et le stockage) : une ligne par nom suffit.
        var arrives = actuel.Where(a => !_parc.Presents.ContainsKey(a.Key)).ToList();
        var partis = _parc.Presents.Where(a => !actuel.ContainsKey(a.Key)).ToList();
        if (arrives.Count == 0 && partis.Count == 0)
            return [];
        var vus = arrives.GroupBy(a => a.Value).Select(g => g.Any(a => !_parc.Connus.Contains(a.Key))
                ? new Vu(Gravite.Attention, $"Nouvel appareil : {g.Key}", "Jamais vu sur ce PC depuis que la supervision tourne.")
                : new Vu(Gravite.Information, $"{g.Key} branché"))
            .Concat(partis.Select(p => p.Value).Distinct().Select(n => new Vu(Gravite.Information, $"{n} débranché"))).ToList();
        _parc = new(actuel, [.. _parc.Connus, .. actuel.Keys]);
        contexte.Garder(_parc);
        return vus;
    }
}

/// <summary>
/// Écoute des dossiers par le mécanisme de Windows, sans les relire. Tout ce qui arrive pendant une page discrète
/// (Broyeur, Dossiers protégés) ou dans un dossier protégé est ignoré : ces noms-là ne doivent rester nulle part.
/// </summary>
public abstract class SondeDossiers(bool recursif) : Sonde
{
    private readonly Dictionary<string, FileSystemWatcher> _ecoutes = new(StringComparer.OrdinalIgnoreCase);

    protected abstract void Recevoir(WatcherChangeTypes nature, string chemin, string? ancien);

    /// <summary>Accorde les écoutes à la liste voulue ; un dossier absent (disque débranché) sera retenté.</summary>
    protected void Ecouter(IEnumerable<string> dossiers)
    {
        var voulus = dossiers.Where(d => d.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var retire in _ecoutes.Keys.Where(d => !voulus.Contains(d)).ToList())
            Lacher(retire);
        foreach (var dossier in voulus.Where(d => !_ecoutes.ContainsKey(d) && Directory.Exists(d)))
        {
            var ecoute = new FileSystemWatcher(dossier) { IncludeSubdirectories = recursif, InternalBufferSize = 64 << 10, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite };
            ecoute.Created += (_, e) => Trier(e.ChangeType, e.FullPath, null);
            ecoute.Changed += (_, e) => Trier(e.ChangeType, e.FullPath, null);
            ecoute.Deleted += (_, e) => Trier(e.ChangeType, e.FullPath, null);
            ecoute.Renamed += (_, e) => Trier(e.ChangeType, e.FullPath, e.OldFullPath);
            // Dossier disparu ou file débordée : on abandonne l'écoute, le prochain passage la recrée.
            ecoute.Error += (_, _) => Perdue(dossier);
            // Refusée par Windows, l'écoute n'est pas retenue : elle sera retentée au prochain passage.
            try { ecoute.EnableRaisingEvents = true; }
            catch { ecoute.Dispose(); throw; }
            _ecoutes[dossier] = ecoute;
        }
        while (_perdues.TryDequeue(out var perdue))
            Lacher(perdue);
    }

    private readonly ConcurrentQueue<string> _perdues = new();

    private void Perdue(string dossier) => _perdues.Enqueue(dossier);

    private void Trier(WatcherChangeTypes nature, string chemin, string? ancien)
    {
        if (!Suivi.Discret)
            Recevoir(nature, chemin, ancien);
    }

    private void Lacher(string dossier)
    {
        if (_ecoutes.Remove(dossier, out var ecoute))
            ecoute.Dispose();
    }

    internal static IReadOnlyList<string> Proteges() =>
        new GestionnaireProtection(GestionnaireProtection.FichierParDefaut).Dossiers.Select(d => d.Chemin).ToList();

    /// <summary>Vrai si le chemin est dans un dossier protégé par l'application.</summary>
    internal static Func<string, bool> Protege()
    {
        var proteges = Proteges();
        return chemin => proteges.Any(p => Chemins.Egaux(chemin, p) || Chemins.EstDans(chemin, p));
    }

    public override void Dispose()
    {
        foreach (var dossier in _ecoutes.Keys.ToList())
            Lacher(dossier);
    }
}

/// <summary>Des centaines de fichiers personnels touchés en une minute : la signature d'un rançongiciel, ou d'un grand rangement.</summary>
public sealed class SondeRafale(Contexte contexte, IReadOnlyList<string> dossiers) : SondeDossiers(recursif: true)
{
    private ConcurrentDictionary<string, byte> _touches = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _minute, _dit;

    protected override void Recevoir(WatcherChangeTypes nature, string chemin, string? ancien)
    {
        if (nature != WatcherChangeTypes.Created && _touches.Count < 100_000)
            _touches.TryAdd(ancien ?? chemin, 0);
    }

    public override IEnumerable<Vu> Observer(DateTime maintenant)
    {
        Ecouter(dossiers);
        if (maintenant - _minute < TimeSpan.FromMinutes(1) && _touches.Count < contexte.Seuil)
            return [];
        _minute = maintenant;
        var touches = Interlocked.Exchange(ref _touches, new(StringComparer.OrdinalIgnoreCase));
        if (touches.Count < contexte.Seuil || maintenant - _dit < TimeSpan.FromMinutes(30))
            return [];
        _dit = maintenant;
        var ou = dossiers.Select(d => (Dossier: d, Nombre: touches.Keys.Count(t => Chemins.EstDans(t, d)))).MaxBy(x => x.Nombre);
        return [new Vu(Gravite.Alerte, $"{touches.Count} fichiers modifiés, renommés ou supprimés en une minute", $"Surtout dans {ou.Dossier}. Si ce n'est pas toi, débranche le réseau et éteins le PC : un rançongiciel agit ainsi.", ou.Dossier)];
    }
}

/// <summary>Ce qui arrive dans Téléchargements, une fois complet.</summary>
public sealed class SondeTelechargements(Func<string> dossier) : SondeDossiers(recursif: false)
{
    private static readonly string[] Provisoires = [".crdownload", ".part", ".partial", ".tmp", ".opdownload", ".download"];
    private static readonly string[] Executables = [".exe", ".msi", ".msix", ".bat", ".cmd", ".ps1", ".vbs", ".js", ".scr", ".lnk", ".iso", ".jar"];
    private readonly ConcurrentDictionary<string, long> _attendus = new(StringComparer.OrdinalIgnoreCase);

    protected override void Recevoir(WatcherChangeTypes nature, string chemin, string? ancien)
    {
        if (ancien is not null)
            _attendus.TryRemove(ancien, out _);
        // Renommer un fichier déjà là n'est pas le télécharger.
        if (nature == WatcherChangeTypes.Created || nature == WatcherChangeTypes.Renamed && ancien is not null && EstProvisoire(ancien))
            _attendus.TryAdd(chemin, -1);
    }

    internal static bool EstProvisoire(string chemin) => Provisoires.Contains(Path.GetExtension(chemin), StringComparer.OrdinalIgnoreCase);

    public override IEnumerable<Vu> Observer(DateTime maintenant)
    {
        Ecouter([dossier()]);
        if (_attendus.IsEmpty)
            return [];
        var protege = Protege();
        var vus = new List<Vu>();
        foreach (var (chemin, avant) in _attendus.ToList())
        {
            var fichier = new FileInfo(chemin);
            if (!fichier.Exists || protege(chemin))
                _attendus.TryRemove(chemin, out _);
            else if (!EstProvisoire(chemin) && fichier.Length > 0 && fichier.Length == avant && _attendus.TryRemove(chemin, out _))
                vus.Add(Executables.Contains(fichier.Extension, StringComparer.OrdinalIgnoreCase)
                    ? new Vu(Gravite.Attention, $"Programme téléchargé : {fichier.Name}", $"{FormatTaille.Texte(fichier.Length)}. À n'ouvrir que si tu sais d'où il vient.", chemin)
                    : new Vu(Gravite.Information, $"Téléchargé : {fichier.Name}", FormatTaille.Texte(fichier.Length), chemin));
            else
                _attendus.TryUpdate(chemin, fichier.Length, avant);
        }
        return vus;
    }
}

/// <summary>Tout ce qui bouge dans les dossiers choisis par l'utilisateur.</summary>
public sealed class SondeDossiersChoisis(Contexte contexte) : SondeDossiers(recursif: true)
{
    private const int Detail = 20;
    private readonly ConcurrentQueue<(WatcherChangeTypes Nature, string Chemin, string? Ancien)> _recus = new();

    protected override void Recevoir(WatcherChangeTypes nature, string chemin, string? ancien)
    {
        if (_recus.Count < 10_000)
            _recus.Enqueue((nature, chemin, ancien));
    }

    public override IEnumerable<Vu> Observer(DateTime maintenant)
    {
        Ecouter(contexte.DossiersChoisis);
        if (_recus.IsEmpty)
            return [];
        var protege = Protege();
        var recus = new List<(WatcherChangeTypes Nature, string Chemin, string? Ancien)>();
        while (_recus.TryDequeue(out var r))
            // Un dossier « modifié » ne dit que ce que son contenu a déjà dit.
            if (!protege(r.Chemin) && !(r.Nature == WatcherChangeTypes.Changed && Directory.Exists(r.Chemin)))
                recus.Add(r);
        // Créer un fichier le modifie aussitôt, plusieurs fois : un seul fait par fichier.
        var faits = recus.GroupBy(r => r.Chemin, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.Last().Nature == WatcherChangeTypes.Changed ? g.First() : g.Last()).ToList();
        if (faits.Count > Detail)
            return [new Vu(Gravite.Attention, $"{faits.Count} fichiers touchés dans tes dossiers surveillés",
                string.Join(", ", faits.GroupBy(f => Verbe(f.Nature)).Select(g => Mots.Nombre(g.Count(), g.Key))) + ".", Path.GetDirectoryName(faits[0].Chemin))];
        return faits.Select(f => new Vu(Gravite.Attention, $"{Path.GetFileName(f.Chemin)} {Verbe(f.Nature)}",
            f.Ancien is null ? Path.GetDirectoryName(f.Chemin) ?? "" : $"Avant : {Path.GetFileName(f.Ancien)}. {Path.GetDirectoryName(f.Chemin)}", f.Chemin)).ToList();
    }

    private static string Verbe(WatcherChangeTypes nature) => nature switch
    {
        WatcherChangeTypes.Created => "créé",
        WatcherChangeTypes.Deleted => "supprimé",
        WatcherChangeTypes.Renamed => "renommé",
        _ => "modifié",
    };
}
