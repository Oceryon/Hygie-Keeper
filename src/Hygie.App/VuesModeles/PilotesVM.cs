using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using Hygie.Coeur.Pilotes;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed class PiloteVM(PilotePropose pilote) : ObservableObject
{
    private bool _estCoche;
    private string _etat = pilote.EstMicroprogramme ? "Microprogramme : à mettre à jour chez le fabricant" : "";

    public PilotePropose Pilote => pilote;
    public string Titre => pilote.Titre;
    public string Modele => pilote.Modele;
    public DateTime? Date => pilote.Date;
    public string Taille => FormatTaille.Texte(pilote.Taille);
    public long TailleOctets => pilote.Taille;
    public bool Selectionnable => !pilote.EstMicroprogramme;

    public bool EstCoche
    {
        get => _estCoche;
        set => Changer(ref _estCoche, value && Selectionnable);
    }

    public string Etat
    {
        get => _etat;
        set => Changer(ref _etat, value);
    }
}

public sealed class PiloteGraphiqueVM(PiloteGraphique pilote)
{
    public string Carte => pilote.Carte;
    public bool EstDate => pilote.EstDate(DateTime.Now);
    public bool APage => pilote.PageOfficielle is not null;
    public string Detail => string.Join(" · ", new[]
    {
        pilote.Logiciel, $"pilote {pilote.Version}", pilote.Date is { } d ? $"du {d:dd/MM/yyyy}" : null,
        EstDate ? "plus de trois mois : une version récente existe sans doute" : null,
    }.OfType<string>());

    public ICommand OuvrirPageCommande { get; } = new Commande(() =>
        Process.Start(new ProcessStartInfo(pilote.PageOfficielle!) { UseShellExecute = true }));
}

public sealed class PilotesVM : ObservableObject
{
    private string _resume = "Windows Update n'a pas encore été interrogé.";
    private bool _occupe;
    private bool _charge;

    public bool EstAdmin { get; } = Privileges.EstAdministrateur();
    public ObservableCollection<PiloteVM> Pilotes { get; } = [];
    public ObservableCollection<PiloteGraphiqueVM> Graphiques { get; } = [];
    public ICommand ChercherCommande { get; }
    public ICommand InstallerCommande { get; }
    public ICommand RelancerEnAdminCommande { get; }

    public string Resume
    {
        get => _resume;
        private set => Changer(ref _resume, value);
    }

    public PilotesVM()
    {
        ChercherCommande = new CommandeAsynchrone(ChercherAsync, () => !_occupe);
        InstallerCommande = new CommandeAsynchrone(InstallerAsync, () => !_occupe && EstAdmin && Pilotes.Any(p => p.EstCoche));
        RelancerEnAdminCommande = new Commande(Elevation.Relancer, () => !EstAdmin);
    }

    public async void ChargerUneFois()
    {
        if (_charge)
            return;
        _charge = true;
        try
        {
            foreach (var g in await Task.Run(PilotesGraphiques.Lire))
                Graphiques.Add(new PiloteGraphiqueVM(g));
        }
        catch (Exception e) when (e is System.Management.ManagementException or COMException) { }
        await ChercherAsync();
    }

    private async Task ChercherAsync()
    {
        _occupe = true;
        Resume = "Windows Update cherche des pilotes…";
        try
        {
            var liste = await Task.Run(PilotesWindowsUpdate.Lister);
            Pilotes.Clear();
            foreach (var p in liste)
                Pilotes.Add(new PiloteVM(p));
            Resume = liste.Count == 0
                ? "Windows Update ne propose aucun pilote."
                : $"{liste.Count} pilote(s) proposé(s) par Windows Update. Un pilote qui marche n'a pas besoin d'être remplacé : coche ceux d'un matériel qui pose problème.";
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            Resume = $"Windows Update n'a pas répondu : {e.Message.Trim()}";
        }
        finally
        {
            _occupe = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private async Task InstallerAsync()
    {
        var choisis = Pilotes.Where(p => p.EstCoche).ToList();
        if (MessageBox.Show($"Installer {choisis.Count} pilote(s) depuis Windows Update ?\n\n" + string.Join("\n", choisis.Select(p => "• " + p.Titre))
                + "\n\nUn point de restauration est créé d'abord. Installer vaut acceptation des conditions du fabricant, quand il y en a. "
                + "L'écran, le son ou le réseau peuvent se couper un instant.",
                "Pilotes", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
            return;
        _occupe = true;
        try
        {
            Resume = "Création d'un point de restauration…";
            if (await Task.Run(() => PointDeRestauration.Assurer("Hygie : avant l'installation de pilotes")) is { } raison
                && MessageBox.Show($"Pas de point de restauration : {raison}\n\nInstaller quand même ? En cas de souci, le Gestionnaire de périphériques permet de revenir au pilote précédent.",
                    "Pilotes", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                Resume = "Rien n'a été installé.";
                return;
            }
            var progression = new Progress<string>(t => Resume = t);
            var ids = choisis.Select(p => p.Pilote.Id).ToList();
            var bilan = await Task.Run(() => PilotesWindowsUpdate.Installer(ids, progression));
            foreach (var r in bilan.Resultats)
                foreach (var p in choisis.Where(p => p.Pilote.Id == r.Id))
                {
                    p.Etat = r.Message;
                    p.EstCoche = false;
                }
            Resume = $"{bilan.Resultats.Count(r => r.Reussi)} pilote(s) installé(s) sur {choisis.Count}."
                + (bilan.RedemarrageNecessaire ? " Redémarre Windows pour terminer." : "");
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            Resume = $"Installation interrompue : {e.Message.Trim()}";
        }
        finally { _occupe = false; }
    }
}
