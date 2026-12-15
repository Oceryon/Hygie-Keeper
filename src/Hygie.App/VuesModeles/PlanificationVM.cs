using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed record JourVM(DayOfWeek Jour, string Nom);

/// <summary>Le nettoyage de chaque semaine, dans les Réglages.</summary>
public sealed class PlanificationVM : ObservableObject
{
    private string _etatPlanification = "";
    private bool _estPlanifie;
    private JourVM _jour;
    private int _heure = 12;

    public IReadOnlyList<JourVM> Jours { get; } = Enumerable.Range(1, 7)
        .Select(i => (DayOfWeek)(i % 7))
        .Select(j => new JourVM(j, CultureInfo.GetCultureInfo("fr-FR").DateTimeFormat.GetDayName(j)))
        .ToList();
    public IReadOnlyList<int> Heures { get; } = Enumerable.Range(0, 24).ToList();

    public ICommand PlanifierCommande { get; }
    public ICommand DeplanifierCommande { get; }
    public ICommand LancerMaintenantCommande { get; }

    private bool _nettoyageEnCours;

    public bool NettoyageEnCours
    {
        get => _nettoyageEnCours;
        private set => Changer(ref _nettoyageEnCours, value);
    }

    public bool EstPlanifie
    {
        get => _estPlanifie;
        private set => Changer(ref _estPlanifie, value);
    }

    public string EtatPlanification
    {
        get => _etatPlanification;
        private set => Changer(ref _etatPlanification, value);
    }

    public JourVM Jour
    {
        get => _jour;
        set => Changer(ref _jour, value);
    }

    public int Heure
    {
        get => _heure;
        set => Changer(ref _heure, value);
    }

    public PlanificationVM()
    {
        _jour = Jours.Single(j => j.Jour == DayOfWeek.Sunday);
        PlanifierCommande = new Commande(Planifier);
        DeplanifierCommande = new Commande(Deplanifier, () => EstPlanifie);
        LancerMaintenantCommande = new CommandeAsynchrone(LancerMaintenantAsync, () => !NettoyageEnCours);
    }

    public void LirePlanification()
    {
        var p = NettoyagePlanifie.Lire();
        EstPlanifie = p is not null;
        var dernier = Historique.Lire().LastOrDefault(h => h.Origine == "Nettoyage planifié");
        var bilan = dernier is null ? "" : $" Dernier passage le {dernier.Date:dd/MM/yyyy à HH:mm} : {FormatTaille.Texte(dernier.Octets)} libérés.";
        if (p is null)
        {
            EtatPlanification = "Aucun nettoyage planifié." + bilan;
            return;
        }
        if (!p.Modifiee)
        {
            Jour = Jours.Single(j => j.Jour == p.Jour);
            Heure = p.Heure;
        }
        var prochain = p.Prochaine is { } d ? $" Prochain passage le {d:dd/MM/yyyy à HH:mm}." : "";
        var ailleurs = string.Equals(p.Executable, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) ? ""
            : $" Attention : la tâche lance {p.Executable}, pas cette copie d'Hygie ; enregistre-la de nouveau.";
        EtatPlanification = $"{p.Texte}{prochain}{bilan}{ailleurs}";
    }

    private void Planifier()
    {
        try
        {
            NettoyagePlanifie.Enregistrer(Environment.ProcessPath!, Jour.Jour, Heure,
                eleve: Privileges.EstAdministrateur() && OuvertureAdministrateur.Active(Environment.ProcessPath!));
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException) { Refus(e); }
        LirePlanification();
    }

    /// <summary>
    /// Un passage tout de suite, identique au passage planifié : par la tâche quand elle existe (son
    /// réglage est ainsi éprouvé), sinon par l'exécutable lui-même avec le même argument. La fin est
    /// annoncée par la notification Windows du passage, et relue ici.
    /// </summary>
    private async Task LancerMaintenantAsync()
    {
        if (!PassageAutomatique.Confirmer())
            return;

        NettoyageEnCours = true;
        EtatPlanification = "Nettoyage en cours…";
        try
        {
            int code = await PassageAutomatique.ExecuterAsync();
            LirePlanification();
            if (code != 0)
                EtatPlanification = $"Le passage a échoué (code {code}) : détail dans {App.FichierErreurs}. " + EtatPlanification;
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            EtatPlanification = $"Lancement impossible : {e.Message}";
        }
        finally { NettoyageEnCours = false; }
    }

    private void Deplanifier()
    {
        try { NettoyagePlanifie.Supprimer(); }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException) { Refus(e); }
        LirePlanification();
    }

    private static void Refus(Exception e) =>
        MessageBox.Show($"Le Planificateur de tâches a refusé.\n\n{e.Message}", "Réglages", MessageBoxButton.OK, MessageBoxImage.Warning);
}
