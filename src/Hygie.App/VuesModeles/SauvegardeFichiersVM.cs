using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed record ChoixDuree(string Nom, int Valeur);

/// <param name="Existante">Le lecteur porte déjà une sauvegarde Hygie de ce PC.</param>
public sealed record LecteurSauvegardeVM(Lecteur Lecteur, bool Existante)
{
    public string Texte => Lecteur + (Existante ? " - sauvegarde déjà là" : "");
}

/// <summary>
/// Page Sauvegarde : les dossiers personnels copiés sur un autre disque, dans un seul sens, puis tenus à jour par une
/// tâche planifiée. Rien ne s'enregistre avant « Commencer » ou « Enregistrer » : choisir n'engage à rien.
/// </summary>
public sealed class SauvegardeFichiersVM : Section
{
    private ReglageSauvegarde? _reglage;
    private LecteurSauvegardeVM? _lecteur;
    private ChoixDuree _rythme;
    private ChoixDuree _duree;
    private bool _modifie;
    private bool _enCours;
    private double _progression;
    private string _avancement = "";
    private string _message = "";
    private CancellationTokenSource? _annulation;

    public override string Titre => "Sauvegarde";
    public override string Icone => "\uE8F1";
    public override IReadOnlyList<string> Onglets { get; } = ["Copier", "Retrouver"];

    public RetrouverVM Retrouver { get; } = new();

    public ObservableCollection<LecteurSauvegardeVM> Lecteurs { get; } = [];
    public ObservableCollection<string> Dossiers { get; } = [];

    public IReadOnlyList<ChoixDuree> Rythmes { get; } = [new("Toutes les heures", 1), new("Chaque jour", 24), new("Chaque semaine", 168)];
    public IReadOnlyList<ChoixDuree> Durees { get; } = [new("une semaine", 7), new("un mois", 30), new("trois mois", 90), new("un an", 365)];

    public ICommand ActualiserCommande { get; }
    public ICommand AjouterDossierCommande { get; }
    public ICommand RetirerDossierCommande { get; }
    public ICommand EnregistrerCommande { get; }
    public ICommand SauvegarderCommande { get; }
    public ICommand ArreterCommande { get; }
    public ICommand OuvrirCommande { get; }
    public ICommand ControlerCommande { get; }
    public ICommand PauseCommande { get; }
    public ICommand AbandonnerCommande { get; }

    public SauvegardeFichiersVM()
    {
        _rythme = Rythmes[1];
        _duree = Durees[1];
        ActualiserCommande = new Commande(Charger, () => !EnCours);
        AjouterDossierCommande = new Commande(AjouterDossier, () => !EnCours);
        RetirerDossierCommande = new Commande(d => { Dossiers.Remove((string)d!); Toucher(); }, () => !EnCours);
        EnregistrerCommande = new CommandeAsynchrone(EnregistrerAsync, () => !EnCours && (_modifie || !EstChoisie) && Refus is null);
        SauvegarderCommande = new CommandeAsynchrone(SauvegarderAsync, () => !EnCours && EstChoisie && !_modifie && Branche);
        ArreterCommande = new Commande(() => _annulation?.Cancel(), () => EnCours);
        OuvrirCommande = new Commande(Ouvrir, () => EstChoisie && Branche);
        ControlerCommande = new CommandeAsynchrone(ControlerAsync, () => !EnCours && Branche && _reglage?.Derniere is not null);
        PauseCommande = new Commande(BasculerPause, () => !EnCours && EstChoisie);
        AbandonnerCommande = new Commande(Abandonner, () => !EnCours && EstChoisie);
        Dossiers.CollectionChanged += (_, _) => Signaler(nameof(Avertissement), nameof(Refus), nameof(SansDossier));
    }

    public override void Activer()
    {
        // Une copie en cours tient ces champs à jour elle-même.
        if (!EnCours)
            Charger();
        if (Onglet == 1)
            Retrouver.Ouvrir();
    }

    public override void Desactiver() => Retrouver.Fermer();

    public override int Onglet
    {
        get => base.Onglet;
        set
        {
            base.Onglet = value;
            if (value == 1)
                Retrouver.Ouvrir();
        }
    }

    private void Signaler(params string[] noms)
    {
        foreach (var nom in noms)
            base.Signaler(nom);
    }

    /// <summary>Une sauvegarde est enregistrée.</summary>
    public bool EstChoisie => _reglage is { EstChoisie: true };
    public bool PasChoisie => !EstChoisie;
    public bool EstActive => _reglage is { Active: true };
    public string Pause => EstActive ? "Mettre en pause" : "Reprendre";

