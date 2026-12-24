using System.IO;
using System.Windows.Input;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.App.VuesModeles;

public sealed record AvisFamilleVM(string Texte, bool EstAlerte, bool EstBon);

public sealed class PcVM(ResumePc resume)
{
    public string Nom => resume.Affiche + (resume.EstCePc ? " (ce PC)" : "");
    public string Date => $"Résumé du {resume.Date:dd/MM/yyyy à HH:mm}";
    public IReadOnlyList<AvisFamilleVM> Avis { get; } = PcDeLaFamille.Juger(resume, DateTime.Now).Select(a => new AvisFamilleVM(a.Texte, a.Niveau == Niveau.Alerte, a.Niveau == Niveau.Bon)).ToList();
    public string Place => string.Join("   ", resume.Disques.Select(d => $"{d.Nom} {FormatTaille.Texte(d.Libre)} libres sur {FormatTaille.Texte(d.Total)}"));
    public bool EstAlerte => Avis.Any(a => a.EstAlerte);

    public override string ToString() => $"{Nom}. {string.Join(" ", Avis.Select(a => a.Texte))}";
}

/// <summary>Les PC de la maison, chacun résumé en deux lignes par lui-même.</summary>
public sealed class FamilleVM : ObservableObject
{
    private ReglageFamille? _reglage = Preferences.Lire().Famille;
    private IReadOnlyList<PcVM> _pcs = [];
    private string _message = "", _apercu = "", _nom = "";
    private bool _occupe;

    public bool Participe => Demonstration.Active || _reglage is { Participe: true };
    public string Dossier => Demonstration.Active ? @"\\salon\Partage" : _reglage?.Dossier ?? "";
    public IReadOnlyList<PcVM> Pcs { get => _pcs; private set => Changer(ref _pcs, value); }
    public string Message { get => _message; private set => Changer(ref _message, value); }

    /// <summary>Le résumé de ce PC, mot pour mot : on voit ce qui part avant de le laisser partir.</summary>
    public string Apercu { get => _apercu; private set => Changer(ref _apercu, value); }

    public string Nom
    {
        get => _nom;
        set => Changer(ref _nom, value);
    }

    public bool Prevenir
    {
        get => _reglage?.Prevenir ?? true;
        set => Regler(f => f.Prevenir = value);
    }

    public ICommand ChoisirCommande { get; }
    public ICommand ActualiserCommande { get; }
    public ICommand RenommerCommande { get; }
    public ICommand QuitterCommande { get; }
    public ICommand OuvrirCommande { get; }

    public FamilleVM()
    {
        ChoisirCommande = new CommandeAsynchrone(ChoisirAsync, () => !_occupe);
        ActualiserCommande = new CommandeAsynchrone(() => DeposerEtLireAsync(true), () => !_occupe && Participe);
        RenommerCommande = new CommandeAsynchrone(() =>
        {
            Regler(f => f.Nom = Nom.Trim());
            return DeposerEtLireAsync(true);
        }, () => !_occupe && Participe && Nom.Trim() != (_reglage?.Nom ?? ""));
        QuitterCommande = new CommandeAsynchrone(QuitterAsync, () => !_occupe && Participe);
        OuvrirCommande = new Commande(() => Lancement.Ouvrir(Dossier), () => Participe && !Demonstration.Active);
    }

    public void Ouvrir()
    {
        _reglage = Preferences.Lire().Famille;
        Nom = _reglage?.Nom ?? "";
        if (Demonstration.Active)
        {
            Nom = "PC du salon";
            Pcs = Demonstration.Famille().Select(r => new PcVM(r)).ToList();
            Apercu = PcDeLaFamille.Texte(Demonstration.Famille()[0]);
        }
        else
        {
            Apercu = PcDeLaFamille.Texte(ResumeDuPc());
            if (Participe && !_occupe)
                _ = DeposerEtLireAsync(false);
        }
        Signaler("");
    }

    internal static ResumePc ResumeDuPc()
    {
        var p = Preferences.Lire();
        return PcDeLaFamille.Etablir(p.Famille?.Nom ?? "", p.Sauvegardes, DisquesPleins.Lister(), DerniereVerification.Lire(), DateTime.Now);
    }

