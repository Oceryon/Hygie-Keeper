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
    public static LecteurSauvegardeVM Aucun { get; } = new(new("", "", "", 0, 0, false, null), false);

    public string Texte => this == Aucun ? "Aucun" : Lecteur + (Existante ? " - sauvegarde déjà là" : "");
}

/// <summary>
/// Page Sauvegarde : les dossiers personnels copiés sur un autre disque, dans un seul sens, puis tenus à jour par une
/// tâche planifiée. Rien ne s'enregistre avant « Commencer » ou « Enregistrer » : choisir n'engage à rien.
/// </summary>
public sealed class SauvegardeFichiersVM : Section
{
    private ReglageSauvegarde? _reglage;
    private ReglageSauvegarde? _reglageSecond;
    private LecteurSauvegardeVM? _lecteur;
    private LecteurSauvegardeVM _second = LecteurSauvegardeVM.Aucun;
    private readonly HashSet<string> _reseauxPresents = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _reseauxAjoutes = new(StringComparer.OrdinalIgnoreCase);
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
    public override IReadOnlyList<string> Onglets { get; } = ["Copier", "Retrouver", "Essayer", "En ligne", "Téléphone", "Clé du disque", "PC neuf", "Famille", "Papiers", "Favoris", "Secours"];

    private const int OngletRetrouver = 1, OngletEssayer = 2, OngletEnLigne = 3, OngletTelephone = 4, OngletCle = 5, OngletPcNeuf = 6, OngletFamille = 7, OngletPapiers = 8, OngletFavoris = 9, OngletSecours = 10;

    /// <summary>Vide sur un PC personnel.</summary>
    public string MentionEntreprise => Entreprise.Gere ? $"Ce PC est géré par {Entreprise.Nom} : demande avant de copier des documents de travail sur un disque à toi." : "";

    public RetrouverVM Retrouver { get; } = new();
    public EssaiVM Essai { get; } = new();
    public PcNeufVM PcNeuf { get; } = new();

    public ObservableCollection<LecteurSauvegardeVM> Lecteurs { get; } = [];
    public ObservableCollection<LecteurSauvegardeVM> Seconds { get; } = [];
    public ObservableCollection<string> Dossiers { get; } = [];

    public IReadOnlyList<ChoixDuree> Rythmes { get; } = [new("Toutes les heures", 1), new("Chaque jour", 24), new("Chaque semaine", 168)];
    public IReadOnlyList<ChoixDuree> Durees { get; } = [new("une semaine", 7), new("un mois", 30), new("trois mois", 90), new("un an", 365)];

    public ICommand ActualiserCommande { get; }
    public ICommand ReseauCommande { get; }
    public ICommand ChiffrerCommande { get; }
    public ICommand AjouterDossierCommande { get; }
    public ICommand RetirerDossierCommande { get; }
    public ICommand AjouterOublieCommande { get; }
    public ICommand MontrerOublieCommande { get; }
    public ICommand EnregistrerCommande { get; }
    public ICommand SauvegarderCommande { get; }
    public ICommand ArreterCommande { get; }
    public ICommand OuvrirCommande { get; }
    public ICommand ControlerCommande { get; }
    public ICommand PauseCommande { get; }
    public ICommand VouluCommande { get; }
    public ICommand VoirManquantsCommande { get; }
    public ICommand ArnaqueCommande { get; }
    public ICommand AbandonnerCommande { get; }