    /// <summary>Le disque de la sauvegarde enregistrée est branché.</summary>
    public bool Branche => _reglage is { } r && Lecteurs.Any(l => l.Lecteur.Volume == r.Volume);

    public bool SansDossier => Dossiers.Count == 0;

    /// <summary>Rien d'autre que le disque de Windows : le dire, plutôt qu'une liste vide.</summary>
    public string Conseil => Lecteurs.All(l => string.Equals(l.Lecteur.Racine, Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase))
        ? "Seul le disque de Windows est branché. Branche un disque externe, puis « Actualiser » : copier sur le disque de Windows ne protège pas d'une panne." : "";

    public string BoutonEnregistrer => EstChoisie ? "Enregistrer les changements" : "Commencer la sauvegarde";

    public LecteurSauvegardeVM? Lecteur
    {
        get => _lecteur;
        set
        {
            if (Changer(ref _lecteur, value))
            {
                Toucher();
                Signaler(nameof(Avertissement), nameof(Refus));
            }
        }
    }

    public ChoixDuree Rythme
    {
        get => _rythme;
        set { if (Changer(ref _rythme, value)) Toucher(); }
    }

    public ChoixDuree Duree
    {
        get => _duree;
        set { if (Changer(ref _duree, value)) Toucher(); }
    }

    public bool EnCours
    {
        get => _enCours;
        private set => Changer(ref _enCours, value);
    }

    public double Progression
    {
        get => _progression;
        private set => Changer(ref _progression, value);
    }

    public string Avancement
    {
        get => _avancement;
        private set => Changer(ref _avancement, value);
    }

    public string Message
    {
        get => _message;
        private set => Changer(ref _message, value);
    }

    /// <summary>Ce que dit la carte du haut : où en est la sauvegarde enregistrée.</summary>
    public string Etat => _reglage is not { EstChoisie: true } r ? ""
        : !r.Active ? "En pause : rien n'est copié jusqu'à « Reprendre »."
        : r.Derniere is not { } d ? (Branche ? "Pas encore faite." : $"Pas encore faite : branche {r.Description}.")
        : $"Dernière sauvegarde le {d:dd/MM/yyyy à HH:mm}." + (Branche ? "" : $" {r.Description} n'est pas branché : la copie reprendra dans l'heure qui suit son branchement.");

    public string DernierBilan => _reglage?.DernierBilan ?? "";

    /// <summary>Ce que la dernière relecture de copies au hasard a donné.</summary>
    public string BilanControle => _reglage is { BilanControle.Length: > 0 } r ? $"Contrôle du {r.BilanControle}" : "";
    public bool ControleMauvais => _reglage is { ControleMauvais: true };

    public string Destination => _reglage is { } r ? $"Vers {r.Description}, {Rythmes.FirstOrDefault(c => c.Valeur == r.Heures)?.Nom.ToLowerInvariant() ?? $"toutes les {r.Heures} heures"}, anciennes versions gardées {Durees.FirstOrDefault(c => c.Valeur == r.JoursVersions)?.Nom ?? $"{r.JoursVersions} jours"}." : "";

    /// <summary>Copier sur le même disque protège d'une fausse manœuvre, pas d'une panne.</summary>
    public string Avertissement
    {
        get
        {
            if (_lecteur is not { } l)
                return "";
            if (l.Lecteur.Disque is { } disque && Dossiers.Any(d => Disque(d) == disque))
                return "Ce lecteur est sur le même disque que tes fichiers : la copie te protège d'un fichier effacé par erreur, pas d'une panne du disque. Un disque externe, ou un autre disque du PC, fait mieux.";
            return l.Lecteur.Externe ? "Disque externe : branche-le de temps en temps, la copie reprend toute seule dans l'heure, sans rien te demander." : "";
        }
    }

    public string? Refus => _lecteur is { } l ? CopieSauvegarde.Refus(Dossiers.ToList(), ReglageSauvegarde.Racine(l.Lecteur.Racine)) : null;

    private readonly Dictionary<string, int?> _disques = new(StringComparer.OrdinalIgnoreCase);

    private int? Disque(string dossier)
    {
        var racine = Path.GetPathRoot(dossier) ?? dossier;
        if (!_disques.TryGetValue(racine, out var n))
            _disques[racine] = n = Demonstration.Active ? 0 : Volumes.Disque(racine).Numero;
        return n;
    }

