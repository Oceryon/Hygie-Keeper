using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed class PassageJournalVM(ResumeJournal journal)
{
    public ResumeJournal Journal => journal;
    public DateTime Date => journal.Date;
    public string Origine => journal.Origine;
    public string Libere => FormatTaille.Texte(journal.Octets);
    public long Octets => journal.Octets;
    public string Elements => Mots.Nombre(journal.Supprimes, "supprimé") + (journal.Ignores == 0 ? "" : $", {Mots.Nombre(journal.Ignores, "laissé")}");
}

public sealed class LigneJournalVM(LigneJournal ligne)
{
    public string Passage => ligne.Passage.ToString("dd/MM/yyyy HH:mm");
    public string Etat => ligne.Etat;
    public string Taille => FormatTaille.Texte(ligne.Octets);
    public long Octets => ligne.Octets;
    public string Chemin => ligne.Chemin;
}

public sealed class SauvegardeVM(FichierSauvegarde sauvegarde)
{
    public FichierSauvegarde Sauvegarde => sauvegarde;
    public DateTime Date => sauvegarde.Date;
    public string Nom => sauvegarde.Nom;
    public string Genre => sauvegarde.Type == TypeSauvegarde.Registre ? "Registre" : "Tâche planifiée";
    public string Contenu => sauvegarde.Contenu;
    public string Droits => sauvegarde.NecessiteAdmin ? "Administrateur" : "";
}

/// <summary>Ce qu'Hygie a fait : les passages de nettoyage, fichier par fichier, et les sauvegardes à restaurer.</summary>
public sealed class HistoriqueVM : Section
{
    private PassageJournalVM? _passage;
    private SauvegardeVM? _sauvegarde;
    private string _recherche = "";
    private string _resume = "";
    private string _messageSauvegardes = "";
    private IReadOnlyList<BarreVM> _barres = [];

    public override string Titre => "Historique";
    public override string Icone => "";
    public override IReadOnlyList<string> Onglets { get; } = ["Passages", "Bilan", "Sauvegardes"];

    public ObservableCollection<PassageJournalVM> Passages { get; } = [];
    public ObservableCollection<LigneJournalVM> Lignes { get; } = [];
    public ObservableCollection<SauvegardeVM> ListeSauvegardes { get; } = [];

    public ICommand ChercherCommande { get; }
    public ICommand OuvrirJournalCommande { get; }
    public ICommand RestaurerCommande { get; }
    public ICommand RetirerSauvegardeCommande { get; }
    public ICommand OuvrirSauvegardesCommande { get; }

    public PassageJournalVM? Passage
    {
        get => _passage;
        set
        {
            if (Changer(ref _passage, value) && value is not null)
                _ = DetaillerAsync(value);
        }
    }

    public SauvegardeVM? Sauvegarde
    {
        get => _sauvegarde;
        set => Changer(ref _sauvegarde, value);
    }

    public string Recherche
    {
        get => _recherche;
        set => Changer(ref _recherche, value);
    }

    public string Resume
    {
        get => _resume;
        private set => Changer(ref _resume, value);
    }

    public string MessageSauvegardes
    {
        get => _messageSauvegardes;
        private set => Changer(ref _messageSauvegardes, value);
    }

    public HistoriqueVM()
    {
        ChercherCommande = new CommandeAsynchrone(ChercherAsync, () => Recherche.Trim().Length >= 2);
        OuvrirJournalCommande = new Commande(
            () => Lancement.Ouvrir(Passage!.Journal.Chemin), () => Passage is not null);
        RestaurerCommande = new CommandeAsynchrone(RestaurerAsync, () => Sauvegarde is not null);
        RetirerSauvegardeCommande = new Commande(RetirerSauvegarde, () => Sauvegarde is not null);
        OuvrirSauvegardesCommande = new Commande(() =>
        {
            Directory.CreateDirectory(Sauvegardes.Dossier);
            Lancement.Ouvrir(Sauvegardes.Dossier);
        });
    }

    /// <summary>Place libérée mois par mois, sur un an.</summary>
    public IReadOnlyList<BarreVM> Barres { get => _barres; private set => Changer(ref _barres, value); }
    public string Total { get; private set; } = "";
    public string Depuis { get; private set; } = "";
    public string NombrePassages { get; private set; } = "";
    public string DernierPassage { get; private set; } = "";
    public string PlusGros { get; private set; } = "";
    public string DatePlusGros { get; private set; } = "";

    public override ICommand Rafraichir => new Commande(Activer);

    public override void Activer() => _ = ChargerAsync();

