using System.IO;
using System.Windows.Input;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed class SujetAideVM(string id, string texte)
{
    public string Id => id;
    public string Texte => texte;

    public override string ToString() => Langue.T(texte);
}

/// <summary>Un geste proposé à ce PC : un gros bouton qui ouvre la bonne page, et une case à cocher une fois fait.</summary>
public sealed class GesteVM(GesteAide geste, bool fait, Action<string, bool> cocher) : ObservableObject
{
    private bool _fait = fait;

    public string Titre => geste.Titre;
    public string Detail => geste.Detail;
    public bool AOuvrir => geste.Lieu.Length > 0;
    public ICommand OuvrirCommande { get; } = new Commande(() => FenetrePrincipaleVM.Courante?.Aller(geste.Lieu));

    public bool Fait
    {
        get => _fait;
        set
        {
            if (Changer(ref _fait, value))
                cocher(geste.Id, value);
        }
    }

    public override string ToString() => $"{Titre}. {Detail}";
}

/// <summary>Côté de celui qui a besoin d'aide : dire ce qui ne va pas, puis suivre les gestes qu'on lui propose.</summary>
public sealed class AideRecueVM : ObservableObject
{
    private ReglageFamille? _reglage;
    private ProposAide? _propos;
    private IReadOnlyList<GesteVM> _gestes = [];
    private SujetAideVM _sujet;
    private string _message = "";
    private bool _occupe;

    public IReadOnlyList<SujetAideVM> Sujets { get; } = AideFamille.Sujets.Select(s => new SujetAideVM(s.Id, s.Texte)).ToList();
    public SujetAideVM Sujet { get => _sujet; set => Changer(ref _sujet, value ?? Sujets[0]); }
    public IReadOnlyList<GesteVM> Gestes { get => _gestes; private set => Changer(ref _gestes, value); }
    public string Message { get => _message; private set => Changer(ref _message, value); }

    public bool Participe => Demonstration.Active || _reglage is { Participe: true };
    public bool AAppele => _reglage is { Appel.Length: > 0 };
    public bool PeutAppeler => Participe && !AAppele;
    public string Appel => !AAppele ? "" : $"Tu as demandé de l'aide le {_reglage!.AppelLe:dd/MM à HH:mm} : {AideFamille.Dire(_reglage.Appel)}. Les autres PC de la famille le verront dès qu'Hygie y tournera.";
    public bool AGestes => Gestes.Count > 0;
    public string De => _propos is null ? "" : $"{(_propos.De.Length > 0 ? _propos.De : "Un PC de la famille")} te propose, le {_propos.Date:dd/MM à HH:mm} :";

    public ICommand AppelerCommande { get; }
    public ICommand RegleCommande { get; }

    public AideRecueVM()
    {
        _sujet = Sujets[0];
        AppelerCommande = new CommandeAsynchrone(() => AppelerAsync(Sujet.Id), () => !_occupe && PeutAppeler);
        RegleCommande = new CommandeAsynchrone(() => AppelerAsync(""), () => !_occupe && (AAppele || AGestes));
        VeilleFamille.AideChangee += () => _ = LireAsync();
    }

    public void Ouvrir()
    {
        Message = "";
        if (Demonstration.Active)
        {
            _reglage = new() { Dossier = @"\\salon\Partage", Appel = "internet", AppelLe = DateTime.Today.AddHours(9.4) };
            Montrer(Demonstration.GestesProposes(), ["redemarrer"]);
        }
        else
            _ = LireAsync();
    }

    private async Task LireAsync()
    {
        _reglage = Preferences.Lire().Famille;
        Signaler("");
        if (_reglage is not { Participe: true } reglage)
            return;
        try
        {
            var propos = await Task.Run(() => AideFamille.Lire(reglage.Dossier, Environment.MachineName, DateTime.Now));
            Montrer(propos, propos?.Date == reglage.AideDu ? reglage.GestesFaits : []);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Suivi.NoterErreur("famille", e); }
    }

    private void Montrer(ProposAide? propos, IReadOnlyCollection<string> faits)
    {
        _propos = propos;
        Gestes = (propos?.Gestes ?? []).Select(id => AideFamille.Gestes.First(g => g.Id == id)).Select(g => new GesteVM(g, faits.Contains(g.Id), Cocher)).ToList();
        Signaler("");
        CommandManager.InvalidateRequerySuggested();
    }

