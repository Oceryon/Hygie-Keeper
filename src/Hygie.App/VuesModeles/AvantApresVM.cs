using System.IO;
using System.Windows;
using System.Windows.Input;
using Hygie.Coeur.Supervision;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed class AjoutVM : ObservableObject
{
    private readonly Ajout _ajout;
    private readonly LancementAjoute? _lancement;
    private bool _enCours;

    public AjoutVM(Ajout ajout, LancementAjoute? lancement)
    {
        (_ajout, _lancement) = (ajout, lancement);
        GesteCommande = new CommandeAsynchrone(AgirAsync, () => !_enCours && PeutAgir);
    }

    public string Titre => _ajout.Titre;
    public string Detail => _ajout.Detail;
    public bool EstParti => _ajout.Nature == NatureChangement.Disparu;

    /// <summary>Ce qui se lance tout seul et vient d'arriver : la raison d'être de cette page.</summary>
    public bool ARegarder => _ajout.Nature == NatureChangement.Apparu && (_lancement is { Actif: true } || _ajout.Genre is GenreAjout.Accroche or GenreAjout.Certificat);

    public string Etat => _lancement switch
    {
        null => "",
        { Actif: true } => _lancement.EstService ? "Démarre avec Windows" : "Actif",
        _ => _lancement.EstService ? "Attend qu'on l'appelle" : "Coupé",
    };

    public string Geste => _lancement is not null ? (_lancement.Actif ? "Couper" : "Remettre") : EstParti ? "" : _ajout.Genre switch
    {
        GenreAjout.Programme => "Voir",
        GenreAjout.Extension => "Voir",
        GenreAjout.Association => "Changer",
        GenreAjout.Accroche or GenreAjout.Certificat => "Voir",
        _ => "",
    };

    public bool AGeste => Geste.Length > 0;
    private bool PeutAgir => _lancement is not { NecessiteAdmin: true } || Privileges.EstAdministrateur();
    public string Aide => !PeutAgir ? "Demande les droits d'administrateur" : _lancement is { EstService: true, Actif: true } ? "Passe le service en manuel : il démarre encore si un programme le demande." : "";
    public ICommand GesteCommande { get; }

    public override string ToString() => $"{Titre}. {Detail}";

    private async Task AgirAsync()
    {
        if (_lancement is null)
        {
            var fenetre = FenetrePrincipaleVM.Courante;
            switch (_ajout.Genre)
            {
                case GenreAjout.Programme:
                    fenetre?.Aller<ProgrammesVM>().Montrer(_ajout.Nom);
                    break;
                case GenreAjout.Extension:
                    fenetre?.Aller("Programmes › Extensions");
                    break;
                case GenreAjout.Association:
                    Lancement.Ouvrir("ms-settings:defaultapps");
                    break;
                default:
                    fenetre?.Aller("Sécurité › À reconnaître");
                    break;
            }
            return;
        }
        _enCours = true;
        try { await Task.Run(() => _lancement.Changer(!_lancement.Actif)); }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            MessageBox.Show($"Windows a refusé pour « {_ajout.Nom} ».\n\n{e.Message}", "Avant / après", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _enCours = false;
            Signaler("");
            CommandManager.InvalidateRequerySuggested();
        }
    }
}

public sealed record PartieAjoutsVM(string Titre, IReadOnlyList<AjoutVM> Lignes);

/// <summary>Noter l'état du PC avant une installation, puis voir ce qu'elle a vraiment ajouté.</summary>
public sealed class AvantApresVM : ObservableObject
{
    private EtatPc? _avant;
    private bool _occupe;
    private string _resume = "";
    private IReadOnlyList<PartieAjoutsVM> _parties = [];

    public bool Occupe { get => _occupe; private set => Changer(ref _occupe, value); }
    public string Resume { get => _resume; private set => Changer(ref _resume, value); }
    public IReadOnlyList<PartieAjoutsVM> Parties { get => _parties; private set => Changer(ref _parties, value); }

    public bool EstNote => _avant is not null;
    public string Depuis => _avant is not { } a ? "" : $"État noté le {a.Date:dd/MM à HH:mm}" + (a.Automatique ? ", avant des mises à jour faites par Hygie." : ".");
    public string BoutonNoter => EstNote ? "Noter de nouveau" : "Noter l'état du PC";
    public bool PasAdmin => !Privileges.EstAdministrateur();

    public ICommand NoterCommande { get; }
    public ICommand ComparerCommande { get; }
    public ICommand RelancerAdminCommande { get; } = new Commande(Elevation.Relancer);

    public AvantApresVM()
    {
        NoterCommande = new CommandeAsynchrone(NoterMaintenantAsync, () => !Occupe);
        ComparerCommande = new CommandeAsynchrone(ComparerAsync, () => !Occupe && EstNote);
    }