    public SauvegardeFichiersVM()
    {
        _rythme = Rythmes[1];
        _duree = Durees[1];
        ActualiserCommande = new Commande(Charger, () => !EnCours);
        ReseauCommande = new Commande(ChoisirReseau, () => !EnCours);
        ChiffrerCommande = new Commande(() => Lancement.Ouvrir(OutilsWindows.Chemin("control.exe"), "/name Microsoft.BitLockerDriveEncryption"));
        AjouterDossierCommande = new Commande(AjouterDossier, () => !EnCours);
        AjouterOublieCommande = new Commande(o => AjouterOublie((DossierOublie)o!), () => !EnCours);
        MontrerOublieCommande = new Commande(o => { if (!Demonstration.Active) Lancement.Ouvrir(((DossierOublie)o!).Chemin); });
        RetirerDossierCommande = new Commande(d => { Dossiers.Remove((string)d!); Toucher(); }, () => !EnCours);
        EnregistrerCommande = new CommandeAsynchrone(EnregistrerAsync, () => !EnCours && (_modifie || !EstChoisie) && Refus is null);
        VouluCommande = new CommandeAsynchrone(ConfirmerAsync, () => !EnCours && !_modifie && EnAttente is { } r && EstPresent(r));
        VoirManquantsCommande = new Commande(() => Onglet = OngletRetrouver, () => !EnCours);
        ArnaqueCommande = new Commande(() => FenetrePrincipaleVM.Courante?.Aller(Hygie.Coeur.Securite.Arnaque.Page));
        SauvegarderCommande = new CommandeAsynchrone(() => SauvegarderAsync(false), () => !EnCours && EstChoisie && !_modifie && Presents.Any());
        ArreterCommande = new Commande(() => _annulation?.Cancel(), () => EnCours);
        OuvrirCommande = new Commande(Ouvrir, () => EstChoisie && Branche);
        ControlerCommande = new CommandeAsynchrone(ControlerAsync, () => !EnCours && Presents.Any(r => r.Derniere is not null));
        PauseCommande = new Commande(BasculerPause, () => !EnCours && EstChoisie);
        AbandonnerCommande = new Commande(Abandonner, () => !EnCours && EstChoisie);
        Dossiers.CollectionChanged += (_, _) => Signaler(nameof(Avertissement), nameof(Refus), nameof(SansDossier));
    }

    public override void Activer()
    {
        // Une copie en cours tient ces champs à jour elle-même.
        if (!EnCours)
            Charger();
        OuvrirOnglet();
        if (_oubliesLus.EstPerimee)
            _ = ChercherOubliesAsync();
    }

    private void OuvrirOnglet()
    {
        if (Onglet == OngletRetrouver)
            Retrouver.Ouvrir();
        else if (Onglet == OngletEssayer)
            Essai.Relire();
        else if (Onglet == OngletEnLigne)
            EnLigne.Ouvrir();
        else if (Onglet == OngletTelephone)
            Telephone.Ouvrir();
        else if (Onglet == OngletCle)
            Cle.Ouvrir();
        else if (Onglet == OngletPcNeuf)
            PcNeuf.Ouvrir();
        else if (Onglet == OngletFamille)
            Famille.Ouvrir();
        else if (Onglet == OngletPapiers)
            Papiers.Ouvrir();
        else if (Onglet == OngletFavoris)
            Favoris.Ouvrir();
        else if (Onglet == OngletSecours)
            Secours.Ouvrir();
    }

    public FamilleVM Famille { get; } = new();
    public PapiersVM Papiers { get; } = new();
    public FavorisVM Favoris { get; } = new();
    public SecoursVM Secours { get; } = new();
    public EnLigneVM EnLigne { get; } = new();
    public TelephoneVM Telephone { get; } = new();
    public CleVM Cle { get; } = new();

    public override IEnumerable<(string, string, Action)> Contenu =>
        [("Windows ne démarre plus", "secours panne écran bleu noir réparer démarrage clé usb fiche imprimer", () => Onglet = OngletSecours),
         ("Favoris des navigateurs", "marque-pages signets chrome edge firefox exporter importer sites", () => Onglet = OngletFavoris),
         ("Papiers du PC", "facture garantie licence achat ticket preuve numéro de série sav", () => Onglet = OngletPapiers),
         ("Aider un proche à distance", "famille parents gestes demander de l'aide", () => Onglet = OngletFamille),
         ("PC de la famille", "maison réseau partagé résumé autre ordinateur parents enfants plusieurs", () => Onglet = OngletFamille),
            ("Photos du téléphone", "iphone android appareil photo carte importer copier images", () => Onglet = OngletTelephone),
            ("Clé de récupération BitLocker", "chiffrement secours 48 chiffres écran bleu disque", () => Onglet = OngletCle),
            ("Fichiers restés en ligne", "onedrive nuage cloud dropbox google drive télécharger", () => Onglet = OngletEnLigne)];