    private void Cocher(string id, bool fait)
    {
        if (Demonstration.Active || _propos is not { } propos)
            return;
        _reglage = Preferences.Modifier(p =>
        {
            if (p.Famille is not { } f)
                return;
            if (f.AideDu != propos.Date)
                (f.AideDu, f.GestesFaits) = (propos.Date, []);
            f.GestesFaits.Remove(id);
            if (fait)
                f.GestesFaits.Add(id);
        }).Famille;
        _ = Task.Run(VeilleFamille.Deposer);
    }

    /// <param name="sujet">Vide : c'est réglé, l'appel et la réponse se retirent.</param>
    private async Task AppelerAsync(string sujet)
    {
        if (Demonstration.Active || Preferences.Lire().Famille is not { Participe: true } famille)
            return;
        _occupe = true;
        try
        {
            _reglage = Preferences.Modifier(p => (p.Famille!.Appel, p.Famille.AppelLe) = (sujet, sujet.Length > 0 ? DateTime.Now : null)).Famille;
            Message = await Task.Run(() =>
            {
                if (sujet.Length == 0)
                    try { AideFamille.Proposer(famille.Dossier, Environment.MachineName, "", [], DateTime.Now); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return $"La réponse n'a pas pu être retirée : {e.Message}"; }
                return VeilleFamille.Deposer() ?? "";
            });
        }
        finally { _occupe = false; }
        await LireAsync();
    }
}

public sealed class GesteAChoisirVM(GesteAide geste, bool choisi) : ObservableObject
{
    private bool _choisi = choisi;

    public string Id => geste.Id;
    public string Titre => geste.Titre;
    public string Detail => geste.Detail;
    public bool Choisi { get => _choisi; set => Changer(ref _choisi, value); }

    public override string ToString() => Titre;
}

/// <summary>Côté de celui qui aide : pour un PC de la famille, choisir les gestes à lui proposer et voir où il en est.</summary>
public sealed class AideDonneeVM : ObservableObject
{
    private readonly string _dossier, _machine;
    private readonly Func<string> _moi;
    private string _message;
    private bool _ouvert, _occupe;

    public IReadOnlyList<GesteAChoisirVM> Gestes { get; }
    public string Appel { get; }
    public bool AAppel => Appel.Length > 0;
    public string Message { get => _message; private set => Changer(ref _message, value); }
    public bool Ouvert { get => _ouvert; set => Changer(ref _ouvert, value); }
    public ICommand EnvoyerCommande { get; }

    public AideDonneeVM(string dossier, ResumePc pc, ProposAide? propos, Func<string> moi)
    {
        (_dossier, _machine, _moi) = (dossier, pc.Machine, moi);
        bool appelle = pc.Appel.Length > 0 && AideFamille.EstRecent(pc.AppelLe, DateTime.Now);
        Appel = appelle ? $"Demande de l'aide depuis le {pc.AppelLe:dd/MM à HH:mm} : {AideFamille.Dire(pc.Appel)}." : "";
        var choisis = propos?.Gestes ?? (appelle ? AideFamille.Conseilles(pc.Appel) : []);
        Gestes = AideFamille.Gestes.Select(g => new GesteAChoisirVM(g, choisis.Contains(g.Id))).ToList();
        _ouvert = appelle && propos is null;
        _message = propos is null ? "" : Suivre(propos, pc);
        EnvoyerCommande = new CommandeAsynchrone(EnvoyerAsync, () => !_occupe && Gestes.Count(g => g.Choisi) is > 0 and <= AideFamille.GestesMaximum);
    }

    private static string Suivre(ProposAide propos, ResumePc pc)
    {
        int faits = pc.AideDu == propos.Date ? pc.GestesFaits.Count(propos.Gestes.Contains) : 0;
        return $"{Mots.Nombre(propos.Gestes.Count, "geste proposé", "gestes proposés")} le {propos.Date:dd/MM à HH:mm}, {Mots.Nombre(faits, "fait", "faits")}.";
    }

    private async Task EnvoyerAsync()
    {
        if (Demonstration.Active || Produit.DonneesDEssai)
        {
            Message = "Données d'essai : rien n'est envoyé.";
            return;
        }
        var (choisis, moi) = (Gestes.Where(g => g.Choisi).Select(g => g.Id).ToList(), _moi());
        _occupe = true;
        try
        {
            await Task.Run(() => AideFamille.Proposer(_dossier, _machine, moi, choisis, DateTime.Now));
            Message = $"{Mots.Nombre(choisis.Count, "geste proposé", "gestes proposés")}. Ce PC les montrera dès qu'Hygie y tournera.";
            Ouvert = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Message = $"Pas envoyé : {e.Message}"; }
        finally
        {
            _occupe = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }
}