    private void Regler(Action<ReglageFamille> changement)
    {
        _reglage = Preferences.Modifier(p => changement(p.Famille ??= new())).Famille;
        Signaler("");
    }

    private async Task ChoisirAsync()
    {
        var dialogue = new OpenFolderDialog { Title = Langue.T("Dossier partagé par les PC de la maison") };
        if (dialogue.ShowDialog() != true)
            return;
        // La lettre d'un dossier réseau est à la session : son vrai chemin marche aussi en administrateur.
        var dossier = Volumes.CheminReseau(dialogue.FolderName) ?? dialogue.FolderName;
        Regler(f => (f.Dossier, f.DernierDepot) = (dossier, null));
        await DeposerEtLireAsync(true);
    }

    private async Task DeposerEtLireAsync(bool tout)
    {
        _occupe = true;
        Message = "Lecture du dossier partagé…";
        try
        {
            var dossier = Dossier;
            var (pcs, erreur) = await Task.Run(() =>
            {
                var echec = tout || PcDeLaFamille.DepotDu(Preferences.Lire().Famille!, DateTime.Now) ? VeilleFamille.Deposer() : null;
                return (PcDeLaFamille.Lire(dossier), echec);
            });
            Pcs = (pcs ?? []).Select(r => new PcVM(r)).ToList();
            Apercu = PcDeLaFamille.Texte(ResumeDuPc());
            Message = pcs is null ? $"{dossier} ne répond pas : le PC ou le boîtier qui le partage est peut-être éteint."
                : erreur ?? (pcs.Count < 2 ? "Fais la même chose sur les autres PC, avec ce même dossier : ils apparaîtront ici." : "");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Message = $"Dossier illisible : {e.Message}"; }
        finally
        {
            _occupe = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private async Task QuitterAsync()
    {
        _occupe = true;
        var dossier = Dossier;
        try
        {
            await Task.Run(() => PcDeLaFamille.Retirer(dossier));
            Message = "Ce PC ne dépose plus de résumé, et le sien a été retiré.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Message = $"Ce PC ne dépose plus de résumé, mais le dernier est resté : {e.Message}"; }
        finally { _occupe = false; }
        Regler(f => f.Dossier = "");
        Pcs = [];
        CommandManager.InvalidateRequerySuggested();
    }
}

/// <summary>Dépose le résumé de ce PC quatre fois par jour, et dit une fois par semaine au plus qu'un autre a besoin de quelque chose.</summary>
internal static class VeilleFamille
{
    private static System.Windows.Threading.DispatcherTimer? _minuteur;

    public static void Demarrer()
    {
        _minuteur = new() { Interval = TimeSpan.FromMinutes(6) };
        _minuteur.Tick += async (_, _) =>
        {
            _minuteur.Interval = TimeSpan.FromHours(1);
            if (await Task.Run(Passer) is { } annonce)
                Notification.Afficher("Un PC de la maison a besoin de toi", annonce, PcDeLaFamille.Page);
        };
        _minuteur.Start();
    }

    /// <summary>Rend ce qu'il y a à annoncer. Sert aussi au passage de la sauvegarde, sur un PC où la fenêtre ne s'ouvre jamais.</summary>
    public static string? Passer()
    {
        var maintenant = DateTime.Now;
        if (Preferences.Lire().Famille is not { } f || !PcDeLaFamille.DepotDu(f, maintenant) || Deposer() is not null)
            return null;
        try
        {
            if (PcDeLaFamille.Lire(f.Dossier) is not { } pcs || PcDeLaFamille.Annoncer(f, pcs, maintenant) is not { } annonce)
                return null;
            Preferences.Modifier(p => p.Famille!.DernierAvis = maintenant);
            return annonce;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Suivi.NoterErreur("famille", e); return null; }
    }

    /// <summary>Nul si c'est fait, sinon la raison.</summary>
    public static string? Deposer()
    {
        try
        {
            var dossier = Preferences.Lire().Famille!.Dossier;
            PcDeLaFamille.Deposer(dossier, FamilleVM.ResumeDuPc());
            Preferences.Modifier(p => p.Famille!.DernierDepot = DateTime.Now);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Suivi.NoterErreur("famille", e);
            return $"Le résumé de ce PC n'a pas pu être déposé : {e.Message}";
        }
    }
}