    private void Toucher()
    {
        _modifie = true;
        Signaler(nameof(BoutonEnregistrer));
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>Relit le réglage et les lecteurs, et oublie ce qui n'avait pas été enregistré.</summary>
    private void Charger()
    {
        _reglage = Preferences.Lire().Sauvegarde;
        _disques.Clear();
        Lecteurs.Clear();
        foreach (var l in Demonstration.Active ? Demonstration.Lecteurs() : Volumes.Lister())
            Lecteurs.Add(new(l, !Demonstration.Active && Directory.Exists(ReglageSauvegarde.Racine(l.Racine))));
        Dossiers.Clear();
        foreach (var d in _reglage is { Dossiers.Count: > 0 } r ? r.Dossiers : Demonstration.Active ? Demonstration.DossiersPersonnels() : ReglageSauvegarde.DossiersDOrigine())
            Dossiers.Add(d);
        _rythme = Rythmes.FirstOrDefault(c => c.Valeur == _reglage?.Heures) ?? Rythmes[1];
        _duree = Durees.FirstOrDefault(c => c.Valeur == _reglage?.JoursVersions) ?? Durees[1];
        // Rien de choisi : un disque qui porte déjà une sauvegarde de ce PC, sinon un disque externe, sinon un autre disque que celui de Windows.
        var systeme = Path.GetPathRoot(Environment.SystemDirectory);
        _lecteur = Lecteurs.FirstOrDefault(l => l.Lecteur.Volume == _reglage?.Volume)
            ?? (_reglage is null ? Lecteurs.FirstOrDefault(l => l.Existante) ?? Lecteurs.FirstOrDefault(l => l.Lecteur.Externe)
                ?? Lecteurs.FirstOrDefault(l => !string.Equals(l.Lecteur.Racine, systeme, StringComparison.OrdinalIgnoreCase)) : null);
        _modifie = false;
        Signaler(nameof(Lecteur), nameof(Rythme), nameof(Duree), nameof(EstChoisie), nameof(PasChoisie), nameof(EstActive), nameof(Pause), nameof(Branche),
            nameof(Etat), nameof(DernierBilan), nameof(BilanControle), nameof(ControleMauvais), nameof(Destination), nameof(BoutonEnregistrer), nameof(Avertissement), nameof(Refus), nameof(SansDossier), nameof(Conseil));
        CommandManager.InvalidateRequerySuggested();
    }

    private void AjouterDossier()
    {
        var dialogue = new OpenFolderDialog { Title = "Dossier à sauvegarder" };
        if (dialogue.ShowDialog() != true)
            return;
        var choisi = dialogue.FolderName;
        // Un dossier déjà couvert par un autre serait copié deux fois.
        if (Dossiers.Any(d => Chemins.EstDans(choisi, d)))
        {
            Message = $"{choisi} est déjà dans un dossier sauvegardé.";
            return;
        }
        foreach (var dedans in Dossiers.Where(d => Chemins.EstDans(d, choisi)).ToList())
            Dossiers.Remove(dedans);
        Dossiers.Add(choisi);
        Message = "";
        Toucher();
    }

    private async Task EnregistrerAsync()
    {
        if (_lecteur is not { } l || Dossiers.Count == 0)
        {
            Message = _lecteur is null ? "Choisis d'abord le disque où copier." : "Ajoute au moins un dossier.";
            return;
        }
        bool premiere = !EstChoisie || _reglage!.Volume != l.Lecteur.Volume;
        var reglage = new ReglageSauvegarde
        {
            Dossiers = Dossiers.ToList(),
            Volume = l.Lecteur.Volume,
            Description = $"le disque {l.Lecteur.Lettre} {l.Lecteur.Nom}".TrimEnd(),
            Heures = _rythme.Valeur,
            JoursVersions = _duree.Valeur,
            Active = _reglage?.Active ?? true,
            Derniere = premiere ? null : _reglage!.Derniere,
            DernierBilan = premiere ? "" : _reglage!.DernierBilan,
            Incomplete = !premiere && _reglage!.Incomplete,
            Choisie = premiere ? DateTime.Now : _reglage!.Choisie,
            DernierRappel = premiere ? null : _reglage!.DernierRappel,
            DernierControle = premiere ? null : _reglage!.DernierControle,
            BilanControle = premiere ? "" : _reglage!.BilanControle,
            ControleMauvais = !premiere && _reglage!.ControleMauvais,
        };
        Preferences.Modifier(p => p.Sauvegarde = reglage);
        var refus = Planifier();
        Message = refus;
        Charger();
        if (!premiere || !Branche)
            return;
        await SauvegarderAsync();
        // Le bilan de la première copie ne doit pas faire oublier que la suivante ne viendra pas seule.
        if (refus.Length > 0)
            Message = $"{Message} {refus}";
    }

    /// <summary>La tâche qui passe toutes les heures ; vide si elle est en place.</summary>
    private static string Planifier()
    {
        if (Demonstration.Active || Produit.DonneesDEssai)
            return "";
        try
        {
            PassageSauvegarde.Planifier(Environment.ProcessPath!);
            return "";
        }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            return $"Réglage enregistré, mais Windows a refusé la tâche planifiée ({e.Message}) : la copie ne se fera qu'avec « Sauvegarder maintenant ».";
        }
    }

