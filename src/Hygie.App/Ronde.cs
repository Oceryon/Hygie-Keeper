using System.Windows;
using Hygie.Coeur.Supervision;
using Hygie.Coeur.Systeme;

namespace Hygie.App;

/// <summary>Le superviseur de cette application : un seul, lancé et arrêté avec elle, fenêtre ouverte ou rangée dans la zone.</summary>
internal static class Ronde
{
    public const string Page = "Supervision";

    private static readonly Retenue Retenue = new();

    public static JournalSupervision Journal { get; } = new(JournalSupervision.DossierParDefaut);

    public static Superviseur? Courant { get; private set; }

    /// <summary>Levé dans le fil de la fenêtre : le journal s'est allongé, ou la supervision s'est arrêtée ou relancée.</summary>
    public static event Action? Change;

    /// <summary>Levé quand la page a montré les derniers événements.</summary>
    public static event Action? Vus;

    public static void Demarrer()
    {
        if (Courant is not null)
            return;
        Courant = new Superviseur(CatalogueSupervision.Tous, Journal);
        Courant.Prevenir += Prevenir;
        Courant.Arrivee += Signaler;
        Courant.Appliquer(Preferences.Lire());
        Courant.Demarrer();
    }

    /// <summary>Change un réglage de supervision, l'enregistre et l'applique aussitôt.</summary>
    public static Preferences Regler(Action<Preferences> changement)
    {
        var preferences = Preferences.Modifier(changement);
        Courant?.Appliquer(preferences);
        Signaler();
        return preferences;
    }

    public static void Arreter()
    {
        Courant?.Dispose();
        Courant = null;
    }

    /// <summary>Ce qui mérite un regard et n'a pas encore été vu.</summary>
    public static IReadOnlyList<Evenement> Nouveaux()
    {
        // Sans visite de la page, une semaine suffit : au-delà, ce n'est plus une nouvelle.
        var semaine = DateTime.Now.AddDays(-7);
        var vus = Preferences.Lire().EvenementsVus ?? semaine;
        return Journal.Lire(vus > semaine ? vus : semaine).Where(e => e.Gravite != Gravite.Information && e.Date > vus).ToList();
    }

    public static void MarquerVus(DateTime date)
    {
        Preferences.Modifier(p => p.EvenementsVus = date);
        Vus?.Invoke();
    }

    private static void Signaler() => Application.Current?.Dispatcher.BeginInvoke(() => Change?.Invoke());

    private static void Prevenir(Veilleur veilleur, IReadOnlyList<Evenement> evenements)
    {
        switch (Retenue.Demander(DateTime.Now))
        {
            case false:
                return;
            case null:
                Notification.Afficher("Beaucoup de mouvement sur ce PC", "La suite est dans la page Supervision ; plus de notification avant un moment.", Page);
                return;
        }
        var premier = evenements[0];
        if (evenements.Count == 1)
            Notification.Afficher(premier.Titre, premier.Detail, Page);
        else
            Notification.Afficher($"{veilleur.Nom} : {evenements.Count} événements", string.Join("\n", evenements.Take(3).Select(e => e.Titre)), Page);
    }
}
