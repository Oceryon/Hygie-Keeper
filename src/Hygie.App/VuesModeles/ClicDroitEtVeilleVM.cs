using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

// --- Clic droit ---

public sealed class EntreeClicDroitVM(EntreeClicDroit entree, Func<EntreeClicDroitVM, Task> basculer) : ObservableObject
{
    /// <summary>Ce que disent les lecteurs d'écran.</summary>
    public override string ToString() => $"{Nom}, {Etat}";

    private EntreeClicDroit _entree = entree;
    private ICommand? _basculer;

    public EntreeClicDroit Entree => _entree;
    public string Nom => _entree.Nom;
    public string Ou => _entree.Ou;
    public string Fichier => _entree.Fichier ?? "Non dit par Windows (application du Store, souvent)";
    public string Etat => _entree.FichierAbsent ? "Fichier disparu" : _entree.Masquee ? "Masquée" : "Affichée";
    public bool Casse => _entree.FichierAbsent && !_entree.Masquee;
    public string Bouton => _entree.Masquee ? "Remettre" : "Masquer";
    public ICommand Basculer => _basculer ??= new CommandeAsynchrone(() => basculer(this));

    public void Changer(EntreeClicDroit entree)
    {
        _entree = entree;
        Signaler("");
    }
}

/// <summary>Le menu du clic droit : ce que les programmes y ajoutent.</summary>
public sealed class ClicDroitVM : ObservableObject
{
    private string _resume = "Lecture…";
    private readonly Fraicheur _lecture = new();

    public ObservableCollection<EntreeClicDroitVM> Entrees { get; } = [];
    public ICommand ActualiserCommande { get; }

    public string Resume
    {
        get => _resume;
        private set => Changer(ref _resume, value);
    }

    public ClicDroitVM() => ActualiserCommande = new CommandeAsynchrone(LireAsync);

    public void ChargerSiPerime()
    {
        if (!_lecture.Reprendre())
            return;
        if (Demonstration.Active)
            Montrer(Demonstration.ClicDroit());
        else
            _ = LireAsync();
    }

