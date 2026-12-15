using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

/// <summary>Logiciels mis à jour chaque semaine sans intervention : la liste, et la tâche du Planificateur.</summary>
public sealed class MisesAJourPlanifieesVM : ObservableObject
{
    private JourVM _jour;
    private int _heure = 13;
    private string _etat = "";
    private bool _estPlanifie;

    public ObservableCollection<string> Suivis { get; } = [];
    public IReadOnlyList<JourVM> Jours { get; } = Enumerable.Range(1, 7)
        .Select(i => (DayOfWeek)(i % 7))
        .Select(j => new JourVM(j, CultureInfo.GetCultureInfo("fr-FR").DateTimeFormat.GetDayName(j)))
        .ToList();
    public IReadOnlyList<int> Heures { get; } = Enumerable.Range(0, 24).ToList();
    public ICommand PlanifierCommande { get; }
    public ICommand DeplanifierCommande { get; }
    public ICommand RetirerCommande { get; }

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

    public string Etat
    {
        get => _etat;
        private set => Changer(ref _etat, value);
    }

    public MisesAJourPlanifieesVM()
    {
        _jour = Jours.Single(j => j.Jour == DayOfWeek.Saturday);
        PlanifierCommande = new Commande(Planifier, () => Suivis.Count > 0);
        DeplanifierCommande = new Commande(() =>
        {
            Deplanifier();
            Lire();
        }, () => _estPlanifie);
        RetirerCommande = new Commande(o => Suivre([(string)o!], false));
    }

    public void Lire()
    {
        Suivis.Clear();
        foreach (var id in Preferences.Lire().PaquetsPlanifies.Order(StringComparer.CurrentCultureIgnoreCase))
            Suivis.Add(id);
        var p = NettoyagePlanifie.Lire(NettoyagePlanifie.NomMisesAJour);
        _estPlanifie = p is not null;
        if (p is { Modifiee: false })
        {
            Jour = Jours.Single(j => j.Jour == p.Jour);
            Heure = p.Heure;
        }
        Etat = (p is null
                ? Suivis.Count == 0 ? "Coche des logiciels ci-dessus, puis « Suivre chaque semaine »." : "Pas encore planifié : choisis un jour, puis « Enregistrer »."
                : p.Texte + (p.Prochaine is { } d ? $" Prochain passage le {d:dd/MM/yyyy à HH:mm}." : ""))
            + (MisesAJourPlanifiees.DernierPassage() is { } dernier ? $" Dernier passage : {dernier}" : "");
    }

    /// <summary>Ajoute ou retire des logiciels suivis ; la liste vide retire aussi la tâche, qui ne ferait plus rien.</summary>
    public void Suivre(IReadOnlyCollection<string> ids, bool oui)
    {
        var p = Preferences.Modifier(p =>
        {
            p.PaquetsPlanifies.RemoveAll(ids.Contains);
            if (oui)
                p.PaquetsPlanifies.AddRange(ids);
        });
        if (p.PaquetsPlanifies.Count == 0)
            Deplanifier();
        Lire();
    }

    private static void Deplanifier()
    {
        try { NettoyagePlanifie.Supprimer(NettoyagePlanifie.NomMisesAJour); }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException) { Refus(e); }
    }

    private static void Refus(Exception e) =>
        MessageBox.Show($"Le Planificateur de tâches a refusé.\n\n{e.Message}", "Mises à jour", MessageBoxButton.OK, MessageBoxImage.Warning);

    private void Planifier()
    {
        try
        {
            NettoyagePlanifie.Enregistrer(Environment.ProcessPath!, Jour.Jour, Heure, NettoyagePlanifie.NomMisesAJour,
                NettoyagePlanifie.ArgumentMisesAJour, "Mise à jour hebdomadaire, par winget, des logiciels choisis dans Hygie.",
                // Plusieurs gros installateurs à la suite dépassent l'heure ; en couper un abîmerait le logiciel.
                limite: "PT6H", eleve: OuvertureAdministrateur.Accordee);
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException) { Refus(e); }
        Lire();
    }
}
