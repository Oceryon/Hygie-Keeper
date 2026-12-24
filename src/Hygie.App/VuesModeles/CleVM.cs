using System.IO;
using System.Windows.Input;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.App.VuesModeles;

/// <summary>Un disque et ce que sa clé de récupération est devenue.</summary>
public sealed class DisqueACleVM(DisqueChiffre disque, CleNotee? notee, CleVM page) : ObservableObject
{
    private readonly AvisCle _avis = CleDeSecours.Juger(disque, notee);
    private string _saisi = "";

    public DisqueChiffre Disque => disque;
    public string Titre => disque.EstWindows ? $"{disque.Lettre} (Windows)" : disque.Lettre;
    public string Texte => _avis.Texte;
    public bool EstAlerte => _avis.Niveau == Niveau.Alerte;
    public bool EstBon => _avis.Niveau == Niveau.Bon;
    public bool AUneCle => disque.Cles.Count > 0;
    public string Identifiants => $"Identifiant : {string.Join(", ", disque.Cles.Select(CleDeSecours.Court))}";

    public string Saisi { get => _saisi; set => Changer(ref _saisi, value); }

    public ICommand CopierCommande { get; } = new CommandeAsynchrone(() => page.CopierAsync(disque), () => disque.Cles.Count > 0 && !page.Occupe);
    public ICommand VerifierCommande => field ??= new Commande(() => page.Verifier(disque, Saisi), () => Saisi.Trim().Length >= 8);

    public override string ToString() => $"{Titre}. {Texte}";
}

/// <summary>La clé que Windows réclamera un mauvais jour : existe-t-elle, et est-elle ailleurs que dans ce PC ?</summary>
public sealed class CleVM : ObservableObject
{
    private IReadOnlyList<DisqueACleVM> _disques = [];
    private string _message = "";
    private bool _occupe;

    public IReadOnlyList<DisqueACleVM> Disques { get => _disques; private set => Changer(ref _disques, value); }
    /// <summary>Vide sur un PC personnel.</summary>
    public string MentionEntreprise => Entreprise.Gere ? $"Ce PC est géré par {Entreprise.Nom}, qui garde en principe cette clé : demande-la-lui le jour venu, et ne la copie pas sans son accord." : "";

    public string Message { get => _message; private set => Changer(ref _message, value); }
    public bool Occupe { get => _occupe; private set => Changer(ref _occupe, value); }

    /// <summary>Seul un administrateur lit l'identifiant, et il n'y a rien à lire d'un PC qui n'est pas chiffré.</summary>
    public bool ManqueAdmin => !Demonstration.Active && Disques.Any(d => d.Disque.Etat == EtatChiffrement.Cache);

    public ICommand ActualiserCommande { get; }
    public ICommand RelancerEnAdminCommande { get; } = new Commande(Elevation.Relancer);
    public ICommand MicrosoftCommande { get; } = new Commande(() => Lancement.Ouvrir(CleDeSecours.PageMicrosoft));
    public ICommand WindowsCommande { get; } = new Commande(() =>
    {
        if (Volumes.SaitChiffrer())
            Lancement.Ouvrir(OutilsWindows.Chemin("control.exe"), "/name Microsoft.BitLockerDriveEncryption");
        else
            Lancement.Ouvrir("ms-settings:deviceencryption");
    });

    public CleVM() => ActualiserCommande = new CommandeAsynchrone(() => LireAsync(""), () => !Occupe);

    public void Ouvrir()
    {
        if (Demonstration.Active)
        {
            var (disques, notee) = Demonstration.Cles();
            Disques = disques.Select(d => new DisqueACleVM(d, d.EstWindows ? null : notee, this)).ToList();
        }
        else if (!Occupe)
            _ = LireAsync("");
    }

    private async Task LireAsync(string dit)
    {
        Occupe = true;
        if (Disques.Count == 0)
            Message = "Windows dit quels disques sont chiffrés…";
        try
        {
            var lus = await Task.Run(CleDeSecours.Lire);
            var p = Preferences.Lire();
            Disques = lus.OrderByDescending(d => d.EstWindows).Select(d => new DisqueACleVM(d, CleDeSecours.Notee(p, d), this)).ToList();
            Message = dit;
        }
        catch (Exception e) when (ErreurWindows.Est(e)) { Message = $"Windows n'a pas répondu : {e.Message.Trim()}"; }
        finally
        {
            Occupe = false;
            Signaler(nameof(ManqueAdmin));
            CommandManager.InvalidateRequerySuggested();
        }
    }

    internal async Task CopierAsync(DisqueChiffre disque)
    {
        if (Demonstration.Active)
            return;
        var dialogue = new SaveFileDialog
        {
            Title = Langue.T("Où mettre la clé de récupération"), Filter = Langue.T("Texte (*.txt)|*.txt"),
            FileName = Langue.T($"Clé de récupération {disque.Lettre[..1]} {CleDeSecours.Court(disque.Cles[0])}") + ".txt",
        };
        if (dialogue.ShowDialog() != true)
            return;
        var fichier = dialogue.FileName;
        Occupe = true;
        string dit;
        try
        {
            await Task.Run(() => CleDeSecours.Copier(disque, fichier, DateTime.Now));
            dit = "Clé écrite et relue. Range ce support ailleurs que près du PC : qui l'a peut lire le disque.";
        }
        catch (Exception e) when (ErreurWindows.Est(e)) { dit = $"Clé pas enregistrée. {e.Message.Trim()}"; }
        await LireAsync(dit);
    }

    internal void Verifier(DisqueChiffre disque, string saisi)
    {
        if (Demonstration.Active)
            return;
        if (CleDeSecours.Reconnaitre(disque, saisi) is { } identifiant)
        {
            CleDeSecours.Noter(disque, identifiant, false, DateTime.Now);
            _ = LireAsync("C'est bien elle : ta copie ouvrira ce disque.");
        }
        else
            Message = "Cette copie n'est pas celle de ce disque : son identifiant ne correspond à aucune clé. C'est peut-être celle d'un autre PC, ou une ancienne.";
    }
}
