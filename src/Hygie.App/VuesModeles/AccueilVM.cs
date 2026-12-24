using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Suggestions;
using Hygie.Coeur.Supervision;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed record LecteurVM(string Racine, string Nom, string Detail, double PartUtilisee, bool Alerte)
{
    public string Part => $"{PartUtilisee:N0} %";

    public ICommand AnalyserCommande { get; } = new Commande(() => FenetrePrincipaleVM.Courante?.Aller<EspaceVM>().Examiner(Racine));

    public override string ToString() => $"{Nom}, {Detail}";
}

public sealed record PassageVM(string Date, string Origine, string Libere);

/// <summary>Une suggestion ou un événement, résumé sur une ligne de l'Accueil.</summary>
public sealed record LigneAccueilVM(string Titre, string Detail, ICommand Commande)
{
    public override string ToString() => Detail.Length == 0 ? Titre : $"{Titre}, {Detail}";
}

/// <summary>Une barre d'un histogramme ; la part va de 0 à 1, sur la plus haute.</summary>
/// <param name="Valeur">Écrite au-dessus de la plus haute barre seulement ; les autres se lisent au survol.</param>
public sealed record BarreVM(string Libelle, string Bulle, double Part, string Valeur)
{
    private const double HauteurMaximale = 92;

    public double Hauteur => Part <= 0 ? 0 : Math.Max(3, Part * HauteurMaximale);

    public override string ToString() => Bulle;

    public static IReadOnlyList<BarreVM> Depuis(IReadOnlyList<PeriodeHistorique> periodes, Func<DateTime, string> libelle, Func<DateTime, string> nom)
    {
        long plusHaut = periodes.Count == 0 ? 0 : periodes.Max(p => p.Octets);
        bool ecrit = false;
        return periodes.Select(p =>
        {
            bool premier = !ecrit && plusHaut > 0 && p.Octets == plusHaut;
            ecrit |= premier;
            var passages = p.Passages == 0 ? "aucun passage" : Mots.Nombre(p.Passages, "passage");
            return new BarreVM(libelle(p.Debut), $"{nom(p.Debut)} : {(p.Passages == 0 ? passages : $"{FormatTaille.Texte(p.Octets)} libérés, {passages}")}",
                plusHaut == 0 ? 0 : (double)p.Octets / plusHaut, premier ? FormatTaille.Texte(p.Octets) : "");
        }).ToList();
    }
}

public sealed class PointVerifieVM(PointVerifie point)
{
    public PointVerifie Point => point;
    public Niveau Niveau => point.Niveau;
    public string Sujet => point.Sujet;
    public string Detail => point.Detail;
    public string Geste => point.Geste;
    public string GesteComplet => $"{point.Geste} : {point.Sujet}";
    public bool EstAlerte => point.Niveau == Niveau.Alerte;
    public bool EstBon => point.Niveau == Niveau.Bon;

    public ICommand VoirCommande { get; } = new Commande(() => FenetrePrincipaleVM.Courante?.Aller(point.Page));

    public override string ToString() => $"{Sujet} : {Detail}";
}

public sealed class AccueilVM : Section
{
    private const int Semaines = 12, DerniersPassages = 5;

    private string _titreEtat = "";
    private string _verdict = "";
    private Niveau? _etat;
    private bool _verifie;
    private double _progression;
    private string _bilan = "";
    private string _liberes = "";
    private string _planification = "";
    private string _resumeSuggestions = "";
    private string _nombreSuggestions = "";
    private string _gainSuggestions = "";
    private ResultatExamen? _examen;
    private bool _relit, _relitTout;
    private readonly System.Windows.Threading.DispatcherTimer _minuteur = new() { Interval = TimeSpan.FromMinutes(30) };
    private string _messageOutils = "";
    private string _resumeSupervision = "";
    private string _nombreEvenements = "";
    private LecteurVM? _lecteurSysteme;
    private IReadOnlyList<BarreVM> _barres = [];
    private bool _affichee;

    public override string Titre => "Accueil";
    public override string Icone => "";
    public override ICommand Rafraichir => VerifierCommande;

    // --- État ---

    /// <summary>Ce qui demande un regard, le plus important en haut.</summary>
    public ObservableCollection<PointVerifieVM> Points { get; } = [];

    /// <summary>Ce qui va bien, en pastilles.</summary>
    public ObservableCollection<PointVerifieVM> Bons { get; } = [];
    public ICommand VerifierCommande { get; }

