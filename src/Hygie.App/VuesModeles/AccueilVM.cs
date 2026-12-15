using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Suggestions;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed record LecteurVM(string Nom, string Detail, double PartUtilisee, bool Alerte);

public sealed record PassageVM(string Date, string Origine, string Libere);

public sealed class PointVerifieVM(PointVerifie point)
{
    public Niveau Niveau => point.Niveau;
    public string Sujet => point.Sujet;
    public string Detail => point.Detail;
    public bool EstAlerte => point.Niveau == Niveau.Alerte;
    public bool EstBon => point.Niveau == Niveau.Bon;
    public bool AVoir => !EstBon;

    public ICommand VoirCommande { get; } = new Commande(() =>
        FenetrePrincipaleVM.Courante?.Aller(point.Page));
}

public sealed class AccueilVM : Section
{
    private string _verdict = "Passe en revue disques, matériel, mises à jour, nettoyage, démarrage et registre. Rien n'est modifié.";
    private bool _verifie;
    private string _bilan = "";
    private string _planification = "";
    private string _resumeSuggestions = "";
    private string _messageOutils = "";
    private string _resumeSupervision = "";
    private bool _affichee;

    public override string Titre => "Accueil";
    public override string Icone => "";

    public ObservableCollection<PointVerifieVM> Points { get; } = [];
    public ICommand VerifierCommande { get; }

    public string Verdict
    {
        get => _verdict;
        private set => Changer(ref _verdict, value);
    }

    public bool Verifie
    {
        get => _verifie;
        private set => Changer(ref _verifie, value);
    }

    /// <summary>Les trois premières suggestions du dernier examen ; l'accueil n'en lance pas lui-même.</summary>
    public ObservableCollection<string> Suggestions { get; } = [];
    public ICommand VoirSuggestionsCommande { get; } = new Commande(() => FenetrePrincipaleVM.Courante?.Aller<SuggestionsVM>());

    public string ResumeSuggestions
    {
        get => _resumeSuggestions;
        private set => Changer(ref _resumeSuggestions, value);
    }

    public ICommand VoirSupervisionCommande { get; } = new Commande(() => FenetrePrincipaleVM.Courante?.Aller<SupervisionVM>());

    /// <summary>Les trois derniers événements à regarder depuis la dernière visite de la page Supervision.</summary>
    public ObservableCollection<string> Evenements { get; } = [];

    public string ResumeSupervision
    {
        get => _resumeSupervision;
        private set => Changer(ref _resumeSupervision, value);
    }

    public ObservableCollection<LecteurVM> Lecteurs { get; } = [];
    public ObservableCollection<PassageVM> Passages { get; } = [];

    public ICommand PointDeRestaurationCommande { get; }
    public ICommand NettoyageDeDisqueCommande { get; }
    public ICommand NettoyageComposantsCommande { get; }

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

    public AccueilVM()
    {
        Ronde.Change += () =>
        {
            if (_affichee)
                ChargerSupervision();
        };
        VerifierCommande = new CommandeAsynchrone(VerifierAsync, () => !Verifie);
        PointDeRestaurationCommande = new Commande(() => MessageOutils = OutilsWindows.CreerPointDeRestauration("Hygie")
            ? "Point de restauration demandé : la fenêtre PowerShell dit s'il a été créé (Windows n'en fait qu'un par 24 h, et seulement si la Protection du système est active)."
            : "Élévation refusée : aucun point de restauration créé.");
        NettoyageDeDisqueCommande = new Commande(() => MessageOutils = OutilsWindows.NettoyageDeDisque()
            ? "Nettoyage de disque de Windows ouvert. « Nettoyer les fichiers système » y donne accès aux anciennes mises à jour et à Windows.old."
            : "Le Nettoyage de disque n'a pas pu être lancé.");
        NettoyageComposantsCommande = new Commande(() => MessageOutils = OutilsWindows.NettoyageDesComposants()
            ? "DISM nettoie le magasin de composants (WinSxS) : cela peut prendre plusieurs minutes ; la fenêtre reste ouverte pour lire le résultat."
            : "Élévation refusée : DISM n'a pas été lancé.");
    }

