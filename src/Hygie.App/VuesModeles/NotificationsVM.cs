using System.ComponentModel;
using System.Windows.Input;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

/// <summary>Les sites autorisés à envoyer des notifications. Hygie les montre ; c'est dans le navigateur que ce droit se retire.</summary>
public sealed class NotificationsVM : ObservableObject
{
    private readonly Fraicheur _lecture = new();
    private IReadOnlyList<SiteNotifiant> _sites = [];
    private SiteNotifiant? _selection;
    private string _resume = "";
    private bool _occupe;

    public ICommand ActualiserCommande { get; }
    public ICommand GererCommande { get; }
    public IReadOnlyList<SiteNotifiant> Sites { get => _sites; private set => Changer(ref _sites, value); }
    public SiteNotifiant? Selection { get => _selection; set => Changer(ref _selection, value); }
    public string Resume { get => _resume; private set => Changer(ref _resume, value); }

    public NotificationsVM()
    {
        ActualiserCommande = new CommandeAsynchrone(ChargerAsync, () => !_occupe);
        GererCommande = new Commande(Gerer, () => Selection is not null);
    }

    public void ChargerSiPerime()
    {
        if (!_occupe && _lecture.EstPerimee)
            _ = ChargerAsync();
    }

    private async Task ChargerAsync()
    {
        _lecture.Noter();
        _occupe = true;
        try
        {
            var manquees = new List<string>();
            var choisi = Selection;
            Sites = Demonstration.Active ? Demonstration.SitesNotifiants() : await Task.Run(() => NotificationsSites.Lister(manquees));
            Selection = Sites.FirstOrDefault(s => s == choisi);
            Resume = (Sites.Count == 0 ? "Aucun site trouvé." : $"{Mots.Nombre(Sites.Count, "site autorisé")}. Choisis-en un pour le retirer.")
                + (manquees.Count == 0 ? "" : $" {Lectures.Dire(manquees)}");
        }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            Suivi.NoterErreur("notifications", e);
            Resume = $"Les réglages des navigateurs n'ont pas pu être lus : {e.Message.Trim()}";
        }
        finally { _occupe = false; }
    }

    /// <summary>Les navigateurs refusent qu'un autre programme ouvre leurs pages de réglages : l'adresse part au presse-papier.</summary>
    private void Gerer()
    {
        var site = Selection!;
        var (executable, page, suite) = NotificationsSites.PageDeGestion(site.Navigateur);
        if (Demonstration.Active)
            return;
        try
        {
            PressePapiers.Copier(page);
            Lancement.Ouvrir(executable);
            Resume = $"Adresse copiée. Colle-la dans la barre d'adresse de ton navigateur ({site.Navigateur}) ; {suite}.";
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            Resume = $"{site.Navigateur} ne s'est pas ouvert. Ouvre-le, puis colle l'adresse copiée : {page}";
        }
    }
}