    public override void Desactiver() => Retrouver.Fermer();

    public override int Onglet
    {
        get => base.Onglet;
        set
        {
            base.Onglet = value;
            OuvrirOnglet();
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
    public bool Branche => _reglage is { } r && EstPresent(r);

    private bool EstPresent(ReglageSauvegarde r) => r.EstReseau ? _reseauxPresents.Contains(r.Volume) : Lecteurs.Any(l => l.Lecteur.Volume == r.Volume);

    /// <summary>Les sauvegardes réglées dont l'endroit répond en ce moment.</summary>
    private IEnumerable<ReglageSauvegarde> Presents => new[] { _reglage, _reglageSecond }.OfType<ReglageSauvegarde>().Where(EstPresent);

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
                RemplirSeconds();
                Toucher();
                Signaler(nameof(Avertissement), nameof(Refus), nameof(Chiffrement), nameof(AChiffrer));
            }
        }
    }

    /// <summary>Où faire une copie de plus ; <see cref="LecteurSauvegardeVM.Aucun"/> si un endroit suffit.</summary>
    public LecteurSauvegardeVM? Second
    {
        get => _second;
        set
        {
            // La liste se vide avant de se remplir : ce n'est pas un choix.
            if (value is not null && Changer(ref _second, value))
            {
                Toucher();
                Signaler(nameof(Refus));
            }
        }
    }

    private void RemplirSeconds()
    {
        var garde = _second;
        Seconds.Clear();
        Seconds.Add(LecteurSauvegardeVM.Aucun);
        foreach (var l in Lecteurs.Where(l => l != _lecteur))
            Seconds.Add(l);
        _second = Seconds.FirstOrDefault(l => l.Lecteur.Volume == garde.Lecteur.Volume) ?? LecteurSauvegardeVM.Aucun;
        Signaler(nameof(Second));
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
        : r.Derniere is not { } d ? (Branche ? "Pas encore faite." : $"Pas encore faite. {r.Absence[..1].ToUpper()}{r.Absence[1..]}")
        : $"Dernière sauvegarde le {d:dd/MM/yyyy à HH:mm}." + (Branche ? "" : $" {r.Absence[..1].ToUpper()}{r.Absence[1..]} La copie reprendra dans l'heure qui suit son retour.");

    /// <summary>La même chose pour le second endroit, en une ligne.</summary>
    public string EtatSecond => _reglageSecond is not { } r ? ""
        : $"Second endroit, {r.Description} : " + (r.Derniere is { } d ? $"dernière copie le {d:dd/MM/yyyy à HH:mm}" : "pas encore faite") + (EstPresent(r) ? "." : r.EstReseau ? ", il ne répond pas en ce moment." : ", pas branché en ce moment.")
            + (r.ControleMauvais ? $" Contrôle du {r.BilanControle}" : "");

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

    public string? Refus => new[] { _lecteur, _second == LecteurSauvegardeVM.Aucun ? null : _second }.OfType<LecteurSauvegardeVM>()
        .Select(l => CopieSauvegarde.Refus(Dossiers.ToList(), ReglageSauvegarde.Racine(l.Lecteur.Racine))).FirstOrDefault(r => r is not null);

    private readonly Dictionary<string, bool?> _chiffres = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Qui trouve le disque lit-il tout ? Le chiffrement est l'affaire de Windows : il s'ouvre partout avec son mot de passe,
    /// même sans Hygie, le jour où il ne reste que ce disque.
    /// </summary>
    public string Chiffrement
    {
        get
        {
            if (_lecteur is not { } l)
                return "";
            if (l.Lecteur.EstReseau)
                return "Dossier du réseau : quiconque a accès à ce partage lit la copie. Le chiffrer se règle sur l'appareil qui l'héberge.";
            return EstChiffre(l.Lecteur) switch
            {
                true => "Disque chiffré par BitLocker : perdu ou volé, il ne se lit pas sans son mot de passe. Garde sa clé de récupération ailleurs que sur ce PC.",
                false when Volumes.SaitChiffrer() => "Disque pas chiffré : qui l'emporte lit tes fichiers. Windows sait le protéger par un mot de passe, et tout PC sous Windows saura l'ouvrir.",
                false => "Disque pas chiffré : qui l'emporte lit tes fichiers. Windows Famille ne sait pas chiffrer un disque externe ; VeraCrypt, gratuit, le fait.",
                null => "",
            };
        }
    }

    public bool AChiffrer => _lecteur is { Lecteur.EstReseau: false } l && EstChiffre(l.Lecteur) == false && Volumes.SaitChiffrer();

    private bool? EstChiffre(Lecteur lecteur)
    {
        if (!_chiffres.TryGetValue(lecteur.Volume, out var chiffre))
            _chiffres[lecteur.Volume] = chiffre = Demonstration.Active ? true : Volumes.EstChiffre(lecteur.Racine);
        return chiffre;
    }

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
        var preferences = Preferences.Lire();
        (_reglage, _reglageSecond) = (preferences.Sauvegarde, preferences.SecondeSauvegarde);
        _disques.Clear();
        _chiffres.Clear();
        Lecteurs.Clear();
        foreach (var l in Demonstration.Active ? Demonstration.Lecteurs() : Volumes.Lister())
            Lecteurs.Add(new(l, !Demonstration.Active && Directory.Exists(ReglageSauvegarde.Racine(l.Racine))));
        foreach (var dossier in preferences.Sauvegardes.Where(s => s.EstReseau).Select(s => s.Volume).Concat(_reseauxAjoutes).Distinct(StringComparer.OrdinalIgnoreCase))
            Lecteurs.Add(new(Volumes.Reseau(dossier), false));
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
        _second = Lecteurs.FirstOrDefault(l => l.Lecteur.Volume == _reglageSecond?.Volume) ?? LecteurSauvegardeVM.Aucun;
        // Réglé, mais débranché : le garder dans la liste, sinon « Enregistrer » l'oublierait.
        if (_reglageSecond is { } second && _second == LecteurSauvegardeVM.Aucun)
            Lecteurs.Add(_second = new(new(@"?:\", second.Description, second.Volume, 0, 0, false, null), false));
        RemplirSeconds();
        _modifie = false;
        _ = SonderReseauxAsync(preferences);
        Signaler(nameof(Attente), nameof(AttenteOtage), nameof(ConseilAttente), nameof(EtatSecond), nameof(Chiffrement), nameof(AChiffrer), nameof(Lecteur), nameof(Rythme), nameof(Duree), nameof(EstChoisie), nameof(PasChoisie), nameof(EstActive), nameof(Pause), nameof(Branche),
            nameof(Etat), nameof(DernierBilan), nameof(BilanControle), nameof(ControleMauvais), nameof(Destination), nameof(BoutonEnregistrer), nameof(Avertissement), nameof(Refus), nameof(SansDossier), nameof(Conseil));
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>Un serveur éteint met des secondes à ne pas répondre : la page n'attend pas.</summary>
    private async Task SonderReseauxAsync(Preferences preferences)
    {
        foreach (var volume in preferences.Sauvegardes.Where(s => s.EstReseau).Select(s => s.Volume))
            if (await Task.Run(() => Volumes.Retrouver(volume)) is not null ? _reseauxPresents.Add(volume) : _reseauxPresents.Remove(volume))
            {
                Signaler(nameof(Branche), nameof(Etat), nameof(EtatSecond));
                CommandManager.InvalidateRequerySuggested();
            }
    }

    private void ChoisirReseau()
    {
        var dialogue = new OpenFolderDialog { Title = Langue.T("Dossier du réseau où copier") };
        if (dialogue.ShowDialog() != true)
            return;
        if (Volumes.CheminReseau(dialogue.FolderName) is not { } dossier)
        {
            Message = $"{dialogue.FolderName} est sur un disque de ce PC : choisis ce disque dans la liste.";
            return;
        }
        Message = "";
        _reseauxAjoutes.Add(dossier);
        _reseauxPresents.Add(dossier);
        var ajoute = Lecteurs.FirstOrDefault(l => l.Lecteur.Volume.Equals(dossier, StringComparison.OrdinalIgnoreCase));
        if (ajoute is null)
            Lecteurs.Add(ajoute = new(Volumes.Reseau(dossier), false));
        // Le premier endroit déjà choisi, c'est du second qu'il s'agit.
        if (Lecteur is null || Lecteur == ajoute)
            Lecteur = ajoute;
        else
        {
            RemplirSeconds();
            Second = ajoute;
        }
    }

    // --- Ce qui n'est dans aucun de ces dossiers ---

    private readonly Fraicheur _oubliesLus = new();
    private IReadOnlyList<DossierOublie> _oublies = [];

    /// <summary>Parties de jeux, courriels : ce qui compte et que la liste ne prend pas.</summary>
    public IReadOnlyList<DossierOublie> Oublies { get => _oublies; private set { Changer(ref _oublies, value); base.Signaler(nameof(ADesOublies)); } }
    public bool ADesOublies => Oublies.Count > 0;

    private async Task ChercherOubliesAsync()
    {
        _oubliesLus.Noter();
        var copies = Dossiers.ToList();
        try { Oublies = Demonstration.Active ? Demonstration.Oublies() : await Task.Run(() => HorsDesDossiers.Chercher(copies, CancellationToken.None)); }
        catch (Exception e) when (ErreurWindows.Est(e)) { Suivi.NoterErreur("hors des dossiers", e); }
    }

    private void AjouterOublie(DossierOublie oublie)
    {
        if (!Dossiers.Any(d => Chemins.EstDans(oublie.Chemin, d)))
            Dossiers.Add(oublie.Chemin);
        Oublies = Oublies.Where(o => o != oublie).ToList();
        Message = EstChoisie ? $"{oublie.Nom} sera copié dès que tu auras choisi « Enregistrer les changements »." : "";
        Toucher();
    }

    private void AjouterDossier()
    {
        var dialogue = new OpenFolderDialog { Title = Langue.T("Dossier à sauvegarder") };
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
        var second = _second == LecteurSauvegardeVM.Aucun ? null : _second.Lecteur;
        bool premiere = false;
        var active = _reglage?.Active ?? true;
        Preferences.Modifier(p =>
        {
            // Relu ici : la tâche planifiée a pu noter une copie depuis l'ouverture de la page. Un endroit qui passe de second à premier garde son passé.
            var avant = p.Sauvegardes.ToList();
            p.Sauvegarde = Regler(l.Lecteur);
            p.SecondeSauvegarde = second is null ? null : Regler(second);

            ReglageSauvegarde Regler(Lecteur vers)
            {
                var r = avant.FirstOrDefault(a => a.Volume.Equals(vers.Volume, StringComparison.OrdinalIgnoreCase));
                premiere |= r is null;
                r ??= new() { Volume = vers.Volume, Choisie = DateTime.Now };
                if (vers.Racine != @"?:\")
                    r.Description = vers.Description;
                (r.Dossiers, r.Heures, r.JoursVersions, r.Active) = (Dossiers.ToList(), _rythme.Valeur, _duree.Valeur, active);
                return r;
            }
        });
        var refus = Planifier();
        Message = refus;
        Charger();
        if (!premiere || !Presents.Any())
            return;
        await SauvegarderAsync(false);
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

    // --- Un grand changement à confirmer ---

    private ReglageSauvegarde? EnAttente => new[] { _reglage, _reglageSecond }.OfType<ReglageSauvegarde>().FirstOrDefault(r => r.Attente.Length > 0);

    public string Attente => EnAttente?.Attente ?? "";
    public bool AttenteOtage => EnAttente is { AttenteOtage: true };
    public string ConseilAttente => EnAttente is not { } r ? ""
        : r.AttenteOtage ? $"Débranche {r.Description} maintenant : ce qui y est encore est peut-être ta seule bonne copie. Coupe Internet, puis suis « Une arnaque »."
        : "Si tu as fait ce ménage, dis-le et la copie suivra. Sinon, ces fichiers sont encore sur le disque de sauvegarde : tu peux les reprendre. En attendant, seuls les nouveaux fichiers se copient.";

    private async Task ConfirmerAsync()
    {
        if (MessageBox.Show(Langue.T(AttenteOtage ? $"{Attente}\n\nRemplacer quand même les copies par ces fichiers ?" : $"{Attente}\n\nC'est bien toi ? La copie suivra : ce qui a disparu ou changé ira dans les anciennes versions, gardées {Duree.Nom}."),
                Langue.T("Sauvegarde"), MessageBoxButton.OKCancel, AttenteOtage ? MessageBoxImage.Warning : MessageBoxImage.Question, MessageBoxResult.Cancel) == MessageBoxResult.OK)
            await SauvegarderAsync(true);
    }

    private async Task SauvegarderAsync(bool voulu)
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
            var bilans = new List<string>();
            var presents = Presents.ToList();
            foreach (var vers in presents.Count > 0 ? presents : [reglage])
            {
                var issue = await Task.Run(() => PassageSauvegarde.Passer(vers, DateTime.Now, avance, jeton, voulu && vers.Attente.Length > 0));
                bilans.Add((presents.Count > 1 ? $"Vers {vers.Description} : " : "") + (issue.Bilan?.Texte ?? $"Pas de sauvegarde : {issue.Raison}"));
                if (jeton.IsCancellationRequested)
                    break;
            }
            Message = string.Join(" ", bilans);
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
            var bilans = new List<string>();
            var presents = Presents.Where(r => r.Derniere is not null).ToList();
            foreach (var vers in presents.Count > 0 ? presents : [reglage])
            {
                var (bilan, raison) = await Task.Run(() => PassageSauvegarde.Controler(vers, DateTime.Now, OctetsRelus, avance, jeton));
                bilans.Add((presents.Count > 1 ? $"Sur {vers.Description} : " : "") + (bilan?.Texte ?? $"Pas de contrôle : {raison}"));
                if (jeton.IsCancellationRequested)
                    break;
            }
            Message = string.Join(" ", bilans);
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
        bool active = !EstActive;
        Preferences.Modifier(p => { foreach (var s in p.Sauvegardes) s.Active = active; });
        Charger();
    }

    /// <summary>Retire le réglage et la tâche ; les fichiers déjà copiés restent sur le disque.</summary>
    private void Abandonner()
    {
        if (MessageBox.Show("Ne plus sauvegarder ?\n\nLa tâche planifiée est retirée. Les fichiers déjà copiés restent sur le disque de sauvegarde : Hygie n'y touche pas.",
                "Sauvegarde", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        Preferences.Modifier(p => (p.Sauvegarde, p.SecondeSauvegarde) = (null, null));
        if (!Demonstration.Active && !Produit.DonneesDEssai)
            try { PassageSauvegarde.Deplanifier(); }
            // Sans réglage, la tâche restée là passe et ne fait rien.
            catch (Exception e) when (ErreurWindows.Est(e)) { Suivi.NoterErreur("planificateur", e); }
        Message = "Sauvegarde arrêtée. Les copies déjà faites sont toujours sur le disque.";
        Charger();
    }
}
