using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using Hygie.Coeur.Confidentialite;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed class BroyeurVM : Section
{
    private string? _selection;
    private string _resume = "Ajoute des fichiers ou des dossiers. Le broyage est irréversible : pas de Corbeille.";
    private string _avertissementSsd = "";
    private bool _enCours;
    private CancellationTokenSource? _annulation;

    public override string Titre => "Broyeur";
    public override string Icone => "\uE75C";

    public ObservableCollection<string> Elements { get; } = [];

    /// <summary>Liste vide. Windows interdit de déposer dans une fenêtre ouverte en administrateur : ne pas le promettre alors.</summary>
    public string Attente { get; } = Hygie.Coeur.Systeme.Privileges.EstAdministrateur()
        ? "Ajoute des fichiers ou un dossier. Rien n'est touché avant « Broyer » et sa confirmation."
        : "Ajoute des fichiers ou un dossier, ou dépose-les ici. Rien n'est touché avant « Broyer » et sa confirmation.";
    public ICommand AjouterFichiersCommande { get; }
    public ICommand AjouterDossierCommande { get; }
    public ICommand RetirerCommande { get; }
    public ICommand BroyerCommande { get; }
    public ICommand AnnulerCommande { get; }

    public string? Selection
    {
        get => _selection;
        set => Changer(ref _selection, value);
    }

    public string Resume
    {
        get => _resume;
        private set => Changer(ref _resume, value);
    }

    public string AvertissementSsd
    {
        get => _avertissementSsd;
        private set => Changer(ref _avertissementSsd, value);
    }

    public bool EnCours
    {
        get => _enCours;
        private set => Changer(ref _enCours, value);
    }

    public BroyeurVM()
    {
        AjouterFichiersCommande = new Commande(AjouterFichiers, () => !EnCours);
        AjouterDossierCommande = new Commande(AjouterDossier, () => !EnCours);
        RetirerCommande = new Commande(() => { Elements.Remove(Selection!); MettreAJourSsd(); }, () => !EnCours && Selection is not null);
        BroyerCommande = new CommandeAsynchrone(BroyerAsync, () => !EnCours && Elements.Count > 0);
        AnnulerCommande = new Commande(() => _annulation?.Cancel(), () => EnCours);
    }

    private void AjouterFichiers()
    {
        var dialogue = new OpenFileDialog { Multiselect = true, Title = Langue.T("Fichiers à broyer") };
        if (dialogue.ShowDialog() == true)
            foreach (var f in dialogue.FileNames)
                Ajouter(f);
    }

    private void AjouterDossier()
    {
        var dialogue = new OpenFolderDialog { Title = Langue.T("Dossier à broyer (avec tout son contenu)") };
        if (dialogue.ShowDialog() == true)
            Ajouter(dialogue.FolderName);
    }

    public void Ajouter(string chemin)
    {
        if (!Broyeur.EstAutorise(chemin))
        {
            MessageBox.Show($"{chemin}\n\nDossier système ou dossier personnel racine : broyage refusé.", "Broyeur",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!Elements.Contains(chemin, StringComparer.OrdinalIgnoreCase))
            Elements.Add(chemin);
        MettreAJourSsd();
    }

    private void MettreAJourSsd()
    {
        var ssd = Elements.Select(e => Path.GetPathRoot(e)!).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(r => Disques.EstSsd(r) == true).ToList();
        AvertissementSsd = ssd.Count == 0 ? ""
            : $"{string.Join(", ", ssd)} : disque SSD. L'écrasement n'y est pas garanti (le contrôleur écrit ailleurs) ; "
              + "le fichier disparaît, mais seul le chiffrement du disque (BitLocker) empêche à coup sûr une récupération.";
    }

    private async Task BroyerAsync()
    {
        var liste = Elements.ToList();
        if (MessageBox.Show($"Détruire définitivement {Mots.Nombre(liste.Count, "élément")} ?\n\n{string.Join("\n", liste.Take(10))}"
                + (liste.Count > 10 ? "\n…" : "") + "\n\nAucune récupération possible, ni par la Corbeille ni par un logiciel.",
                "Broyeur", MessageBoxButton.OKCancel, MessageBoxImage.Stop) != MessageBoxResult.OK)
            return;

        _annulation = new CancellationTokenSource();
        EnCours = true;
        var progression = new Progress<string>(f => Resume = $"Broyage : {f}");
        try
        {
            var bilan = await Task.Run(() => Broyeur.Broyer(liste, progression, _annulation.Token));
            Elements.Clear();
            Resume = $"{Mots.Nombre(bilan.Broyes, "fichier broyé")} ({FormatTaille.Texte(bilan.Octets)})."
                + (bilan.Echecs > 0 ? $" {Mots.Nombre(bilan.Echecs, "fichier ouvert ou protégé laissé en place", "fichiers ouverts ou protégés laissés en place")}." : "")
                + (bilan.Partages > 0 ? $" {Mots.Nombre(bilan.Partages, "fichier laissé intact")} : leur contenu porte aussi un autre nom (lien physique), que le broyage détruirait." : "");
        }
        catch (OperationCanceledException)
        {
            foreach (var parti in liste.Where(e => !File.Exists(e) && !Directory.Exists(e)))
                Elements.Remove(parti);
            Resume = "Broyage interrompu : les fichiers déjà traités sont détruits, la liste garde les autres.";
        }
        catch (InvalidOperationException e) { Resume = e.Message; }
        finally
        {
            // Un téléchargement broyé a pu être noté à son arrivée ; interrompu ou pas, son nom s'en va aussi.
            try
            {
                await Task.Run(() =>
                {
                    Ronde.Journal.Retirer(liste);
                    Hygie.Coeur.Suggestions.RelevesEspace.Retirer(liste);
                });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Resume += " Le journal de supervision n'a pas pu être purgé de leurs noms."; }
            EnCours = false;
            _annulation = null;
            CommandManager.InvalidateRequerySuggested();
            MettreAJourSsd();
        }
    }
}