    /// <summary>Le nettoyage, le registre et les logiciels, à la suite.</summary>
    public ToutReglerVM ToutRegler { get; }

    public string TitreEtat { get => _titreEtat; private set => Changer(ref _titreEtat, value); }
    /// <summary>Vide sur un PC personnel.</summary>
    public string MentionEntreprise => Entreprise.Gere ? $"Ce PC est géré par {Entreprise.Nom}. Hygie marque ce que ton entreprise a réglé, et ne te conseille pas ce qui n'est pas de ton ressort." : "";

    public string Verdict { get => _verdict; private set => Changer(ref _verdict, value); }

    /// <summary>Vérification en cours.</summary>
    public bool Verifie { get => _verifie; private set => Changer(ref _verifie, value); }
    public double Progression { get => _progression; private set => Changer(ref _progression, value); }
    public bool EstBon => _etat is Niveau.Bon or Niveau.Information;
    public bool EstAlerte => _etat == Niveau.Alerte;

    // --- Chiffres ---

    public LecteurVM? LecteurSysteme { get => _lecteurSysteme; internal set => Changer(ref _lecteurSysteme, value); }
    public string Liberes { get => _liberes; private set => Changer(ref _liberes, value); }
    public string NombreSuggestions { get => _nombreSuggestions; private set => Changer(ref _nombreSuggestions, value); }
    public string GainSuggestions { get => _gainSuggestions; private set => Changer(ref _gainSuggestions, value); }
    public string NombreEvenements { get => _nombreEvenements; private set => Changer(ref _nombreEvenements, value); }
    public ICommand VoirEspaceCommande { get; } = new Commande(() => FenetrePrincipaleVM.Courante?.Aller<EspaceVM>());
    public ICommand VoirHistoriqueCommande { get; } = new Commande(() => FenetrePrincipaleVM.Courante?.Aller("Historique"));

    // --- Détails ---

    /// <summary>Les trois premières suggestions du dernier examen, mises à jour à part : elles sont déjà dites en haut.</summary>
    public ObservableCollection<LigneAccueilVM> Suggestions { get; } = [];
    public ICommand VoirSuggestionsCommande { get; } = new Commande(() => FenetrePrincipaleVM.Courante?.Aller<SuggestionsVM>());
    public string ResumeSuggestions { get => _resumeSuggestions; private set => Changer(ref _resumeSuggestions, value); }

    /// <summary>Les trois derniers événements à regarder depuis la dernière visite de la page Supervision.</summary>
    public ObservableCollection<LigneAccueilVM> Evenements { get; } = [];
    public ICommand VoirSupervisionCommande { get; } = new Commande(() => FenetrePrincipaleVM.Courante?.Aller("Supervision"));
    public string ResumeSupervision { get => _resumeSupervision; private set => Changer(ref _resumeSupervision, value); }

    public ObservableCollection<LecteurVM> Lecteurs { get; } = [];
    public ObservableCollection<PassageVM> Passages { get; } = [];

    /// <summary>Place libérée par semaine.</summary>
    public IReadOnlyList<BarreVM> Barres { get => _barres; private set => Changer(ref _barres, value); }
    public string Bilan { get => _bilan; private set => Changer(ref _bilan, value); }
    public bool ADesPassages => Passages.Count > 0;
    public string Planification { get => _planification; private set => Changer(ref _planification, value); }

    public ICommand PointDeRestaurationCommande { get; }
    public ICommand NettoyageDeDisqueCommande { get; }
    public ICommand NettoyageComposantsCommande { get; }
    public string MessageOutils { get => _messageOutils; private set => Changer(ref _messageOutils, value); }

    /// <summary>Pour le nombre du menu, tant que la page Suggestions n'a pas été ouverte.</summary>
    public event Action<int>? SuggestionsComptees;