    private async Task SauvegarderAsync()
    {
        if (_reglage is not { EstChoisie: true } reglage)
            return;
        // Un essai automatique ne copie jamais les vrais dossiers sur un vrai disque.
        if (Demonstration.Active || Produit.DonneesDEssai)
        {
            Message = "Données d'essai : rien n'est copié.";
            return;
        }
        _annulation = new CancellationTokenSource();
        EnCours = true;
        Progression = 0;
        Message = "";
        Avancement = "Comparaison des dossiers avec leur copie…";
        var avance = new Progress<AvanceSauvegarde>(a =>
        {
            Progression = a.OctetsTotal > 0 ? 100.0 * a.Octets / a.OctetsTotal : 100.0 * a.Faites / Math.Max(1, a.Total);
            Avancement = $"{a.Faites} sur {Mots.Nombre(a.Total, "fichier")}, {FormatTaille.Texte(a.Octets)} sur {FormatTaille.Texte(a.OctetsTotal)}";
        });
        try
        {
            var jeton = _annulation.Token;
            var issue = await Task.Run(() => PassageSauvegarde.Passer(reglage, DateTime.Now, avance, jeton));
            Message = issue.Bilan?.Texte ?? $"Pas de sauvegarde : {issue.Raison}";
        }
        finally
        {
            EnCours = false;
            Avancement = "";
            _annulation.Dispose();
            _annulation = null;
            Charger();
            Message = Message;
        }
    }

    /// <summary>À la main, on relit plus que la tâche mensuelle : quelqu'un attend une réponse.</summary>
    private const long OctetsRelus = 2L << 30;

    private async Task ControlerAsync()
    {
        if (_reglage is not { EstChoisie: true } reglage)
            return;
        if (Demonstration.Active || Produit.DonneesDEssai)
        {
            Message = "Données d'essai : rien n'est relu.";
            return;
        }
        _annulation = new CancellationTokenSource();
        EnCours = true;
        Progression = 0;
        Message = "";
        Avancement = "Choix de copies au hasard…";
        var avance = new Progress<AvanceSauvegarde>(a =>
        {
            Progression = a.OctetsTotal > 0 ? 100.0 * a.Octets / a.OctetsTotal : 0;
            Avancement = $"{a.Faites} sur {Mots.Nombre(a.Total, "copie relue", "copies relues")}, {FormatTaille.Texte(a.Octets)} sur {FormatTaille.Texte(a.OctetsTotal)}";
        });
        try
        {
            var jeton = _annulation.Token;
            var (bilan, raison) = await Task.Run(() => PassageSauvegarde.Controler(reglage, DateTime.Now, OctetsRelus, avance, jeton));
            Message = bilan?.Texte ?? $"Pas de contrôle : {raison}";
        }
        finally
        {
            EnCours = false;
            Avancement = "";
            _annulation.Dispose();
            _annulation = null;
            Charger();
        }
    }

    private void Ouvrir()
    {
        if (_reglage is { } r && Volumes.Retrouver(r.Volume) is { } racine && Directory.Exists(ReglageSauvegarde.Racine(racine)))
            Lancement.Ouvrir("explorer.exe", $"\"{ReglageSauvegarde.Racine(racine)}\"");
        else
            Message = "La sauvegarde n'a encore rien copié sur ce disque.";
    }

    private void BasculerPause()
    {
        Preferences.Modifier(p => { if (p.Sauvegarde is { } s) s.Active = !s.Active; });
        Charger();
    }

    /// <summary>Retire le réglage et la tâche ; les fichiers déjà copiés restent sur le disque.</summary>
    private void Abandonner()
    {
        if (MessageBox.Show("Ne plus sauvegarder ?\n\nLa tâche planifiée est retirée. Les fichiers déjà copiés restent sur le disque de sauvegarde : Hygie n'y touche pas.",
                "Sauvegarde", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        Preferences.Modifier(p => p.Sauvegarde = null);
        if (!Demonstration.Active && !Produit.DonneesDEssai)
            try { PassageSauvegarde.Deplanifier(); }
            // Sans réglage, la tâche restée là passe et ne fait rien.
            catch (Exception e) when (ErreurWindows.Est(e)) { Suivi.NoterErreur("planificateur", e); }
        Message = "Sauvegarde arrêtée. Les copies déjà faites sont toujours sur le disque.";
        Charger();
    }
}