    public override void Desactiver() => _affichee = false;

    public override void Activer()
    {
        _affichee = true;
        ChargerSupervision();
        ChargerLecteurs();
        ChargerHistorique();
        ChargerSuggestions();
        var p = NettoyagePlanifie.Lire();
        Planification = p is null
            ? "Aucun nettoyage planifié (page Réglages pour en créer un)."
            : $"Nettoyage planifié. {p.Texte}" + (p.Prochaine is { } d ? $" Prochain passage le {d:dd/MM/yyyy à HH:mm}." : "");
    }

    private async Task VerifierAsync()
    {
        Verifie = true;
        Points.Clear();
        var verifications = VerificationGenerale.Toutes();
        int restantes = verifications.Count;
        Verdict = "Vérification…";
        try
        {
            await VerificationGenerale.ExecuterAsync(verifications, points => System.Windows.Application.Current.Dispatcher.Invoke(() =>
            {
                foreach (var p in points)
                {
                    // Le plus important en haut, au fil des arrivées.
                    int rang = 0;
                    while (rang < Points.Count && Points[rang].Niveau >= p.Niveau)
                        rang++;
                    Points.Insert(rang, new PointVerifieVM(p));
                }
                if (--restantes > 0)
                    Verdict = $"Vérification… encore {restantes}.";
            }), CancellationToken.None);
            int alertes = Points.Count(p => p.EstAlerte), infos = Points.Count(p => p.AVoir && !p.EstAlerte);
            Verdict = (alertes, infos) switch
            {
                (0, 0) => $"Rien à faire. Vérifié à {DateTime.Now:HH:mm}.",
                (0, _) => $"Rien d'urgent ; {infos} point(s) à regarder si tu veux. Vérifié à {DateTime.Now:HH:mm}.",
                _ => $"{alertes} point(s) à traiter" + (infos > 0 ? $", {infos} à regarder si tu veux" : "") + $". Vérifié à {DateTime.Now:HH:mm}.",
            };
        }
        finally { Verifie = false; }
    }

    private void ChargerSupervision()
    {
        Evenements.Clear();
        var preferences = Preferences.Lire();
        if (!preferences.SupervisionActive)
        {
            ResumeSupervision = "En pause : rien n'est regardé, rien n'est noté.";
            return;
        }
        try
        {
            var nouveaux = Ronde.Nouveaux();
            foreach (var e in nouveaux.Take(3))
                Evenements.Add($"{e.Date:dd/MM HH:mm} · {e.Titre}");
            ResumeSupervision = nouveaux.Count switch
            {
                0 => "Rien à regarder depuis ta dernière visite.",
                <= 3 => "Depuis ta dernière visite.",
                _ => $"Les trois derniers sur {nouveaux.Count}, depuis ta dernière visite.",
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { ResumeSupervision = $"Journal illisible pour l'instant : {e.Message}"; }
    }

    private void ChargerSuggestions()
    {
        Suggestions.Clear();
        if (Examen.Dernier() is not { } dernier)
        {
            ResumeSuggestions = "Des décisions à prendre pour garder ce PC propre : vieux téléchargements, programmes oubliés, dossiers qui gonflent.";
            return;
        }
        var restantes = Reponses.Filtrer(dernier.Suggestions, Preferences.Lire().SuggestionsEcartees, DateTime.Now);
        foreach (var s in restantes.Take(3))
            Suggestions.Add(s.Taille > 0 ? $"{s.Titre} · {FormatTaille.Texte(s.Taille)}" : s.Titre);
        ResumeSuggestions = restantes.Count switch
        {
            0 => $"Rien à proposer, d'après l'examen du {dernier.Date:dd/MM/yyyy}.",
            <= 3 => $"Examen du {dernier.Date:dd/MM/yyyy}.",
            _ => $"Les trois premières sur {restantes.Count}, d'après l'examen du {dernier.Date:dd/MM/yyyy}.",
        };
    }

    private void ChargerLecteurs()
    {
        Lecteurs.Clear();
        double seuil = Preferences.Lire().SeuilDisque / 100.0;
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
                    100 * (1 - partLibre), partLibre < seuil));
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