    private async Task LireAsync()
    {
        try
        {
            Montrer(await Task.Run(ClicDroit.Lire));
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
        {
            Resume = $"Windows n'a pas laissé lire : {e.Message.Trim()}";
        }
    }

    public void Montrer(IReadOnlyList<EntreeClicDroit> entrees)
    {
        Entrees.Clear();
        foreach (var e in entrees)
            Entrees.Add(new EntreeClicDroitVM(e, BasculerAsync));
        Resumer();
    }

    private void Resumer()
    {
        int casses = Entrees.Count(e => e.Casse), masquees = Entrees.Count(e => e.Entree.Masquee);
        Resume = Entrees.Count == 0 ? "Aucun programme n'ajoute d'entrée au clic droit ; celles de Windows ne sont pas montrées."
            : $"{Mots.Nombre(Entrees.Count, "entrée ajoutée", "entrées ajoutées")} par des programmes"
              + (casses == 0 ? "." : $", dont {casses} au fichier disparu : {(casses == 1 ? "elle ralentit l'ouverture du menu, masque-la" : "elles ralentissent l'ouverture du menu, masque-les")}.")
              + (masquees > 0 ? $" {Mots.Nombre(masquees, "masquée", "masquées")} par toi." : "")
              + " Masquer ne désinstalle rien et se défait d'un clic ; l'Explorateur en tient compte à sa prochaine ouverture. Sous Windows 11, la plupart ne se voient qu'après « Afficher plus d'options ».";
    }

    private async Task BasculerAsync(EntreeClicDroitVM ligne)
    {
        var entree = ligne.Entree;
        if (!entree.Masquee && !Demonstration.Active && MessageBox.Show(
                $"Masquer « {entree.Nom} » du clic droit ?\n\nRien n'est désinstallé. Si ce programme se sert du même module ailleurs dans l'Explorateur (icônes, aperçus), cela s'arrête aussi. « Remettre » le rétablit.",
                "Clic droit", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        if (Demonstration.Active)
            return;
        try
        {
            await Task.Run(() =>
            {
                if (entree.Masquee)
                    ClicDroit.Remettre(entree);
                else
                    ClicDroit.Masquer(entree);
            });
            ligne.Changer(entree with { Masquee = !entree.Masquee });
            Suivi.Noter("clic droit", $"{(entree.Masquee ? "Remise" : "Masquée")} : {entree.Nom}");
            Resumer();
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
        {
            Resume = $"Windows a refusé : {e.Message.Trim()}";
        }
    }
}

// --- Veille ---

public sealed class AppareilReveilVM(string nom, Func<AppareilReveilVM, Task> basculer) : ObservableObject
{
    /// <summary>Ce que disent les lecteurs d'écran.</summary>
    public override string ToString() => Nom;

    private bool _retire;
    private string _etat = "Peut réveiller le PC";
    private ICommand? _basculer;

    public string Nom => nom;
    public bool Retire => _retire;
    public string Bouton => _retire ? "Rendre le réveil" : "Ne plus réveiller";
    public ICommand Basculer => _basculer ??= new CommandeAsynchrone(() => basculer(this));

    public string Etat
    {
        get => _etat;
        set => Changer(ref _etat, value);
    }

    public void Noter(bool retire)
    {
        _retire = retire;
        Etat = retire ? "Ne réveille plus le PC" : "Peut réveiller le PC";
        Signaler(nameof(Bouton));
        Signaler(nameof(Retire));
    }
}

/// <summary>Ce qui sort le PC de veille.</summary>
public sealed class VeilleVM : ObservableObject
{
    public const int Jours = 30;
    private string _resume = "Lecture…";
    private readonly Fraicheur _lecture = new();

    public bool EstAdmin { get; } = Privileges.EstAdministrateur();
    public ObservableCollection<AppareilReveilVM> Appareils { get; } = [];
    public ObservableCollection<Reveil> Reveils { get; } = [];
    public ICommand ActualiserCommande { get; }
    public ICommand AlimentationCommande { get; } = new Commande(() => Lancement.Ouvrir(OutilsWindows.Chemin("control.exe"), "powercfg.cpl"));

    public string Resume
    {
        get => _resume;
        private set => Changer(ref _resume, value);
    }

    public VeilleVM() => ActualiserCommande = new CommandeAsynchrone(LireAsync);

    public void ChargerSiPerime()
    {
        if (!_lecture.Reprendre())
            return;
        if (Demonstration.Active)
        {
            var (appareils, reveils) = Demonstration.Reveils();
            Montrer(appareils, reveils);
        }
        else
            _ = LireAsync();
    }

    private async Task LireAsync()
    {
        try
        {
            var appareils = await Hygie.Coeur.Optimisation.Reveils.AppareilsAsync();
            var reveils = await Task.Run(() => Hygie.Coeur.Optimisation.Reveils.Lire(DateTime.Now.AddDays(-Jours)));
            Montrer(appareils, reveils);
        }
        catch (Exception e) when (e is System.Diagnostics.Eventing.Reader.EventLogException or UnauthorizedAccessException or System.IO.IOException or TimeoutException)
        {
            Resume = $"Windows n'a pas répondu : {e.Message.Trim()}";
        }
    }

    public void Montrer(IReadOnlyList<string> appareils, IReadOnlyList<Reveil> reveils)
    {
        Appareils.Clear();
        foreach (var a in appareils)
            Appareils.Add(new AppareilReveilVM(a, BasculerAsync));
        Reveils.Clear();
        foreach (var r in reveils)
            Reveils.Add(r);
        Resume = Hygie.Coeur.Optimisation.Reveils.Avis(reveils, appareils.Count);
    }

    private async Task BasculerAsync(AppareilReveilVM appareil)
    {
        if (Demonstration.Active)
            return;
        if (!EstAdmin)
        {
            appareil.Etat = "Droits d'administrateur nécessaires : relance Hygie en administrateur.";
            return;
        }
        var raison = appareil.Retire
            ? await Hygie.Coeur.Optimisation.Reveils.RendreLeReveilAsync(appareil.Nom)
            : await Hygie.Coeur.Optimisation.Reveils.NePlusReveillerAsync(appareil.Nom);
        if (raison is null)
            appareil.Noter(!appareil.Retire);
        else
            appareil.Etat = raison;
        Suivi.Noter("veille", raison ?? $"{appareil.Nom} : {appareil.Etat}");
    }
}
