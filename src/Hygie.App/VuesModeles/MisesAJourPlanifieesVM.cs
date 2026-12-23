using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

/// <summary>Logiciels mis à jour sans intervention, chaque semaine ou chaque jour : la liste, et la tâche du Planificateur.</summary>
public sealed class MisesAJourPlanifieesVM : ObservableObject
{
    private JourVM _jour;
    private int _heure = 13;
    private string _etat = "";
    private bool _estPlanifie, _tout, _calme, _ouverts, _lecture;

    public ObservableCollection<string> Suivis { get; } = [];
    public IReadOnlyList<JourVM> Jours { get; } = Enumerable.Range(1, 7)
        .Select(i => (DayOfWeek)(i % 7))
        .Select(j => new JourVM(j, "le " + CultureInfo.GetCultureInfo("fr-FR").DateTimeFormat.GetDayName(j)))
        .Prepend(new(DayOfWeek.Sunday, "chaque jour", Tous: true))
        .ToList();
    public IReadOnlyList<int> Heures { get; } = Enumerable.Range(0, 24).ToList();
    public ICommand PlanifierCommande { get; }
    public ICommand DeplanifierCommande { get; }
    public ICommand RetirerCommande { get; }
    public ICommand RetirerAbsentsCommande { get; }

    /// <summary>Suit tout ce que la page propose ; les puces montrent alors ce qu'on laisse de côté.</summary>
    public bool Tout
    {
        get => _tout;
        set
        {
            if (!Changer(ref _tout, value) || _lecture)
                return;
            Preferences.Modifier(p => p.SuivreTout = value);
            if (!value && Preferences.Lire().PaquetsPlanifies.Count == 0)
                Deplanifier();
            Lire();
        }
    }

    public bool AttendreCalme
    {
        get => _calme;
        set
        {
            if (Changer(ref _calme, value) && !_lecture)
                Preferences.Modifier(p => p.AttendreCalme = value);
        }
    }

    public bool LaisserOuverts
    {
        get => _ouverts;
        set
        {
            if (Changer(ref _ouverts, value) && !_lecture)
                Preferences.Modifier(p => p.LaisserOuverts = value);
        }
    }

