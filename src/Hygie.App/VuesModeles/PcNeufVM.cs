using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Registre;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

/// <summary>Une case de l'onglet « PC neuf » : un logiciel, un réglage de Windows ou un dossier à remettre.</summary>
public class ARemettreVM(string nom, string detail, bool coche, bool possible) : ObservableObject
{
    private bool _estCoche = coche && possible;
    private bool _possible = possible;
    private string _detail = detail;

    public string Nom => nom;

    public string Detail
    {
        get => _detail;
        set => Changer(ref _detail, value);
    }

    /// <summary>Faux quand il n'y a plus rien à faire, ou que Windows le refuserait.</summary>
    public bool Possible
    {
        get => _possible;
        set
        {
            if (Changer(ref _possible, value) && !value)
                EstCoche = false;
        }
    }

    public bool EstCoche
    {
        get => _estCoche;
        set => Changer(ref _estCoche, value);
    }

    public override string ToString() => $"{Nom}, {Detail}";
}

public sealed class LogicielARemettreVM(LogicielCarnet logiciel, bool present)
    : ARemettreVM(logiciel.Nom, present ? "Déjà là" : logiciel.VientSeul ? "Posé par Windows ou par un autre logiciel" : logiciel.Id, !logiciel.VientSeul, !present)
{
    public LogicielCarnet Logiciel => logiciel;
}

public sealed class ReglageARemettreVM(Reglage reglage, bool possible)
    : ARemettreVM(reglage.Nom, possible ? reglage.Groupe : "Demande Hygie en administrateur", true, possible)
{
    public Reglage Reglage => reglage;
}

public sealed class DossierARemettreVM(DossierARendre dossier) : ARemettreVM(dossier.Nom, $"vers {dossier.Cible}", true, true)
{
    public DossierARendre Dossier => dossier;
}

/// <summary>
/// Onglet « PC neuf » de la page Sauvegarde : lire le carnet qu'un autre PC a laissé avec sa sauvegarde, et remettre ici ses
/// logiciels, ses réglages et ses fichiers. Rien ne se fait sans case cochée ni bouton.
/// </summary>
public sealed class PcNeufVM : ObservableObject
{
    private const string FiltreCarnet = "Carnet du PC (*.json)|*.json";

    private readonly GestionnaireReglages _gestionnaire = new(SourcesRegistre.Systeme());
    private SauvegardeTrouvee? _choisie;
    private string _resume = "";
    private string _message = "";
    private string _avancement = "";
    private string _sansWinget = "";
    private bool _occupe;
    private bool _lu;
    private CancellationTokenSource? _annulation;

    public ObservableCollection<SauvegardeTrouvee> Sauvegardes { get; } = [];
    public ObservableCollection<LogicielARemettreVM> Logiciels { get; } = [];
    public ObservableCollection<ReglageARemettreVM> Reglages { get; } = [];
    public ObservableCollection<DossierARemettreVM> Dossiers { get; } = [];

    public ICommand ChercherCommande { get; }
    public ICommand OuvrirCommande { get; }
    public ICommand EcrireCommande { get; }
    public ICommand InstallerCommande { get; }
    public ICommand ReglerCommande { get; }
    public ICommand ReprendreHygieCommande { get; }
    public ICommand RendreCommande { get; }
    public ICommand ArreterCommande { get; }

    public PcNeufVM()
    {
        ChercherCommande = new CommandeAsynchrone(ChercherAsync, () => !Occupe);
        OuvrirCommande = new CommandeAsynchrone(OuvrirAsync, () => !Occupe);
        EcrireCommande = new CommandeAsynchrone(EcrireAsync, () => !Occupe);
        InstallerCommande = new CommandeAsynchrone(InstallerAsync, () => !Occupe && Logiciels.Any(l => l.EstCoche));
        ReglerCommande = new Commande(Regler, () => !Occupe && Reglages.Any(r => r.EstCoche));
        ReprendreHygieCommande = new Commande(ReprendreHygie, () => !Occupe && Choisie?.Carnet?.Hygie is not null);
        RendreCommande = new CommandeAsynchrone(RendreAsync, () => !Occupe && Dossiers.Any(d => d.EstCoche));
        ArreterCommande = new Commande(() => _annulation?.Cancel(), () => _annulation is { IsCancellationRequested: false });
    }