    private async Task ChargerAsync()
    {
        var lectures = new Lectures("historique");
        var (passages, historique) = await Task.Run(() => (lectures.Essayer("les journaux des nettoyages", () => LectureJournaux.Lister(), []), lectures.Essayer("les totaux", Historique.Lire, [])));
        var francais = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
        Barres = BarreVM.Depuis(Historique.ParMois(historique, 12, DateTime.Now), d => d.ToString("MMM", francais).TrimEnd('.'), d => d.ToString("MMMM yyyy", francais));
        Total = FormatTaille.Texte(historique.Sum(h => h.Octets));
        NombrePassages = $"{historique.Count:N0}";
        Depuis = historique.Count == 0 ? "rien encore" : $"depuis le {historique[0].Date.ToString("d MMMM yyyy", francais)}";
        DernierPassage = historique.Count == 0 ? "aucun encore" : $"le dernier le {historique[^1].Date.ToString("d MMMM à HH:mm", francais)}";
        var gros = historique.MaxBy(h => h.Octets);
        PlusGros = FormatTaille.Texte(gros?.Octets ?? 0);
        DatePlusGros = gros is null ? "aucun encore" : $"le {gros.Date.ToString("d MMMM yyyy", francais)}";
        foreach (var nom in (string[])[nameof(Total), nameof(Depuis), nameof(NombrePassages), nameof(DernierPassage), nameof(PlusGros), nameof(DatePlusGros)])
            Signaler(nom);
        Passages.Clear();
        Lignes.Clear();
        foreach (var p in passages)
            Passages.Add(new PassageJournalVM(p));
        Resume = lectures.Manquees.Count > 0 ? Lectures.Dire(lectures.Manquees)
            : passages.Count == 0 ? "Aucun passage enregistré. Chaque nettoyage laisse ici la liste de ce qu'il a supprimé."
            : $"{Mots.Nombre(passages.Count, "passage")}. Choisis-en un pour voir son détail, ou cherche un fichier dans tous.";
        ChargerSauvegardes();
    }

    private void ChargerSauvegardes()
    {
        ListeSauvegardes.Clear();
        foreach (var s in Restauration.Lister())
            ListeSauvegardes.Add(new SauvegardeVM(s));
    }

    private async Task DetaillerAsync(PassageJournalVM passage)
    {
        var lectures = new Lectures("historique");
        var lignes = await Task.Run(() => lectures.Essayer("ce journal", () => LectureJournaux.Lire(passage.Journal), []));
        if (Passage != passage)
            return;
        if (lectures.Manquees.Count > 0)
            Afficher([], Lectures.Dire(lectures.Manquees));
        else
            Afficher(lignes, lignes.Count < 5000 ? $"{Mots.Nombre(lignes.Count, "ligne")}." : "5 000 premières lignes ; « Ouvrir le journal » donne la suite.");
    }

    private async Task ChercherAsync()
    {
        var texte = Recherche.Trim();
        var lignes = await Task.Run(() => LectureJournaux.Chercher(texte));
        Passage = null;
        Afficher(lignes, lignes.Count == 0
            ? $"« {texte} » n'apparaît dans aucun journal : Hygie ne l'a ni supprimé en nettoyant, ni envoyé à la Corbeille."
            : $"{Mots.Nombre(lignes.Count, "fichier")} dont le chemin contient « {texte} »{(lignes.Count == 500 ? " (500 premiers)" : "")}.");
    }

    private void Afficher(IReadOnlyList<LigneJournal> lignes, string resume)
    {
        Lignes.Clear();
        foreach (var l in lignes)
            Lignes.Add(new LigneJournalVM(l));
        Resume = resume;
    }

    private async Task RestaurerAsync()
    {
        var s = Sauvegarde!.Sauvegarde;
        if (s.Douteuse)
        {
            if (MessageBox.Show("Cette sauvegarde ne porte pas le sceau d'Hygie : elle date d'avant la version 1.23, ou un autre programme l'a modifiée. "
                    + "Restaurée en administrateur, elle écrirait partout où elle le demande.\n\nCe qu'elle contient :\n\n"
                    + string.Join("\n", s.Detail.Take(15)) + (s.Detail.Count > 15 ? $"\n… et {Mots.Nombre(s.Detail.Count - 15, "autre ligne")}" : "")
                    + "\n\nSi une de ces lignes ne te dit rien, réponds « Annuler ». La restaurer quand même ?",
                    "Historique", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK)
                return;
        }
        else if (MessageBox.Show($"Remettre en place cette sauvegarde ?\n\n{s.Contenu}\n\nCe qui existe aujourd'hui au même endroit prend les valeurs sauvegardées."
                + (s.NecessiteAdmin && !Privileges.EstAdministrateur() ? "\n\nWindows demandera les droits administrateur." : ""),
                "Historique", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        try
        {
            MessageSauvegardes = await Restauration.RestaurerAsync(s, accepteDouteuse: s.Douteuse)
                ? $"Restauré : {s.Contenu}"
                : "Élévation refusée : rien n'a été restauré.";
        }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            MessageSauvegardes = $"Restauration impossible : {e.Message}";
        }
    }

    private void RetirerSauvegarde()
    {
        if (MessageBox.Show($"Envoyer cette sauvegarde à la Corbeille ?\n\n{Sauvegarde!.Nom}", "Historique",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        var chemin = Sauvegarde.Sauvegarde.Chemin;
        Corbeille.Envoyer([chemin]);
        MessageSauvegardes = File.Exists(chemin) ? "Windows n'a pas laissé partir cette sauvegarde : elle est toujours là." : "Sauvegarde envoyée à la Corbeille.";
        ChargerSauvegardes();
    }
}
