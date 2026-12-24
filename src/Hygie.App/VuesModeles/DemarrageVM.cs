using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using Hygie.Coeur.Demarrage;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed class ElementDemarrageVM : ObservableObject
{
    /// <summary>Ce que disent les lecteurs d'écran.</summary>
    public override string ToString() => Nom;

    private readonly DemarrageVM _parent;
    private ElementDemarrage _element;
    private bool _enCours;

    public ElementDemarrageVM(ElementDemarrage element, DemarrageVM parent)
    {
        _element = element;
        _parent = parent;
        OuvrirEmplacementCommande = new Commande(OuvrirEmplacement, () => _element.Executable is { } e && File.Exists(e));
        SupprimerCommande = new CommandeAsynchrone(SupprimerAsync, () => PeutModifier && _element.CibleIntrouvable);
    }

    public string Nom => _element.Nom;
    public string Editeur => _element.Editeur ?? "Éditeur inconnu";
    public string Commande => _element.Commande;
    public string Emplacement => _element.Emplacement;
    public string Impact => _parent.Impact(_element.Executable);
    public string Groupe => _element.Groupe;
    public bool CibleIntrouvable => _element.CibleIntrouvable;
    public bool PeutModifier => !_enCours && (!_element.NecessiteAdmin || _parent.EstAdmin);
    public string Note => _element.NecessiteAdmin && !_parent.EstAdmin ? "Nécessite les droits administrateur" : "";
    public ICommand OuvrirEmplacementCommande { get; }
    public ICommand SupprimerCommande { get; }

    /// <summary>
    /// La case à cocher écrit directement ici. En cas de refus (droits, tâche protégée), on prévient
    /// et on remet la case dans son état réel.
    /// </summary>
    public bool EstActif
    {
        get => _element.EstActif;
        set
        {
            if (value == _element.EstActif || _enCours)
                return;
            _ = ChangerAsync(value);
        }
    }

    private async Task ChangerAsync(bool actif)
    {
        _enCours = true;
        Signaler(nameof(PeutModifier));
        var element = _element;
        try
        {
            await Task.Run(() =>
            {
                if (element.Origine == OrigineDemarrage.TachePlanifiee)
                    TachesPlanifiees.ChangerEtat(element, actif);
                else
                    _parent.Gestionnaire.ChangerEtat(element, actif);
            });
            _element = element with { EstActif = actif };
        }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            MessageBox.Show($"Impossible de {(actif ? "réactiver" : "désactiver")} « {element.Nom} ».\n\n{e.Message}",
                "Démarrage", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _enCours = false;
            Signaler(nameof(EstActif));
            Signaler(nameof(PeutModifier));
            _parent.MettreAJourResume();
        }
    }

    private async Task SupprimerAsync()
    {
        var element = _element;
        var message = $"Supprimer l'entrée orpheline « {element.Nom} » ?\n\n{element.Commande}\n\n"
            + (element.Origine is OrigineDemarrage.DossierUtilisateur or OrigineDemarrage.DossierCommun
                ? "Le raccourci part à la Corbeille."
                : "Une sauvegarde est prise avant (fichier .reg ou .xml, dans le dossier des sauvegardes).");
        if (MessageBox.Show(message, "Démarrage", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        try
        {
            await Task.Run(() =>
            {
                if (element.Origine == OrigineDemarrage.TachePlanifiee)
                    TachesPlanifiees.SupprimerOrpheline(element);
                else
                    _parent.Gestionnaire.SupprimerOrphelin(element);
            });
            _parent.Retirer(this);
        }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            MessageBox.Show($"Suppression impossible.\n\n{e.Message}", "Démarrage", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OuvrirEmplacement()
    {
        if (_element.Executable is { } exe && File.Exists(exe))
            Lancement.Ouvrir("explorer.exe", $"/select,\"{exe}\"");
    }
}

/// <summary>Un service, un pilote ou une tâche dont le programme n'existe plus.</summary>
public sealed class LanceurDisparuVM(LanceurDisparu lanceur, DemarrageVM parent)
{
    /// <summary>Ce que disent les lecteurs d'écran.</summary>
    public override string ToString() => Titre;

    public string Titre => lanceur.Titre;
    public string Fichier => lanceur.Fichier;

    // Une tâche de l'utilisateur se retire sans droits ; Windows refuse les autres, et le dit.
    public ICommand SupprimerCommande { get; } = new CommandeAsynchrone(() => SupprimerAsync(lanceur, parent), () => parent.EstAdmin || lanceur.Genre == GenreLanceur.Tache);

    private static async Task SupprimerAsync(LanceurDisparu lanceur, DemarrageVM parent)
    {
        if (MessageBox.Show($"Supprimer ce reste ?\n\n{lanceur.Titre}\n{lanceur.Fichier}\n\nUne sauvegarde est prise avant (fichier .reg ou .xml, dans le dossier des sauvegardes).",
                "Démarrage", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        try
        {
            await Task.Run(() => LanceursDisparus.Supprimer(lanceur));
            parent.Retirer(lanceur);
        }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            MessageBox.Show($"Suppression impossible.\n\n{e.Message}", "Démarrage", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}

public sealed class DemarrageVM : Section
{
    private IReadOnlyList<LanceurDisparu> _disparus = [];
    private bool _chargement;
    private string _resume = "";
    private string _duree = "";
    private string _filtre = "";
    private string _nonLu = "";
    private IReadOnlyList<Ralentissement> _ralentissements = [];

    /// <summary>Durée mesurée par Windows, en administrateur seulement.</summary>
    public string Duree
    {
        get => _duree;
        private set => Changer(ref _duree, value);
    }

    /// <summary>S'il s'allume moins vite ou plus vite qu'avant, et depuis quand ; vide sans assez d'allumages pour le dire.</summary>
    public string Tendance => _tendance?.Texte ?? "";
    public bool AChange => _tendance?.Depuis is not null;
    public IReadOnlyList<BarreVM> Barres { get; private set; } = [];
    public ICommand DepuisQuandCommande { get; }

    private const int BarresMontrees = 20;
    private TendanceAllumages? _tendance;

    private void MontrerDurees(IReadOnlyList<DureeDemarrage> durees)
    {
        _tendance = Allumages.Juger(durees);
        var montrees = durees.Take(BarresMontrees).Reverse().ToList();
        var plusLong = montrees.Count == 0 ? TimeSpan.Zero : montrees.Max(d => d.Total);
        bool ecrit = false;
        // Moins de quatre barres ne montrent aucune allure.
        Barres = montrees.Count < 4 ? [] : montrees.Select(d =>
        {
            bool premier = !ecrit && d.Total == plusLong;
            ecrit |= premier;
            return new BarreVM($"{d.Date:dd/MM}", $"{d.Date:dd/MM à HH:mm} : {d.Total.TotalSeconds:N0} s", d.Total / plusLong, premier ? $"{d.Total.TotalSeconds:N0} s" : "");
        }).ToList();
        foreach (var nom in (string[])[nameof(Tendance), nameof(AChange), nameof(Barres)])
            Signaler(nom);
    }

    /// <summary>Retard noté par Windows pour cet exécutable, ou vide.</summary>
    public string Impact(string? executable)
    {
        var r = executable is null ? null
            : _ralentissements.FirstOrDefault(r => r.Fichier.Equals(Path.GetFileName(executable), StringComparison.OrdinalIgnoreCase));
        return r is null ? "" : $"A retardé le démarrage de {r.RetardMoyen.TotalSeconds:N1} s en moyenne, {r.Fois} fois";
    }

    private async Task MesurerAsync()
    {
        if (Demonstration.Active)
        {
            MontrerDurees(Demonstration.Allumages());
            Duree = Demonstration.DernierAllumage;
            return;
        }
        if (!EstAdmin)
        {
            Duree = "Durée du démarrage et programmes lents : Windows ne les livre qu'en administrateur.";
            return;
        }
        try
        {
            var bilan = await Task.Run(() => ImpactDemarrage.Lire());
            _ralentissements = bilan.Ralentissements;
            MontrerDurees(bilan.Durees);
            if (bilan.Durees.Count == 0)
            {
                Duree = "Windows n'a enregistré aucune durée de démarrage.";
                return;
            }
            var lents = bilan.Ralentissements.Take(4).Select(r => $"{r.Nom} (+{r.RetardMoyen.TotalSeconds:N1} s, {r.Fois} fois)").ToList();
            Duree = $"Dernier démarrage : {bilan.Durees[0].Total.TotalSeconds:N0} s, dont {bilan.Durees[0].JusquAuBureau.TotalSeconds:N0} s jusqu'au bureau ; "
                + $"{bilan.Moyenne!.Value.TotalSeconds:N0} s en moyenne sur {bilan.Durees.Count}."
                + (lents.Count == 0 ? " Aucun programme signalé comme lent par Windows." : $" Plus lents que d'habitude, selon Windows : {string.Join(", ", lents)}.");
        }
        catch (Exception e) when (ErreurWindows.Est(e) || e is System.Diagnostics.Eventing.Reader.EventLogException or System.Xml.XmlException)
        {
            Duree = $"Journal de performance illisible : {e.Message}";
        }
    }

    public override string Titre => "Démarrage";
    public override string Icone => "";
    public override ICommand Rafraichir => ActualiserCommande;

    public bool EstAdmin { get; } = Privileges.EstAdministrateur();
    public GestionnaireDemarrage Gestionnaire { get; } = new(SourcesDemarrage.Systeme());
    public ObservableCollection<ElementDemarrageVM> Elements { get; } = [];
    public ObservableCollection<ServiceVM> Services { get; } = [];
    public IReadOnlyList<LanceurDisparuVM> Disparus => [.. _disparus.Select(d => new LanceurDisparuVM(d, this))];
    public bool ADesDisparus => _disparus.Count > 0;
    public ICommand OuvrirSauvegardesCommande { get; } = new Commande(() =>
    {
        Directory.CreateDirectory(Sauvegardes.Dossier);
        Lancement.Ouvrir(Sauvegardes.Dossier);
    });
    public ICollectionView VueElements { get; }
    public ICollectionView VueServices { get; }

    /// <summary>Morceau de nom, d'éditeur ou de commande ; porte sur les programmes et sur les services.</summary>
    public string Filtre
    {
        get => _filtre;
        set
        {
            if (!Changer(ref _filtre, value))
                return;
            VueElements.Refresh();
            VueServices.Refresh();
        }
    }

    public ICommand ActualiserCommande { get; }
    public ICommand RelancerEnAdminCommande { get; }

    public bool Chargement
    {
        get => _chargement;
        private set => Changer(ref _chargement, value);
    }

    public string Resume
    {
        get => _resume;
        private set => Changer(ref _resume, value);
    }

    public DemarrageVM()
    {
        VueElements = CollectionViewSource.GetDefaultView(Elements);
        VueElements.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ElementDemarrageVM.Groupe)));
        VueElements.Filter = o => o is ElementDemarrageVM e && RechercheTexte.ContientLu(_filtre, e.Nom, e.Editeur, e.Commande);
        VueServices = CollectionViewSource.GetDefaultView(Services);
        VueServices.Filter = o => o is ServiceVM s && RechercheTexte.ContientLu(_filtre, s.NomAffiche, s.Details);
        ActualiserCommande = new CommandeAsynchrone(ChargerAsync, () => !Chargement);
        RelancerEnAdminCommande = new Commande(Elevation.Relancer, () => !EstAdmin);
        DepuisQuandCommande = new Commande(() =>
        {
            if (_tendance?.Depuis is not { } jour || FenetrePrincipaleVM.Courante is not { } fenetre)
                return;
            fenetre.Aller(Hygie.Coeur.Depannage.DepuisQuand.Page);
            fenetre.Partie<DepuisQuandVM>().Enquete.Le(jour, Hygie.Coeur.Depannage.Souci.Lenteur);
        }, () => AChange);
    }

    private readonly Fraicheur _lecture = new();

    /// <summary>Lue à la première visite, pas à l'ouverture d'Hygie ; puis un programme a pu s'inscrire au démarrage depuis la dernière.</summary>
    public override void Activer()
    {
        if (!Chargement && _lecture.EstPerimee)
            _ = ChargerAsync();
    }

    private async Task ChargerAsync()
    {
        _lecture.Noter();
        Chargement = true;
        Resume = "Lecture du démarrage…";
        try
        {
            await MesurerAsync();
            // Une tâche abîmée ou un service fermé ne doit pas vider la page.
            var lectures = new Lectures("démarrage");
            var illisibles = new List<string>();
            var gestionnaire = Gestionnaire;
            var elements = await Task.Run(() =>
                lectures.Essayer("les programmes du démarrage", gestionnaire.Lister, [])
                    .Concat(lectures.Essayer("les tâches planifiées", () => TachesPlanifiees.Lister(illisibles), []))
                    .OrderBy(e => e.Nom, StringComparer.CurrentCultureIgnoreCase)
                    .ToList());
            Elements.Clear();
            foreach (var e in elements)
                Elements.Add(new ElementDemarrageVM(e, this));
            var (services, disparus) = await Task.Run(() => (lectures.Essayer("les services", () => ServicesTiers.Lister(), []),
                lectures.Essayer("les programmes disparus", () => LanceursDisparus.Lister(avecDemarrage: false), [])));
            _nonLu = (illisibles.Count == 0 ? "" : $" {Mots.Nombre(illisibles.Count, "tâche planifiée que Windows n'arrive pas à relire, et qui manque", "tâches planifiées que Windows n'arrive pas à relire, et qui manquent")} ici : {string.Join(", ", illisibles.Take(5))}{(illisibles.Count > 5 ? "…" : ".")}")
                + (Lectures.Dire(lectures.Manquees) is { Length: > 0 } manque ? $" {manque}" : "");
            Services.Clear();
            // Un service sans programme n'a pas de réglage à offrir : il est dit plus haut.
            foreach (var s in services.Where(s => !disparus.Any(d => d.Genre == GenreLanceur.Service && d.Cle == s.Nom)))
                Services.Add(new ServiceVM(s, EstAdmin));
            Montrer(disparus);
        }
        finally
        {
            Chargement = false;
        }
    }

    public void Retirer(ElementDemarrageVM element)
    {
        Elements.Remove(element);
        MettreAJourResume();
    }

    public void Retirer(LanceurDisparu lanceur) => Montrer([.. _disparus.Where(d => d != lanceur)]);

    internal void Montrer(IReadOnlyList<LanceurDisparu> disparus)
    {
        _disparus = disparus;
        Signaler(nameof(Disparus));
        Signaler(nameof(ADesDisparus));
        MettreAJourResume();
    }

    public void MettreAJourResume()
    {
        int actifs = Elements.Count(e => e.EstActif);
        int introuvables = Elements.Count(e => e.CibleIntrouvable) + _disparus.Count;
        Resume = $"{Mots.Nombre(Elements.Count, "programme")} au démarrage, dont {Mots.Nombre(actifs, "actif")}."
            + (introuvables > 0 ? $" {Mots.Nombre(introuvables, "reste vise", "restes visent")} un programme qui n'existe plus." : "")
            + (Services.Count > 0 ? $" {Mots.Nombre(Services.Count, "service")} tiers." : "")
            + _nonLu;
    }
}
