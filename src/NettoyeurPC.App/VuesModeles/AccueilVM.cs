using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using Microsoft.Win32;
using NettoyeurPC.Coeur.Nettoyage;
using NettoyeurPC.Coeur.Surveillance;
using NettoyeurPC.Coeur.Systeme;

namespace NettoyeurPC.App.VuesModeles;

public sealed record LecteurVM(string Nom, string Detail, double PartUtilisee, bool Alerte);

public sealed record PassageVM(string Date, string Origine, string Libere);

public sealed class AccueilVM : Section
{
    private string _bilan = "";
    private string _planification = "";
    private string _messageOutils = "";
    private string? _exclusionSelectionnee;

    public override string Titre => "Accueil";
    public override string Icone => "";

    public ObservableCollection<LecteurVM> Lecteurs { get; } = [];
    public ObservableCollection<PassageVM> Passages { get; } = [];
    public ObservableCollection<string> ListeExclusions { get; } = [];

    public ICommand PointDeRestaurationCommande { get; }
    public ICommand NettoyageDeDisqueCommande { get; }
    public ICommand NettoyageComposantsCommande { get; }
    public ICommand ExclureDossierCommande { get; }
    public ICommand ExclureFichierCommande { get; }
    public ICommand RetirerExclusionCommande { get; }

    public string Bilan
    {
        get => _bilan;
        private set => Changer(ref _bilan, value);
    }

    public string Planification
    {
        get => _planification;
        private set => Changer(ref _planification, value);
    }

    public string MessageOutils
    {
        get => _messageOutils;
        private set => Changer(ref _messageOutils, value);
    }

    public string? ExclusionSelectionnee
    {
        get => _exclusionSelectionnee;
        set => Changer(ref _exclusionSelectionnee, value);
    }

    public AccueilVM()
    {
        PointDeRestaurationCommande = new Commande(() => MessageOutils = OutilsWindows.CreerPointDeRestauration("NettoyeurPC")
            ? "Point de restauration demandé : la fenêtre PowerShell dit s'il a été créé (Windows n'en fait qu'un par 24 h, et seulement si la Protection du système est active)."
            : "Élévation refusée : aucun point de restauration créé.");
        NettoyageDeDisqueCommande = new Commande(() => MessageOutils = OutilsWindows.NettoyageDeDisque()
            ? "Nettoyage de disque de Windows ouvert. « Nettoyer les fichiers système » y donne accès aux anciennes mises à jour et à Windows.old."
            : "Le Nettoyage de disque n'a pas pu être lancé.");
        NettoyageComposantsCommande = new Commande(() => MessageOutils = OutilsWindows.NettoyageDesComposants()
            ? "DISM nettoie le magasin de composants (WinSxS) : cela peut prendre plusieurs minutes ; la fenêtre reste ouverte pour lire le résultat."
            : "Élévation refusée : DISM n'a pas été lancé.");
        ExclureDossierCommande = new Commande(() =>
        {
            var dialogue = new OpenFolderDialog { Title = "Dossier que le nettoyage ne doit jamais toucher" };
            if (dialogue.ShowDialog() == true)
                Exclure(dialogue.FolderName);
        });
        ExclureFichierCommande = new Commande(() =>
        {
            var dialogue = new OpenFileDialog { Title = "Fichier que le nettoyage ne doit jamais toucher" };
            if (dialogue.ShowDialog() == true)
                Exclure(dialogue.FileName);
        });
        RetirerExclusionCommande = new Commande(() =>
        {
            Exclusions.Retirer(ExclusionSelectionnee!);
            ChargerExclusions();
        }, () => ExclusionSelectionnee is not null);
    }

    public override void Activer()
    {
        ChargerLecteurs();
        ChargerHistorique();
        ChargerExclusions();
        var p = NettoyagePlanifie.Lire();
        Planification = p is null
            ? "Aucun nettoyage planifié (page Surveillance pour en créer un)."
            : $"Nettoyage planifié chaque {System.Globalization.CultureInfo.GetCultureInfo("fr-FR").DateTimeFormat.GetDayName(p.Jour)} à {p.Heure} h"
              + (p.Prochaine is { } d ? $", prochain passage le {d:dd/MM/yyyy à HH:mm}." : ".");
    }

    private void Exclure(string chemin)
    {
        Exclusions.Ajouter(chemin);
        ChargerExclusions();
    }

    private void ChargerExclusions()
    {
        ListeExclusions.Clear();
        foreach (var e in Exclusions.Lister())
            ListeExclusions.Add(e);
    }

    private void ChargerLecteurs()
    {
        Lecteurs.Clear();
        foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed))
        {
            try
            {
                if (!d.IsReady || d.TotalSize == 0)
                    continue;
                double partLibre = (double)d.AvailableFreeSpace / d.TotalSize;
                var nom = d.VolumeLabel is { Length: > 0 } etiquette ? $"{d.Name.TrimEnd('\\')} {etiquette}" : d.Name.TrimEnd('\\');
                Lecteurs.Add(new LecteurVM(nom,
                    $"{FormatTaille.Texte(d.AvailableFreeSpace)} libres sur {FormatTaille.Texte(d.TotalSize)}",
                    100 * (1 - partLibre), partLibre < 0.1));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private void ChargerHistorique()
    {
        var historique = Historique.Lire();
        long total = historique.Sum(h => h.Octets);
        long mois = historique.Where(h => h.Date > DateTime.Now.AddDays(-30)).Sum(h => h.Octets);
        Bilan = historique.Count == 0
            ? "Aucun nettoyage enregistré pour l'instant."
            : $"{FormatTaille.Texte(mois)} libérés ces 30 derniers jours, {FormatTaille.Texte(total)} depuis le {historique[0].Date:dd/MM/yyyy} ({historique.Count} passages).";
        Passages.Clear();
        foreach (var h in historique.TakeLast(8).Reverse())
            Passages.Add(new PassageVM($"{h.Date:dd/MM/yyyy HH:mm}", h.Origine, FormatTaille.Texte(h.Octets)));
    }
}
