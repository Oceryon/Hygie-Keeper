using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using NettoyeurPC.Coeur.Demarrage;
using NettoyeurPC.Coeur.Systeme;

namespace NettoyeurPC.App.VuesModeles;

public sealed class ElementDemarrageVM : ObservableObject
{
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
        catch (Exception e) when (e is UnauthorizedAccessException or SecurityException or COMException or IOException)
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
        catch (Exception e) when (e is UnauthorizedAccessException or SecurityException or COMException or IOException or InvalidOperationException)
        {
            MessageBox.Show($"Suppression impossible.\n\n{e.Message}", "Démarrage", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OuvrirEmplacement()
    {
        if (_element.Executable is { } exe && File.Exists(exe))
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{exe}\"") { UseShellExecute = true });
    }
}

public sealed class DemarrageVM : Section
{
    private bool _chargement;
    private string _resume = "";

    public override string Titre => "Démarrage";
    public override string Icone => "";

    public bool EstAdmin { get; } = Privileges.EstAdministrateur();
    public GestionnaireDemarrage Gestionnaire { get; } = new(SourcesDemarrage.Systeme());
    public ObservableCollection<ElementDemarrageVM> Elements { get; } = [];
    public ObservableCollection<ServiceVM> Services { get; } = [];
    public ICommand OuvrirSauvegardesCommande { get; } = new Commande(() =>
    {
        Directory.CreateDirectory(Sauvegardes.Dossier);
        Process.Start(new ProcessStartInfo(Sauvegardes.Dossier) { UseShellExecute = true });
    });
    public ICollectionView VueElements { get; }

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
        ActualiserCommande = new CommandeAsynchrone(ChargerAsync, () => !Chargement);
        RelancerEnAdminCommande = new Commande(Elevation.Relancer, () => !EstAdmin);
        _ = ChargerAsync();
    }

    private async Task ChargerAsync()
    {
        Chargement = true;
        Resume = "Lecture du démarrage…";
        try
        {
            var gestionnaire = Gestionnaire;
            var elements = await Task.Run(() =>
                gestionnaire.Lister().Concat(TachesPlanifiees.Lister())
                    .OrderBy(e => e.Nom, StringComparer.CurrentCultureIgnoreCase)
                    .ToList());
            Elements.Clear();
            foreach (var e in elements)
                Elements.Add(new ElementDemarrageVM(e, this));
            var services = await Task.Run(() => ServicesTiers.Lister());
            Services.Clear();
            foreach (var s in services)
                Services.Add(new ServiceVM(s, EstAdmin));
            MettreAJourResume();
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

    public void MettreAJourResume()
    {
        int actifs = Elements.Count(e => e.EstActif);
        int introuvables = Elements.Count(e => e.CibleIntrouvable);
        Resume = $"{Elements.Count} programmes au démarrage, dont {actifs} actifs."
            + (introuvables > 0 ? $" {introuvables} pointent vers un fichier qui n'existe plus." : "")
            + (Services.Count > 0 ? $" {Services.Count} services tiers." : "");
    }
}
