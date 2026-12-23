using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

/// <summary>Extensions des navigateurs : qui les a posées, et ce qu'elles peuvent lire. Le retrait se fait dans le navigateur.</summary>
public sealed class ExtensionsVM : ObservableObject
{
    private ExtensionNavigateur? _selection;
    private string _resume = "";
    private readonly Fraicheur _lecture = new();
    private bool _occupe;
    private string? _aChoisir;

    public ObservableCollection<ExtensionNavigateur> Extensions { get; } = [];
    public ICommand ActualiserCommande { get; }
    public ICommand GererCommande { get; }

    public ExtensionsVM()
    {
        ActualiserCommande = new CommandeAsynchrone(ChargerAsync, () => !_occupe);
        GererCommande = new Commande(Gerer, () => Selection is not null);
    }

    public ExtensionNavigateur? Selection
    {
        get => _selection;
        set => Changer(ref _selection, value);
    }

    public string Resume
    {
        get => _resume;
        private set => Changer(ref _resume, value);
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
        try { Montrer(Demonstration.Active ? Demonstration.Extensions() : await Task.Run(ExtensionsNavigateur.Lister)); }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            Suivi.NoterErreur("extensions", e);
            Resume = $"Les extensions n'ont pas pu être lues : {e.Message.Trim()}";
        }
        finally { _occupe = false; }
    }

    /// <summary>La choisit dans la liste, tout de suite ou dès qu'elle sera lue.</summary>
    public void Choisir(string id)
    {
        _aChoisir = id;
        Selection = Extensions.FirstOrDefault(e => e.Id == id);
        ChargerSiPerime();
    }

    private void Montrer(IReadOnlyList<ExtensionNavigateur> liste)
    {
        var choisie = Selection?.Id ?? _aChoisir;
        Extensions.Clear();
        foreach (var e in liste)
            Extensions.Add(e);
        Selection = Extensions.FirstOrDefault(e => e.Id == choisie);
        int partout = liste.Count(e => e is { ToutLire: true, Active: true });
        Resume = liste.Count == 0 ? "Aucune extension trouvée."
            : $"{Mots.Nombre(liste.Count, "extension")}, {liste.Count(e => e.Active)} en service."
                + (partout > 0 ? $" {Mots.Nombre(partout, "peut lire", "peuvent lire")} toutes les pages que tu ouvres." : "");
    }

    /// <summary>Les navigateurs refusent qu'un autre programme ouvre leurs pages de réglages : l'adresse part au presse-papier.</summary>
    private void Gerer()
    {
        var (executable, page) = ExtensionsNavigateur.PageDeGestion(Selection!);
        try
        {
            PressePapiers.Copier(page);
            Lancement.Ouvrir(executable);
            Resume = $"Adresse copiée. Colle-la dans la barre d'adresse {De(Selection!.Navigateur)} : elle mène à « {Selection.Nom} », et au bouton pour la retirer.";
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            Resume = $"{Selection!.Navigateur} ne s'est pas ouvert. Ouvre-le, puis colle l'adresse copiée : {page}";
        }
    }

    private static string De(string navigateur) => "AEIOU".Contains(navigateur[0]) ? $"d'{navigateur}" : $"de {navigateur}";
}