    public AccueilVM()
    {
        Ronde.Change += () =>
        {
            if (_affichee)
                ChargerSupervision();
        };
        // La fenêtre peut rester ouverte des jours sur cette page.
        _minuteur.Tick += (_, _) =>
        {
            if (CommandeAsynchrone.Ouvertes == 0)
                Activer();
        };
        VeilleLogiciels.Change += () =>
        {
            ChargerSuggestions();
            if (_affichee && !Verifie)
                MontrerDerniere();
        };
        VerifierCommande = new CommandeAsynchrone(VerifierAsync, () => !Verifie);
        PointDeRestaurationCommande = new CommandeAsynchrone(CreerPointAsync);
        ToutRegler = new ToutReglerVM(RelirePagesAsync);
        NettoyageDeDisqueCommande = new Commande(() => MessageOutils = OutilsWindows.NettoyageDeDisque()
            ? "Nettoyage de disque de Windows ouvert. « Nettoyer les fichiers système » y donne accès aux anciennes mises à jour et à Windows.old."
            : "Le Nettoyage de disque n'a pas pu être lancé.");
        NettoyageComposantsCommande = new CommandeAsynchrone(NettoyerComposantsAsync);
        MontrerDerniere();
    }

    private async Task CreerPointAsync()
    {
        if (!Privileges.EstAdministrateur())
        {
            MessageOutils = OutilsWindows.CreerPointDeRestauration("Hygie")
                ? "Point de restauration demandé : la fenêtre PowerShell dit s'il a été créé (Windows n'en fait qu'un par 24 h, et seulement si la Protection du système est active)."
                : "Élévation refusée : aucun point de restauration créé.";
            return;
        }
        MessageOutils = "Windows crée un point de restauration…";
        MessageOutils = await Task.Run(() => PointDeRestauration.Creer("Hygie"));
    }

    /// <summary>« Tout régler » vient d'agir : les points et les chiffres d'en bas en disent le résultat.</summary>
    private async Task RelirePagesAsync(IReadOnlyList<string> pages)
    {
        foreach (var p in pages)
            NoterVisite(p);
        ChargerLecteurs();
        ChargerHistorique();
        await RelireAsync();
    }

    private async Task NettoyerComposantsAsync()
    {
        if (!Privileges.EstAdministrateur())
        {
            MessageOutils = OutilsWindows.NettoyageDesComposants()
                ? "DISM nettoie les composants de Windows dans sa fenêtre. Compte quelques minutes ; elle attend une touche à la fin."
                : "Élévation refusée : DISM n'a pas été lancé.";
            return;
        }
        await TravailLong.ExecuterAsync("DISM nettoie les composants de Windows. Compte quelques minutes, parfois plus d'une heure ; tu peux changer de page.", "Composants non nettoyés", m => MessageOutils = m,
            OutilsWindows.NettoyerComposantsAsync);
    }

    public override IEnumerable<(string, string, Action)> Contenu =>
    [
        ("Tout vérifier", "santé disques pilotes mises à jour contrôle examen", () => VerifierCommande.Execute(null)),
        ("Tout régler", "nettoyage registre mises à jour ménage en un clic", () => ToutRegler.PreparerCommande.Execute(null)),
        ("Point de restauration", "outils de Windows sauvegarde retour en arrière", () => { }),
        ("Nettoyage de disque de Windows", "outils cleanmgr Windows.old", () => { }),
        ("Nettoyer les composants (DISM)", "outils WinSxS magasin", () => { }),
    ];

    public override void Desactiver()
    {
        _affichee = false;
        _minuteur.Stop();
    }

    private readonly HashSet<string> _pagesVues = [];
    private bool _premiere = true;

    /// <summary>La page a été quittée : ce que la dernière vérification en disait a pu changer.</summary>
    public void NoterVisite(string titre) => _pagesVues.Add(titre);

    /// <summary>
    /// Une fois « Tout vérifier » lancé, l'Accueil se tient à jour : tout se refait en silence chaque jour, les suggestions
    /// comprises. Entre-temps, seuls se relisent les points dont la page vient d'être visitée ; tous à l'ouverture, Hygie
    /// ayant pu être fermée. Qui n'a jamais rien demandé n'a que l'invitation.
    /// </summary>
    private async Task RelireAsync()
    {
        // Les images de la documentation montrent un PC inventé.
        if (Demonstration.Active || _relit)
            return;
        _relit = true;
        try
        {
            await RelirePointsAsync();
            await RelireSuggestionsAsync();
        }
        catch (Exception e) when (ErreurWindows.Est(e)) { Suivi.NoterErreur("accueil", e); }
        finally { _relit = false; }
    }

    private async Task RelireSuggestionsAsync()
    {
        if (Examen.Dernier() is not { } dernier)
            return;
        var examen = DateTime.Now - dernier.Date > TimeSpan.FromDays(1) ? await Examen.ExecuterAsync(CancellationToken.None) : await Task.Run(() => Examen.Actualiser(dernier));
        _examen = examen;
        ChargerSuggestions();
    }

