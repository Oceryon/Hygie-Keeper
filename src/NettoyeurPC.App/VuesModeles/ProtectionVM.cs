using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using NettoyeurPC.Coeur.Protection;

namespace NettoyeurPC.App.VuesModeles;

public sealed class DossierProtegeVM(DossierProtege dossier)
{
    public DossierProtege Dossier => dossier;
    public string Chemin => dossier.Chemin;
    public string Mode => (dossier.Masque, dossier.Verrouille) switch
    {
        (true, true) => "masqué et verrouillé",
        (true, false) => "masqué",
        _ => "verrouillé",
    };

    public bool Existe => Directory.Exists(dossier.Chemin);

    public bool EstProtege => Existe
        && (!dossier.Verrouille || GestionnaireProtection.EstVerrouille(dossier.Chemin))
        && (!dossier.Masque || new DirectoryInfo(dossier.Chemin).Attributes.HasFlag(FileAttributes.Hidden));

    public bool EstOuvert => Existe && !EstProtege;
    public string Etat => !Existe ? "Introuvable (déplacé ou renommé ?)" : EstProtege ? $"Protégé, {Mode}" : "Ouvert : pense à le refermer";
}

public sealed class ProtectionVM : Section
{
    private readonly GestionnaireProtection _gestionnaire = new(GestionnaireProtection.FichierParDefaut);
    private string _message = "";
    private bool _masquer = true;
    private bool _verrouiller = true;
    private bool _occupe;

    public override string Titre => "Dossiers protégés";
    public override string Icone => "";

    public ObservableCollection<DossierProtegeVM> Dossiers { get; } = [];

    public bool EstConfigure => _gestionnaire.EstConfigure;
    public bool EstOuvert => _gestionnaire.EstOuvert;
    public bool DemandeCreation => !EstConfigure;
    public bool DemandeOuverture => EstConfigure && !EstOuvert;

    public ICommand AjouterCommande { get; }
    public ICommand OuvrirDossierCommande { get; }
    public ICommand RefermerCommande { get; }
    public ICommand RetirerCommande { get; }
    public ICommand FermerCommande { get; }

    public string Message
    {
        get => _message;
        private set => Changer(ref _message, value);
    }

    public bool Masquer
    {
        get => _masquer;
        set => Changer(ref _masquer, value);
    }

    public bool Verrouiller
    {
        get => _verrouiller;
        set => Changer(ref _verrouiller, value);
    }

    public bool Occupe
    {
        get => _occupe;
        private set => Changer(ref _occupe, value);
    }

    public ProtectionVM()
    {
        AjouterCommande = new Commande(Ajouter, () => EstOuvert && !Occupe && (Masquer || Verrouiller));
        OuvrirDossierCommande = new Commande(o => Agir(o, d => _gestionnaire.Ouvrir(d.Dossier), true));
        RefermerCommande = new Commande(o => Agir(o, d => _gestionnaire.Refermer(d.Dossier), false));
        RetirerCommande = new Commande(o =>
        {
            if (o is DossierProtegeVM d && MessageBox.Show($"Retirer la protection de {d.Chemin} ?\n\nLe dossier redevient visible et accessible.",
                    "Dossiers protégés", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
                Agir(d, x => _gestionnaire.Retirer(x.Dossier), false);
        });
        FermerCommande = new Commande(() => { _gestionnaire.Fermer(); Rafraichir(); }, () => EstOuvert);
    }

    public override void Activer() => Rafraichir();

    /// <summary>Quitter la page referme la session : il faudra redonner le mot de passe.</summary>
    public override void Desactiver()
    {
        _gestionnaire.Fermer();
        Rafraichir();
    }

    private void Rafraichir()
    {
        Signaler(nameof(EstConfigure));
        Signaler(nameof(EstOuvert));
        Signaler(nameof(DemandeCreation));
        Signaler(nameof(DemandeOuverture));
        Dossiers.Clear();
        if (EstOuvert)
            foreach (var d in _gestionnaire.Dossiers)
                Dossiers.Add(new DossierProtegeVM(d));
        CommandManager.InvalidateRequerySuggested();
    }

    public async Task DefinirAsync(string motDePasse, string confirmation)
    {
        if (motDePasse != confirmation)
        {
            Message = "Les deux saisies ne correspondent pas.";
            return;
        }
        Occupe = true;
        try
        {
            await Task.Run(() => _gestionnaire.DefinirMotDePasse(motDePasse));
            Message = "Mot de passe enregistré. Il n'est stocké que sous forme d'empreinte : en cas d'oubli, NettoyeurPC ne peut pas le retrouver.";
        }
        catch (ArgumentException e) { Message = e.Message; }
        finally { Occupe = false; }
        Rafraichir();
    }

    public async Task OuvrirAsync(string motDePasse)
    {
        Occupe = true;
        try
        {
            Message = await Task.Run(() => _gestionnaire.Ouvrir(motDePasse)) ? "" : "Mot de passe incorrect.";
        }
        finally { Occupe = false; }
        Rafraichir();
    }

    private void Ajouter()
    {
        var dialogue = new OpenFolderDialog { Title = "Dossier à protéger" };
        if (dialogue.ShowDialog() != true)
            return;
        try
        {
            _gestionnaire.Proteger(dialogue.FolderName, Masquer, Verrouiller);
            Message = $"{dialogue.FolderName} est protégé.";
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Message = e.Message;
        }
        Rafraichir();
    }

    private void Agir(object? o, Action<DossierProtegeVM> action, bool montrer)
    {
        if (o is not DossierProtegeVM d)
            return;
        try
        {
            action(d);
            Message = "";
            if (montrer)
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{d.Chemin}\"") { UseShellExecute = true });
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Message = $"{e.Message}\nEn dernier recours, dans un terminal : {GestionnaireProtection.CommandeDeSecours(d.Chemin)}";
        }
        Rafraichir();
    }
}