    public string TitrePuces => Suivis.Count == 0 ? "" : Tout ? "Laissés de côté" : "Suivis";
    public string InfoPuce => Tout ? "Le suivre de nouveau" : "Ne plus suivre";
    public string BoutonSuivre => Tout ? "Laisser de côté" : "Suivre";
    public string InfoSuivre => Tout ? "Le passage planifié ne touchera plus aux logiciels cochés" : "Ajoute les logiciels cochés à la liste mise à jour toute seule, plus bas";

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
        _jour = Jours.Single(j => j.Jour == DayOfWeek.Saturday && !j.Tous);
        PlanifierCommande = new Commande(Planifier, () => Tout || Suivis.Count > 0);
        DeplanifierCommande = new Commande(() =>
        {
            Deplanifier();
            Lire();
        }, () => _estPlanifie);
        RetirerCommande = new Commande(o => Suivre([(string)o!], Tout));
        RetirerAbsentsCommande = new CommandeAsynchrone(RetirerAbsentsAsync, () => Suivis.Count > 0);
    }

    public void Lire()
    {
        var choix = Preferences.Lire();
        _lecture = true;
        (Tout, AttendreCalme, LaisserOuverts) = (choix.SuivreTout, choix.AttendreCalme, choix.LaisserOuverts);
        _lecture = false;
        Suivis.Clear();
        foreach (var id in (Tout ? choix.PaquetsLaisses : choix.PaquetsPlanifies).Order(StringComparer.CurrentCultureIgnoreCase))
            Suivis.Add(id);
        foreach (var nom in new[] { nameof(TitrePuces), nameof(InfoPuce), nameof(BoutonSuivre), nameof(InfoSuivre) })
            Signaler(nom);
        var p = NettoyagePlanifie.Lire(NettoyagePlanifie.NomMisesAJour);
        _estPlanifie = p is not null;
        if (p is { Modifiee: false })
        {
            Jour = Jours.Single(j => p.Quotidien ? j.Tous : !j.Tous && j.Jour == p.Jour);
            Heure = p.Heure;
        }
        Etat = (p is null
                ? !Tout && Suivis.Count == 0 ? "Coche des logiciels ci-dessus, puis « Suivre »." : "Pas encore planifié : choisis un jour, puis « Enregistrer »."
                : p.Texte + (p.Prochaine is { } d ? $" Prochain passage le {d:dd/MM/yyyy à HH:mm}." : ""))
            + (MisesAJourPlanifiees.DernierPassage() is { } dernier ? $" Dernier passage : {dernier}" : "");
    }

    /// <summary>
    /// Suit ces logiciels, ou non. Quand tout est suivi, cela remplit ou vide la liste de ceux qu'on laisse de côté.
    /// Sans plus rien à suivre, la tâche s'en va : elle ne ferait plus rien.
    /// </summary>
    public void Suivre(IReadOnlyCollection<string> ids, bool oui)
    {
        var p = Preferences.Modifier(p =>
        {
            var liste = p.SuivreTout ? p.PaquetsLaisses : p.PaquetsPlanifies;
            liste.RemoveAll(i => ids.Contains(i, StringComparer.OrdinalIgnoreCase));
            if (oui != p.SuivreTout)
                liste.AddRange(ids);
        });
        if (!p.SuivreTout && p.PaquetsPlanifies.Count == 0)
            Deplanifier();
        Lire();
    }

    /// <summary>winget répond en une seconde environ par logiciel : la liste proposée se confirme avant de changer.</summary>
    private async Task RetirerAbsentsAsync()
    {
        var avant = Etat;
        var suivis = Suivis.ToList();
        try
        {
            Etat = $"Recherche de {Mots.Nombre(suivis.Count, "logiciel")} sur ce PC…";
            var absents = await Task.Run(() => SuivisAbsents.ChercherAsync(suivis));
            if (absents.Count == 0)
            {
                Etat = $"Tous sont encore sur ce PC. {avant}";
                return;
            }
            Etat = avant;
            if (MessageBox.Show($"Ni winget ni Windows ne voient plus sur ce PC :\n\n{string.Join("\n", absents)}\n\nLes retirer de cette liste ? Rien n'est désinstallé.",
                    "Mises à jour", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
                Suivre(absents, Tout);
        }
        catch (Exception e) when (ErreurWindows.Est(e) || e is InvalidOperationException) { Etat = $"Recherche impossible : {e.Message}"; }
    }

    private static void Deplanifier()
    {
        try { NettoyagePlanifie.Supprimer(NettoyagePlanifie.NomMisesAJour); }
        catch (Exception e) when (ErreurWindows.Est(e)) { Refus(e); }
    }

    private static void Refus(Exception e) =>
        MessageBox.Show($"Le Planificateur de tâches a refusé.\n\n{e.Message}", "Mises à jour", MessageBoxButton.OK, MessageBoxImage.Warning);

    private void Planifier()
    {
        try
        {
            NettoyagePlanifie.Enregistrer(Environment.ProcessPath!, Jour.Jour, Heure, NettoyagePlanifie.NomMisesAJour,
                NettoyagePlanifie.ArgumentMisesAJour, "Mise à jour, par winget, des logiciels choisis dans Hygie.",
                // Quatre heures d'attente au plus, puis plusieurs gros installateurs à la suite : en couper un abîmerait le logiciel.
                limite: "PT10H", eleve: OuvertureAdministrateur.Accordee, quotidien: Jour.Tous);
        }
        catch (Exception e) when (ErreurWindows.Est(e)) { Refus(e); }
        Lire();
    }
}