    private async Task RelirePointsAsync()
    {
        var vues = _premiere ? VerificationGenerale.Toutes().Select(v => v.Page.Split(" › ")[0]).ToList() : _pagesVues.ToList();
        _pagesVues.Clear();
        _premiere = false;
        if (Verifie || DerniereVerification.Lire() is not { } derniere)
            return;
        bool tout = derniere.EstARefaire(DateTime.Now);
        // winget ne s'interroge pas tout seul si on l'a coupé.
        var refaire = tout ? VerificationGenerale.Toutes().Where(v => v.Page != VerificationGenerale.PageLogiciels || Preferences.Lire().ChercherLogiciels).ToList()
            : derniere.ARefaire(VerificationGenerale.Toutes(), vues);
        if (refaire.Count == 0)
            return;
        var points = new System.Collections.Concurrent.ConcurrentBag<PointVerifie>();
        _relitTout = tout;
        try
        {
            if (tout)
                MontrerDerniere();
            await VerificationGenerale.ExecuterAsync(refaire, lus => { foreach (var p in lus) points.Add(p); }, CancellationToken.None);
        }
        finally { _relitTout = false; }
        // Une vérification complète, lancée entre-temps, en sait plus.
        if (Verifie || DerniereVerification.Lire() is not { } actuelle || actuelle.Date != derniere.Date)
        {
            if (!Verifie)
                MontrerDerniere();
            return;
        }
        (tout ? new DerniereVerification(DateTime.Now, points.ToList()) : actuelle.Avec(refaire, points)).Enregistrer();
        MontrerDerniere();
    }

    public override void Activer()
    {
        _affichee = true;
        _minuteur.Start();
        ChargerSupervision();
        ChargerLecteurs();
        ChargerHistorique();
        ChargerSuggestions();
        if (!Verifie)
            MontrerDerniere();
        _ = LirePlanificationAsync();
        _ = RelireAsync();
    }

    /// <summary>Le Planificateur de Windows répond parfois lentement : hors du fil de la fenêtre.</summary>
    private async Task LirePlanificationAsync()
    {
        var p = await Task.Run(() => NettoyagePlanifie.Lire());
        Planification = p is null
            ? "Aucun nettoyage automatique : il se règle dans les Réglages."
            : p.Prochaine is { } d ? $"Prochain nettoyage automatique le {d:dddd d MMMM à HH:mm}." : p.Texte;
    }

    // --- Tout vérifier ---

    private async Task VerifierAsync()
    {
        Verifie = true;
        Points.Clear();
        Bons.Clear();
        Progression = 0;
        Etat(null);
        var verifications = VerificationGenerale.Toutes().Append(new Verification("Hygie Keeper", VerificationGenerale.PageHygie, async _ => [await VersionAsync()])).ToList();
        int faites = 0;
        TitreEtat = "Vérification…";
        Verdict = "Disques, matériel, mises à jour (Hygie et Windows compris), nettoyage, démarrage et registre. Rien n'est modifié.";
        try
        {
            await VerificationGenerale.ExecuterAsync(verifications, points => System.Windows.Application.Current.Dispatcher.Invoke(() =>
            {
                Ranger(points);
                Progression = 100.0 * ++faites / verifications.Count;
            }), CancellationToken.None);
            // La version d'Hygie ne se garde pas : une fois installée, l'annonce resterait affichée.
            var lue = new DerniereVerification(DateTime.Now, Points.Concat(Bons).Select(p => p.Point).Where(p => p.Page != VerificationGenerale.PageHygie).ToList());
            await Task.Run(lue.Enregistrer);
            Conclure(lue.Date);
        }
        catch
        {
            // Sans quoi l'Accueil afficherait « Vérification… » pour toujours.
            MontrerDerniere();
            throw;
        }
        finally { Verifie = false; }
    }

