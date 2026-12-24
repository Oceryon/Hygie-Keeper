using Hygie.Coeur.Systeme;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using Hygie.Coeur.Protection;

namespace Hygie.App.VuesModeles;

public sealed class DossierProtegeVM(DossierProtege dossier)
{
    public DossierProtege Dossier => dossier;
    public string Chemin => dossier.Chemin;
    public string Mode => string.Join(", ", new[]
    {
        dossier.Masque ? "masqué" : null, dossier.Verrouille ? "verrouillé" : null, dossier.Chiffre ? "chiffré" : null,
    }.OfType<string>());

    public bool Existe => Directory.Exists(dossier.Chemin);

    public bool EstProtege => Existe
        && (!dossier.Verrouille || GestionnaireProtection.EstVerrouille(dossier.Chemin))
        && (!dossier.Masque || new DirectoryInfo(dossier.Chemin).Attributes.HasFlag(FileAttributes.Hidden))
        && (!dossier.Chiffre || new DirectoryInfo(dossier.Chemin).Attributes.HasFlag(FileAttributes.Encrypted));

    // Un dossier seulement chiffré s'utilise tel quel : il n'y a rien à ouvrir ni à refermer.
    public bool PeutOuvrir => EstProtege && (dossier.Masque || dossier.Verrouille);
    public bool EstOuvert => Existe && !EstProtege;
    public string Etat => !Existe ? "Introuvable (déplacé ou renommé ?)" : EstProtege ? $"Protégé, {Mode}" : "Ouvert : pense à le refermer";
}

public sealed class ProtectionVM : Section
{
    private readonly GestionnaireProtection _gestionnaire = new(GestionnaireProtection.FichierParDefaut);
    private string _message = "";
    private bool _masquer = true;
    private bool _verrouiller = true;
    private bool _chiffrer;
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

    public bool Chiffrer
    {
        get => _chiffrer;
        set => Changer(ref _chiffrer, value);
    }

    public bool Occupe
    {
        get => _occupe;
        private set => Changer(ref _occupe, value);
    }

    public ProtectionVM()
    {
        AjouterCommande = new CommandeAsynchrone(AjouterAsync, () => EstOuvert && !Occupe && (Masquer || Verrouiller || Chiffrer));
        OuvrirDossierCommande = new Commande(o => _ = AgirAsync(o, d => _gestionnaire.Ouvrir(d.Dossier), true), () => !Occupe);
        RefermerCommande = new Commande(o => _ = AgirAsync(o, d => _gestionnaire.Refermer(d.Dossier), false), () => !Occupe);
        RetirerCommande = new Commande(o =>
        {
            if (o is DossierProtegeVM d && MessageBox.Show(!d.Existe
                        ? $"{d.Chemin} est introuvable. Le retirer de la liste ?\n\nS'il a seulement été déplacé ou renommé, il garde sa protection : "
                            + $"remets-le d'abord à sa place, ou lève son verrou plus tard dans un terminal par la commande\n{GestionnaireProtection.CommandeDeSecours("nouveau chemin")}"
                        : $"Retirer la protection de {d.Chemin} ?\n\nLe dossier redevient visible et accessible."
                            + (d.Dossier.Chiffre ? " Son contenu est déchiffré, ce qui peut prendre du temps." : ""),
                    "Dossiers protégés", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
                _ = AgirAsync(d, x => _gestionnaire.Retirer(x.Dossier), false);
        }, () => !Occupe);
        FermerCommande = new Commande(Desactiver, () => EstOuvert);
    }

    public override void Activer()
    {
        Relire();
        if (_gestionnaire.Avarie is { } avarie)
            Message = avarie;
    }

    /// <summary>Quitter la page referme la session : il faudra redonner le mot de passe.</summary>
    public override void Desactiver()
    {
        _gestionnaire.Fermer();
        // Le dernier message nomme souvent un dossier protégé.
        Message = "";
        Relire();
    }

    private void Relire()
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
            Message = "Mot de passe enregistré. Il n'est stocké que sous forme d'empreinte : en cas d'oubli, Hygie ne peut pas le retrouver.";
        }
        catch (ArgumentException e) { Message = e.Message; }
        finally { Occupe = false; }
        Relire();
    }