    public SauvegardeTrouvee? Choisie
    {
        get => _choisie;
        set
        {
            // La liste se vide avant de se remplir : ce n'est pas un choix.
            if (value is not null && Changer(ref _choisie, value))
                _ = MontrerAsync(value);
        }
    }

    /// <summary>Ce que le carnet contient, ou pourquoi il n'y en a pas.</summary>
    public string Resume
    {
        get => _resume;
        private set => Changer(ref _resume, value);
    }

    /// <summary>Ce que le dernier bouton a fait.</summary>
    public string Message
    {
        get => _message;
        private set => Changer(ref _message, value);
    }

    public string Avancement
    {
        get => _avancement;
        private set => Changer(ref _avancement, value);
    }

    /// <summary>Les logiciels que winget ne connaît pas : au moins savoir lesquels chercher.</summary>
    public string SansWinget
    {
        get => _sansWinget;
        private set => Changer(ref _sansWinget, value);
    }

    public bool Occupe
    {
        get => _occupe;
        private set => Changer(ref _occupe, value);
    }

    public bool ADesLogiciels => Logiciels.Count > 0;
    public bool ADesReglages => Reglages.Count > 0;
    public bool ADesDossiers => Dossiers.Count > 0;
    public bool AHygie => Choisie?.Carnet?.Hygie is not null;

    /// <summary>Première visite de l'onglet : regarde les disques branchés.</summary>
    public void Ouvrir()
    {
        if (!_lu && !Occupe)
            _ = ChercherAsync();
    }

    private async Task ChercherAsync()
    {
        _lu = true;
        Occupe = true;
        Message = "";
        Resume = "Recherche d'une sauvegarde sur les disques branchés…";
        try
        {
            var trouvees = Demonstration.Active ? [Demonstration.AncienPc()] : await Task.Run(() => CarnetPc.Chercher(
                Volumes.Lister().Select(l => l.Racine).Concat(Preferences.Lire().Sauvegardes.Where(s => s.EstReseau).Select(s => Volumes.Retrouver(s.Volume)).OfType<string>())));
            Sauvegardes.Clear();
            foreach (var s in trouvees)
                Sauvegardes.Add(s);
        }
        finally { Occupe = false; }
        _choisie = null;
        if (Sauvegardes.Count > 0)
            Choisie = Sauvegardes[0];
        else
        {
            Vider();
            Resume = "Aucune sauvegarde d'Hygie sur les disques branchés. Branche celui de l'ancien PC puis « Chercher », ou ouvre un carnet enregistré ailleurs.";
        }
        Signaler(nameof(Choisie));
    }

    private void Vider()
    {
        Logiciels.Clear();
        Reglages.Clear();
        Dossiers.Clear();
        SansWinget = "";
        Signaler("");
    }