    /// <summary>
    /// « Tout vérifier » est une demande explicite : Hygie cherche sa nouvelle version, sauf si la recherche est coupée
    /// dans les Réglages. Le résultat allume aussi le menu, comme la recherche quotidienne.
    /// </summary>
    private static async Task<PointVerifie> VersionAsync()
    {
        if (Demonstration.Active)
            return VerificationGenerale.VersionHygie(null, Produit.Version);
        if (!Preferences.Lire().ChercherVersions)
            return new("Hygie Keeper", $"Version {Produit.Version} ; la recherche des nouvelles versions est coupée dans les Réglages.", Niveau.Bon, VerificationGenerale.PageHygie);
        try
        {
            return VerificationGenerale.VersionHygie((await VeilleVersion.ChercherAsync())?.Version, Produit.Version);
        }
        catch (ErreurMiseAJour e)
        {
            return new("Hygie Keeper", $"Nouvelle version non cherchée : {e.Message.Trim()}", Niveau.Information, VerificationGenerale.PageHygie);
        }
    }

    private void Ranger(IReadOnlyList<PointVerifie> points)
    {
        foreach (var p in points)
        {
            if (p.Niveau == Niveau.Bon)
            {
                Bons.Add(new PointVerifieVM(p));
                continue;
            }
            // Le plus important en haut, au fil des arrivées.
            int rang = 0;
            while (rang < Points.Count && Points[rang].Niveau >= p.Niveau)
                rang++;
            Points.Insert(rang, new PointVerifieVM(p));
        }
    }

    private void MontrerDerniere()
    {
        var derniere = DerniereVerification.Lire();
        Points.Clear();
        Bons.Clear();
        if (derniere is null || derniere.EstAncienne(DateTime.Now))
        {
            Etat(null);
            TitreEtat = "Un coup d'œil ?";
            Verdict = (derniere is null ? "" : $"La dernière vérification date du {derniere.Date:d MMMM}. ")
                + (_relitTout ? "Hygie refait le tour en ce moment ; rien n'est modifié."
                    : "Hygie passe en revue disques, matériel, mises à jour (Hygie et Windows compris), nettoyage, démarrage et registre. Rien n'est modifié.");
            // Les mises à jour se savent sans rien vérifier d'autre.
            Ranger(Attendues().Where(p => p.Niveau != Niveau.Bon).ToList());
            return;
        }
        // Le nombre de logiciels retenu ce jour-là s'efface devant celui qu'on connaît maintenant.
        Ranger(derniere.Points.Where(p => !VeilleLogiciels.Connue || p.Page != VerificationGenerale.PageLogiciels).Concat(Attendues()).ToList());
        Conclure(derniere.Date);
    }

    private static IReadOnlyList<PointVerifie> Attendues()
    {
        var points = new List<PointVerifie>();
        if (VeilleVersion.Disponible is { } nouvelle)
            points.Add(VerificationGenerale.VersionHygie(nouvelle.Version, Produit.Version));
        if (VeilleLogiciels.Connue)
            points.Add(VeilleLogiciels.Point);
        return points;
    }

    private void Conclure(DateTime date)
    {
        int alertes = Points.Count(p => p.EstAlerte), infos = Points.Count - alertes;
        var quand = date.Date == DateTime.Today ? $"Vérifié aujourd'hui à {date:HH:mm}." : $"Vérifié le {date:dddd d MMMM à HH:mm}.";
        if (_relitTout)
            quand += " Nouveau tour en cours…";
        Etat(alertes > 0 ? Niveau.Alerte : infos > 0 ? Niveau.Information : Niveau.Bon);
        (TitreEtat, Verdict) = (alertes, infos) switch
        {
            (0, 0) => ("Rien à faire", quand),
            (0, 1) => ("Rien d'urgent", $"Un point à regarder si tu veux. {quand}"),
            (0, _) => ("Rien d'urgent", $"{infos} points à regarder si tu veux. {quand}"),
            (1, _) => ("Un point à traiter", quand),
            _ => ($"{alertes} points à traiter", quand),
        };
    }

    private void Etat(Niveau? etat)
    {
        _etat = etat;
        Signaler(nameof(EstBon));
        Signaler(nameof(EstAlerte));
    }

    // --- Résumés ---