    public async Task OuvrirAsync(string motDePasse)
    {
        Occupe = true;
        try
        {
            Message = await Task.Run(() => _gestionnaire.Ouvrir(motDePasse)) ? "" : "Mot de passe incorrect.";
        }
        finally { Occupe = false; }
        Relire();
    }

    private async Task AjouterAsync()
    {
        var dialogue = new OpenFolderDialog { Title = Langue.T("Dossier à protéger") };
        if (dialogue.ShowDialog() != true)
            return;
        var dossier = dialogue.FolderName;
        bool masquer = Masquer, verrouiller = Verrouiller, chiffrer = Chiffrer;
        Occupe = true;
        try
        {
            if (chiffrer && !await PreparerChiffrementAsync(dossier))
                return;
            Message = chiffrer ? "Chiffrement par Windows…" : "";
            await Task.Run(() => _gestionnaire.Proteger(dossier, masquer, verrouiller, chiffrer));
            Message = $"{dossier} est protégé." + Laisses();
            // La supervision a pu en parler avant aujourd'hui.
            try
            {
                await Task.Run(() =>
                {
                    Ronde.Journal.Retirer([dossier]);
                    Hygie.Coeur.Suggestions.RelevesEspace.Retirer([dossier]);
                });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Message += " Le journal de supervision n'a pas pu être purgé de son nom."; }
        }
        catch (Exception e) when (EstPrevue(e)) { Message = e.Message; }
        finally
        {
            Occupe = false;
            Relire();
        }
    }

    /// <summary>Vrai si la clé a sa sauvegarde, faite maintenant au besoin. Sans elle, rien n'est chiffré.</summary>
    private async Task<bool> PreparerChiffrementAsync(string dossier)
    {
        if (!ChiffrementEfs.Disponible(dossier))
        {
            Message = "Ce lecteur ne gère pas le chiffrement de Windows (EFS) : il faut un volume NTFS.";
            return false;
        }
        Message = "Recherche de la clé de chiffrement de ton compte…";
        using var certificat = await Task.Run(ChiffrementEfs.CertificatEnService);
        if (ChiffrementEfs.EstExporte(certificat))
            return true;
        if (new FenetreCertificat(certificat, dossier) { Owner = Application.Current.MainWindow }.ShowDialog() == true)
            return true;
        Message = "Sans sauvegarde de la clé, rien n'a été chiffré.";
        return false;
    }

    private string Laisses() => _gestionnaire.Laisses is { Count: > 0 } l
        ? $" {Mots.Nombre(l.Count, "élément ouvert ou refusé non chiffré", "éléments ouverts ou refusés non chiffrés")}, dont {l[0]} : ce sera fait à la prochaine fermeture du dossier."
        : "";

    private static bool EstPrevue(Exception e) =>
        e is InvalidOperationException or IOException or UnauthorizedAccessException or NotSupportedException
            or System.Security.Cryptography.CryptographicException;

    private async Task AgirAsync(object? o, Action<DossierProtegeVM> action, bool montrer)
    {
        if (o is not DossierProtegeVM d)
            return;
        Occupe = true;
        try
        {
            await Task.Run(() => action(d));
            Message = Laisses().TrimStart();
            if (montrer)
                Lancement.Ouvrir("explorer.exe", $"\"{d.Chemin}\"");
        }
        catch (Exception e) when (EstPrevue(e))
        {
            Message = e.Message + (d.Dossier.Verrouille ? $"\nEn dernier recours, dans un terminal : {GestionnaireProtection.CommandeDeSecours(d.Chemin)}" : "");
        }
        finally
        {
            Occupe = false;
            Relire();
        }
    }
}