    private async Task MontrerAsync(SauvegardeTrouvee sauvegarde)
    {
        Vider();
        Occupe = true;
        Resume = "Comparaison avec ce PC…";
        try
        {
            HashSet<string> presents = new(StringComparer.OrdinalIgnoreCase);
            if (sauvegarde.Carnet is { Logiciels.Count: > 0 })
                try
                {
                    foreach (var l in Demonstration.Active ? Demonstration.DejaInstalles() : await MisesAJour.ListerInstallesAsync())
                        presents.UnionWith([l.Id, l.Nom]);
                }
                // On ne saura pas ce qui est déjà là ; winget le dira logiciel par logiciel.
                catch (Exception e) when (e is InvalidOperationException or Win32Exception) { Message = $"winget ne répond pas : {e.Message}"; }
            // Un autre choix a été fait pendant la lecture.
            if (Choisie != sauvegarde)
                return;
            if (sauvegarde.Carnet is { } carnet)
            {
                foreach (var l in carnet.Logiciels.Where(l => l.Id.Length > 0).OrderBy(l => presents.Contains(l.Id)).ThenBy(l => l.VientSeul).ThenBy(l => l.Nom, StringComparer.CurrentCultureIgnoreCase))
                    Logiciels.Add(new(l, presents.Contains(l.Id)));
                var absents = carnet.Logiciels.Where(l => l.Id.Length == 0 && !l.VientSeul && !presents.Contains(l.Nom)).Select(l => l.Nom).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
                SansWinget = absents.Count == 0 ? "" : $"À reprendre toi-même chez leur éditeur, winget ne les reconnaît pas : {string.Join(", ", absents)}.";
                bool admin = Privileges.EstAdministrateur();
                foreach (var r in CarnetPc.AReprendre(carnet, _gestionnaire))
                    Reglages.Add(new(r, admin || !r.NecessiteAdmin));
            }
            foreach (var d in Demonstration.Active ? Demonstration.DossiersDeLAncienPc() : RepriseFichiers.Dossiers(sauvegarde))
                Dossiers.Add(new(d));
            Resume = Dire(sauvegarde);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Resume = $"Cette sauvegarde ne se laisse pas lire : {e.Message}"; }
        finally
        {
            Occupe = false;
            Signaler("");
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private string Dire(SauvegardeTrouvee s) => s.Carnet is not { } c
        ? "Cette sauvegarde date d'avant le carnet : ses fichiers se rendent, mais elle ne dit pas quels logiciels étaient installés."
        : (s.EstCePc ? "C'est le carnet de ce PC-ci : il servira après une réinstallation de Windows, ou sur le suivant. " : "")
            + $"{Mots.Nombre(c.Logiciels.Count, "logiciel noté", "logiciels notés")}, dont {Logiciels.Count(l => l.Possible)} à remettre ici par winget"
            + (Reglages.Count == 0 ? "." : $", et {Mots.Nombre(Reglages.Count, "réglage")} de Windows.");

    private async Task OuvrirAsync()
    {
        var dialogue = new OpenFileDialog { Title = Langue.T("Ouvrir un carnet"), Filter = Langue.T(FiltreCarnet) };
        if (dialogue.ShowDialog() != true)
            return;
        if (await Task.Run(() => CarnetPc.Lire(dialogue.FileName)) is not { } carnet)
        {
            Message = "Ce fichier n'est pas un carnet d'Hygie.";
            return;
        }
        Message = "";
        var trouvee = new SauvegardeTrouvee(carnet.Machine, null, carnet);
        Sauvegardes.Insert(0, trouvee);
        Choisie = trouvee;
    }

    /// <summary>Sans disque de sauvegarde : un seul fichier, à emporter sur une clé ou à garder dans ses documents.</summary>
    private async Task EcrireAsync()
    {
        var dialogue = new SaveFileDialog { Title = Langue.T("Enregistrer le carnet de ce PC"), Filter = Langue.T(FiltreCarnet), FileName = $"Carnet {Environment.MachineName}.json" };
        if (dialogue.ShowDialog() != true)
            return;
        Occupe = true;
        Message = "Relevé des logiciels et des réglages…";
        try
        {
            var dossiers = Preferences.Lire().Sauvegarde?.Dossiers ?? [];
            var carnet = await Task.Run(async () =>
            {
                var releve = await CarnetPc.ReleverAsync(dossiers, DateTime.Now);
                CarnetPc.Ecrire(releve, dialogue.FileName);
                return releve;
            });
            Message = $"Carnet enregistré : {Mots.Nombre(carnet.Logiciels.Count, "logiciel")}, {Mots.Nombre(carnet.Reglages.Count, "réglage")} de Windows et les réglages d'Hygie. Aucun mot de passe ni clé de licence n'y est.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Message = $"Carnet pas enregistré : {e.Message}"; }
        finally { Occupe = false; }
    }

    private async Task InstallerAsync()
    {
        var choisis = Logiciels.Where(l => l.EstCoche).ToList();
        if (MessageBox.Show($"Installer {Mots.Nombre(choisis.Count, "logiciel")} ?\n\nwinget, l'outil de Windows, télécharge chacun chez son éditeur et vérifie son empreinte. "
                + "Leurs conditions d'utilisation sont acceptées en ton nom. Windows peut demander ton accord pour certains, et tu peux arrêter entre deux.",
                "PC neuf", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        if (Demonstration.Active || Produit.DonneesDEssai)
        {
            Message = "Données d'essai : rien n'est installé.";
            return;
        }
        Occupe = true;
        Message = "";
        _annulation = new();
        int poses = 0, tentes = 0;
        try
        {
            using var passage = PassageMisesAJour.Commencer();
            using var retenue = RetenueArret.Poser("Hygie installe des logiciels : éteindre maintenant peut en abîmer un.");
            await AvantApresVM.NoterAsync();
            foreach (var l in choisis)
            {
                if (_annulation.IsCancellationRequested)
                    break;
                Avancement = $"{++tentes} sur {choisis.Count} : {l.Nom}…";
                l.Detail = "Installation…";
                try
                {
                    var resultat = await MisesAJour.InstallerAsync(l.Logiciel.Id, l.Logiciel.Source);
                    l.Detail = resultat.Reussi ? "Installé" : $"Échec : {resultat.Message} (0x{resultat.Code:X8})";
                    if (resultat.Reussi)
                    {
                        poses++;
                        l.Possible = false;
                    }
                }
                catch (Exception e) when (e is InvalidOperationException or Win32Exception) { l.Detail = $"Échec : {e.Message}"; }
            }
            Message = $"{Mots.Nombre(poses, "logiciel installé", "logiciels installés")} sur {choisis.Count}."
                + (tentes < choisis.Count ? " Arrêté à ta demande." : poses < choisis.Count ? " Ceux qui ont échoué disent pourquoi sur leur ligne." : "");
            if (Application.Current.MainWindow is not { IsActive: true })
                Notification.Afficher("PC neuf", Message, "Sauvegarde › PC neuf");
        }
        finally
        {
            _annulation.Dispose();
            _annulation = null;
            Avancement = "";
            Occupe = false;
        }
    }

    private void Regler()
    {
        int faits = 0;
        foreach (var r in Reglages.Where(r => r.EstCoche).ToList())
            try
            {
                if (!Demonstration.Active && !Produit.DonneesDEssai)
                    _gestionnaire.Appliquer(r.Reglage);
                r.Detail = string.Join(" ", new[] { "Remis.", r.Reglage.Effet }).Trim();
                r.Possible = false;
                faits++;
            }
            catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException) { r.Detail = $"Refusé par Windows : {e.Message.Trim()}"; }
        Message = $"{Mots.Nombre(faits, "réglage remis", "réglages remis")}. Chacun se défait dans Optimisation ou dans Sécurité.";
    }

    private void ReprendreHygie()
    {
        if (MessageBox.Show("Reprendre les réglages d'Hygie de ce carnet ?\n\nThème, catégories de nettoyage cochées, logiciels suivis ou laissés, veilleurs, dossiers exclus. "
                + "Ils remplacent ceux d'ici. La sauvegarde et les passages planifiés, qui dépendent du PC, restent à régler.",
                "PC neuf", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        try
        {
            CarnetPc.ReprendreHygie(Choisie!.Carnet!);
            Message = "Réglages d'Hygie repris. Ferme puis rouvre Hygie pour que toutes les pages en tiennent compte.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Message = $"Pas repris : {e.Message}"; }
    }

    private async Task RendreAsync()
    {
        var choisis = Dossiers.Where(d => d.EstCoche).Select(d => d.Dossier).ToList();
        if (Demonstration.Active || Produit.DonneesDEssai)
        {
            Message = "Données d'essai : rien n'est posé.";
            return;
        }
        Occupe = true;
        Message = "";
        Avancement = "Comparaison des dossiers avec ce PC…";
        _annulation = new();
        var jeton = _annulation.Token;
        try
        {
            var plan = await Task.Run(() => RepriseFichiers.Preparer(choisis, jeton));
            var deja = plan.DejaLa == 0 ? "" : $" {Mots.Nombre(plan.DejaLa, "fichier déjà là n'est pas touché", "fichiers déjà là ne sont pas touchés")}.";
            if (plan.Refus is { } refus)
                Message = refus;
            else if (plan.Fichiers.Count == 0)
                Message = $"Rien à rendre.{deja}";
            else if (MessageBox.Show($"Copier {Mots.Nombre(plan.Fichiers.Count, "fichier")} ({FormatTaille.Texte(plan.Octets)}) sur ce PC ?\n\nRien n'est remplacé.{deja}",
                "PC neuf", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
            {
                using var retenue = RetenueArret.Poser("Hygie rend tes fichiers à ce PC.");
                var avance = new Progress<AvanceSauvegarde>(a => Avancement = $"{a.Faites} sur {Mots.Nombre(a.Total, "fichier")}, {FormatTaille.Texte(a.Octets)} sur {FormatTaille.Texte(a.OctetsTotal)}");
                Message = (await Task.Run(() => RepriseFichiers.Executer(plan, avance, jeton))).Texte;
            }
        }
        catch (OperationCanceledException) { Message = "Arrêté : rien n'a été copié."; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Message = $"La sauvegarde ne se laisse pas lire : {e.Message}"; }
        finally
        {
            _annulation.Dispose();
            _annulation = null;
            Occupe = false;
            Avancement = "";
        }
    }
}
