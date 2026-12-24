using System.Windows.Input;
using Hygie.Coeur.Entretien;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Registre;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed class EcartWindowsVM : ObservableObject
{
    private static readonly GestionnaireReglages Gestionnaire = new(SourcesRegistre.Systeme());
    private readonly Reglage? _reglage;
    private string _detail;
    private bool _remis;

    public string Nom { get; }
    public string Detail { get => _detail; private set => Changer(ref _detail, value); }
    public bool ARemettre => _reglage is not null && !_remis && (Demonstration.Active || !_reglage.NecessiteAdmin || Privileges.EstAdministrateur());
    public ICommand RemettreCommande { get; }

    public EcartWindowsVM(EcartWindows ecart)
    {
        (Nom, _detail) = (ecart.Nom, ecart.Detail);
        _reglage = CatalogueReglages.Tous.FirstOrDefault(r => r.Id == ecart.Reglage);
        if (_reglage is not null && !ARemettre)
            _detail += " Le remettre demande un administrateur.";
        RemettreCommande = new Commande(Remettre);
    }

    private void Remettre()
    {
        if (!Demonstration.Active)
            try { Gestionnaire.Appliquer(_reglage!); }
            catch (Exception e) when (ErreurWindows.Est(e))
            {
                Suivi.NoterErreur("version de Windows", e);
                Detail = $"Refusé par Windows : {e.Message.Trim()}";
                return;
            }
        _remis = true;
        Detail = "Remis en place.";
        Signaler(nameof(ARemettre));
    }

    public override string ToString() => $"{Nom}. {Detail}";
}

public sealed record GroupeEcartsVM(string Nom, string Lien, string Bouton, IReadOnlyList<EcartWindowsVM> Ecarts)
{
    public bool ALien => Lien.Length > 0;
    public ICommand AllerCommande { get; } = new Commande(() => FenetrePrincipaleVM.Courante?.Aller(Lien));

    public override string ToString() => Nom;
}

/// <summary>Onglet « Version de Windows » des mises à jour : préparer le passage à la suivante, puis voir ce qu'elle a changé.</summary>
public sealed class VersionWindowsVM : TravailVM
{
    private readonly Fraicheur _lecture = new();
    private EtatVersion? _etat;
    private IReadOnlyList<EtapeCessionVM> _etapes = [];
    private IReadOnlyList<GroupeEcartsVM> _groupes = [];

    public IReadOnlyList<EtapeCessionVM> Etapes { get => _etapes; private set => Changer(ref _etapes, value); }
    public IReadOnlyList<GroupeEcartsVM> Groupes { get => _groupes; private set => Changer(ref _groupes, value); }
    public ICommand ActualiserCommande { get; }
    public ICommand NoterCommande { get; }
    public ICommand RetourCommande { get; } = new Commande(() => { if (!Demonstration.Active) Lancement.Ouvrir("ms-settings:recovery"); });
    public ICommand WindowsUpdateCommande { get; } = new Commande(() => { if (!Demonstration.Active) Lancement.Ouvrir("ms-settings:windowsupdate"); });

    public string Titre => _etat?.EnPlace is { } w ? $"{w.Complet}, construction {w.Construction}" : "";
    public string Suivie => _etat?.EnPlace.Fin is not { } fin ? "" : fin < DateTime.Now ? $"Microsoft ne corrige plus cette version depuis le {fin:dd/MM/yyyy}." : $"Microsoft la corrige jusqu'au {fin:dd/MM/yyyy}.";
    public string Proposee => _etat is null ? "" : _etat.Propose is { } p ? $"Windows connaît une version plus récente pour ce PC : {p.Nom}." : "Windows n'en connaît pas de plus récente pour ce PC. Voici où tu en es pour la prochaine.";
    public bool AChange => _etat?.Precedente.Length > 0;
    public string Changement => !AChange ? "" : $"Windows est passé de {_etat!.Precedente} à {_etat.EnPlace.Nom}. Comparé à l'état qu'Hygie avait noté le {_etat.NoteLe:dd/MM/yyyy} : "
        + (Groupes.Count == 0 ? "rien de ce qu'elle suit n'a bougé." : $"{Mots.Nombre(_etat.Ecarts.Count, "différence")}. Certaines peuvent venir de toi.");
    public bool PeutRevenir => _etat?.Retour is not null;
    public string Retour => _etat?.Retour is not { } r ? "" : $"Tu peux revenir à la version d'avant jusqu'au {r:dd/MM/yyyy à HH:mm}. Ne vide pas « Windows.old » d'ici là : après, ou sans ce dossier, il faudrait tout réinstaller.";

    public VersionWindowsVM()
    {
        ActualiserCommande = new CommandeAsynchrone(LireAsync, () => !EnCours);
        NoterCommande = new CommandeAsynchrone(NoterAsync, () => !EnCours);
    }

    public void ChargerSiPerime()
    {
        if (Demonstration.Active)
        {
            if (_etat is null)
                Montrer(Demonstration.VersionWindows());
        }
        else if (!EnCours && _lecture.Reprendre())
            _ = LireAsync();
    }

    private Task LireAsync() => Demonstration.Active ? Task.CompletedTask : MenerAsync("version de Windows", "Hygie regarde où en est Windows…", async jeton =>
    {
        Montrer(await Task.Run(() => VersionWindows.Lire(DateTime.Now, jeton), jeton));
        return ("", false);
    });

    /// <summary>L'état d'aujourd'hui devient celui auquel on comparera : les différences montrées sont lues.</summary>
    private async Task NoterAsync()
    {
        if (Demonstration.Active)
            return;
        await MenerAsync("version de Windows", "Hygie note l'état du PC…", async jeton =>
        {
            Montrer(await Task.Run(() =>
            {
                VersionWindows.Noter(DateTime.Now);
                return VersionWindows.Lire(DateTime.Now, jeton);
            }, jeton));
            return ("C'est noté : Hygie comparera à l'état d'aujourd'hui.", false);
        });
    }

    private void Montrer(EtatVersion etat)
    {
        _etat = etat;
        Etapes = VersionWindows.Avant(etat, DateTime.Now).Select((e, i) => new EtapeCessionVM(e, i + 1, false, (_, _) => { })).ToList();
        Groupes = etat.Ecarts.GroupBy(e => e.Genre).Select(g => Grouper(g.Key, g.Select(e => new EcartWindowsVM(e)).ToList())).ToList();
        Signaler("");
        CommandManager.InvalidateRequerySuggested();
    }

    private static GroupeEcartsVM Grouper(GenreEcart genre, IReadOnlyList<EcartWindowsVM> ecarts) => genre switch
    {
        GenreEcart.Materiel => new("Matériel qui ne marche plus", "Mises à jour › Pilotes", "Voir les pilotes", ecarts),
        GenreEcart.Protection => new("Protections à revoir", "Sécurité › Protections", "Voir les protections", ecarts),
        GenreEcart.Reglage => new("Réglages revenus en arrière", "", "", ecarts),
        GenreEcart.Retire => new("Ce qui n'est plus là", "", "", ecarts),
        GenreEcart.Defaut => new("Applications par défaut changées", "", "", ecarts),
        _ => new("Ce qui est apparu", "Programmes › Programmes", "Voir les programmes", ecarts),
    };
}