    private void ChargerSupervision()
    {
        Evenements.Clear();
        if (!Preferences.Lire().SupervisionActive)
        {
            NombreEvenements = "En pause";
            ResumeSupervision = "Rien n'est regardé, rien n'est noté.";
            return;
        }
        try
        {
            var nouveaux = Ronde.Nouveaux();
            // Cinq codes refusés de suite prendraient toute la place.
            var groupes = Evenement.Regrouper(nouveaux);
            foreach (var (e, fois) in groupes.Take(3))
                Evenements.Add(new(e.Titre, (fois == 1 ? "" : $"{fois} fois, ") + (e.Date.Date == DateTime.Today ? $"{e.Date:HH:mm}" : $"{e.Date:dd/MM HH:mm}"), VoirSupervisionCommande));
            int autres = nouveaux.Count - groupes.Take(3).Sum(g => g.Fois);
            NombreEvenements = nouveaux.Count == 0 ? "Aucun" : $"{nouveaux.Count:N0}";
            ResumeSupervision = nouveaux.Count == 0 ? "Rien à regarder depuis ta dernière visite."
                : autres == 0 ? "" : $"et {Mots.Nombre(autres, "autre")} depuis ta dernière visite.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            NombreEvenements = "?";
            ResumeSupervision = $"Journal illisible pour l'instant : {e.Message}";
        }
    }

    private void ChargerSuggestions()
    {
        Suggestions.Clear();
        var attendues = VeilleLogiciels.Suggestions();
        // Le même examen, débarrassé de ce qui a été réglé depuis.
        var dernier = Examen.Dernier() is { } lu && _examen?.Date == lu.Date ? _examen : Examen.Dernier();
        GainSuggestions = "à décider";
        if (dernier is null && attendues.Count == 0)
        {
            NombreSuggestions = "À voir";
            ResumeSuggestions = "Des décisions à prendre pour garder ce PC propre : vieux téléchargements, programmes oubliés, dossiers qui gonflent.";
            return;
        }
        var restantes = Reponses.Filtrer([.. attendues, .. dernier?.Suggestions ?? []], Preferences.Lire().SuggestionsEcartees, DateTime.Now);
        var autres = restantes.Where(s => !MisesAJourAttendues.Est(s)).ToList();
        foreach (var s in autres.Take(3))
            Suggestions.Add(new(s.Titre, s.Taille > 0 ? FormatTaille.Texte(s.Taille) : "", new Commande(() => FenetrePrincipaleVM.Courante?.Aller<SuggestionsVM>().Ouvrir(s.Id))));
        if (Suggestion.GainTexte(restantes) is { Length: > 0 } gain)
            GainSuggestions = gain;
        NombreSuggestions = restantes.Count == 0 ? "Aucune" : $"{restantes.Count:N0}";
        SuggestionsComptees?.Invoke(restantes.Count);
        var examen = dernier is null ? "" : $", d'après l'examen du {dernier.Date:d MMMM}";
        ResumeSuggestions = autres.Count switch
        {
            0 => (restantes.Count == 0 ? "Rien à proposer" : "Rien d'autre que les mises à jour") + examen + ".",
            <= 3 => "",
            _ => $"et {Mots.Nombre(autres.Count - 3, "autre")}{examen}.",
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
                Lecteurs.Add(new LecteurVM(d.Name, nom,
                    $"{FormatTaille.Texte(d.AvailableFreeSpace)} libres sur {FormatTaille.Texte(d.TotalSize)}",
                    100 * (1 - partLibre), partLibre < seuil));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        var systeme = Path.GetPathRoot(Environment.SystemDirectory);
        LecteurSysteme = Lecteurs.FirstOrDefault(l => l.Racine.Equals(systeme, StringComparison.OrdinalIgnoreCase)) ?? Lecteurs.FirstOrDefault();
    }

    private void ChargerHistorique()
    {
        var historique = Historique.Lire();
        long total = historique.Sum(h => h.Octets);
        long mois = historique.Where(h => h.Date > DateTime.Now.AddDays(-30)).Sum(h => h.Octets);
        Liberes = FormatTaille.Texte(mois);
        Bilan = historique.Count == 0
            ? "Aucun nettoyage enregistré pour l'instant."
            : $"{FormatTaille.Texte(total)} en {Mots.Nombre(historique.Count, "passage")} depuis le {historique[0].Date:d MMMM yyyy}.";
        Barres = BarreVM.Depuis(Historique.ParSemaine(historique, Semaines, DateTime.Now), d => $"{d:dd/MM}", d => $"Semaine du {d:d MMMM}");
        Passages.Clear();
        foreach (var h in historique.TakeLast(DerniersPassages).Reverse())
            Passages.Add(new PassageVM($"{h.Date:dd/MM HH:mm}", h.Origine, FormatTaille.Texte(h.Octets)));
        Signaler(nameof(ADesPassages));
    }
}