    /// <summary>À chaque visite de l'onglet : on revient ici pour savoir ce qui vient d'arriver.</summary>
    public void Charger()
    {
        if (Occupe || Demonstration.Active && Parties.Count > 0)
            return;
        if (Demonstration.Active)
        {
            var (avant, ajouts) = Demonstration.AvantApres();
            _avant = avant;
            Montrer(ajouts, a => a.Genre <= GenreAjout.Service ? LancementAjoute.Fictif(a) : null, []);
            return;
        }
        _avant = AvantApres.Lire();
        Signaler("");
        if (EstNote)
            _ = ComparerAsync();
    }

    private async Task NoterMaintenantAsync()
    {
        Occupe = true;
        Resume = "Lecture de l'état du PC…";
        try
        {
            var (etat, manquees) = await Task.Run(() =>
            {
                var lu = AvantApres.Observer(DateTime.Now);
                AvantApres.Garder(lu.Etat);
                return lu;
            });
            _avant = etat;
            Parties = [];
            Resume = $"C'est noté. Installe ce que tu veux, puis reviens ici. {Lectures.Dire(manquees)}".Trim();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Resume = $"L'état n'a pas pu être enregistré : {e.Message}"; }
        finally { Terminer(); }
    }

    private async Task ComparerAsync()
    {
        Occupe = true;
        Resume = "Comparaison…";
        var avant = _avant!;
        try
        {
            var (ajouts, manquees, lancements) = await Task.Run(() =>
            {
                var (etat, manque) = AvantApres.Observer(DateTime.Now);
                var liste = AvantApres.Comparer(avant, etat);
                var chercher = LancementAjoute.Chercheur();
                return (liste, manque, liste.ToDictionary(a => a, a => Chercher(chercher, a)));
            });
            Montrer(ajouts, a => lancements[a], manquees);
        }
        finally { Terminer(); }
    }

    /// <summary>Sans lui, la ligne se montre quand même : il lui manque seulement son bouton.</summary>
    private static LancementAjoute? Chercher(Func<Ajout, LancementAjoute?> chercher, Ajout ajout)
    {
        try { return chercher(ajout); }
        catch (Exception e) when (ErreurWindows.Est(e)) { Suivi.NoterErreur("avant-après", e); return null; }
    }

    private void Montrer(IReadOnlyList<Ajout> ajouts, Func<Ajout, LancementAjoute?> lancement, IReadOnlyCollection<string> manquees)
    {
        string Partie(Ajout a) => a.Nature == NatureChangement.Disparu ? "Retiré" : a.Genre switch
        {
            GenreAjout.Demarrage or GenreAjout.Tache or GenreAjout.Service or GenreAjout.Pilote => "Se lance tout seul",
            GenreAjout.Programme or GenreAjout.Extension => "Installé ou mis à jour",
            _ => "Réglages de Windows changés",
        };
        Parties = ajouts.GroupBy(Partie).Select(g => new PartieAjoutsVM(g.Key, g.Select(a => new AjoutVM(a, lancement(a))).ToList())).ToList();
        int lancements = AvantApres.Lancements(ajouts);
        Resume = (ajouts.Count == 0 ? "Rien n'a changé depuis."
            : lancements == 0 ? "Rien de nouveau ne se lance tout seul."
            : $"{Mots.Nombre(lancements, "chose nouvelle se lance toute seule", "choses nouvelles se lancent toutes seules")}. Couper ne désinstalle rien, et se défait d'un clic.")
            + (manquees.Count > 0 ? " " + Lectures.Dire(manquees) : "");
        Signaler("");
        CommandManager.InvalidateRequerySuggested();
    }

    private void Terminer()
    {
        Occupe = false;
        Signaler("");
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>Avant que la page Mises à jour ou « PC neuf » n'installe quoi que ce soit.</summary>
    public static Task NoterAsync() => Task.Run(() => Garder(AvantApres.Observer(DateTime.Now, automatique: true).Etat));

    /// <summary>Un échec n'empêche pas l'installation.</summary>
    public static void Garder(EtatPc etat)
    {
        try { AvantApres.GarderAvantMiseAJour(etat); }
        catch (Exception e) when (ErreurWindows.Est(e)) { Suivi.NoterErreur("avant-après", e); }
    }

    /// <summary>« 2 choses nouvelles se lancent toutes seules : Programmes, Avant / après. », ou vide.</summary>
    public static Task<string> DireAjoutsAsync() => Task.Run(() =>
    {
        try
        {
            if (AvantApres.Lire() is not { Automatique: true } avant)
                return "";
            int n = AvantApres.Lancements(AvantApres.Comparer(avant, AvantApres.Observer(DateTime.Now).Etat));
            return n == 0 ? "" : $" {Mots.Nombre(n, "chose nouvelle se lance toute seule", "choses nouvelles se lancent toutes seules")} : voir Programmes, « Avant / après ».";
        }
        catch (Exception e) when (ErreurWindows.Est(e)) { Suivi.NoterErreur("avant-après", e); return ""; }
    });
}
