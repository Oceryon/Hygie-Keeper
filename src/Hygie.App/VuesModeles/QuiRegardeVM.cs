using System.Windows.Input;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Securite;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed class AccesVM(AccesCapteur acces, string signature, DateTime maintenant)
{
    public string Nom => acces.Nom;
    public string Quand { get; } = QuiRegarde.Quand(acces, maintenant);
    public bool EnCours => acces.EnCours;

    /// <summary>Où il est, et ce qui ferait tiquer : plus de fichier, pas de signature.</summary>
    public string Detail { get; } = string.Join(" ", new[]
    {
        acces.DuBureau ? $"{acces.Cle}." : "Application du Microsoft Store.",
        acces.Disparu ? "Ce fichier n'est plus là : programme mis à jour ou retiré." : signature,
        acces.Permis ? "" : "N'en a plus le droit.",
    }.Where(t => t.Length > 0));

    public override string ToString() => $"{Nom}, {Quand}";
}

public sealed class CapteurVM : ObservableObject
{
    private const int Montres = 4;
    private readonly IReadOnlyList<AccesVM> _acces;
    private bool _estOuvert;

    internal CapteurVM(CapteurWindows capteur, IReadOnlyDictionary<string, string> signatures, DateTime maintenant)
    {
        Capteur = capteur;
        _acces = capteur.Acces.Select(a => new AccesVM(a, signatures.GetValueOrDefault(a.Cle, ""), maintenant)).ToList();
        RegleCommande = new Commande(() => Lancement.Ouvrir(capteur.Reglage));
        BasculerCommande = new Commande(() => EstOuvert = !EstOuvert);
    }

    internal CapteurWindows Capteur { get; }
    public string Nom => Capteur.Nom;

    public string Etat => !Capteur.Ouvert ? "Coupé pour tous les programmes."
        : (_acces.Count == 0 ? "Personne ne s'en est servi. " : "") + (Capteur.BureauOuvert ? "Ouvert aux programmes de bureau, tous ensemble : Windows n'a qu'un interrupteur pour eux."
            : "Coupé pour les programmes de bureau ; les applications du Microsoft Store ont chacune leur réglage.");

    public IReadOnlyList<AccesVM> Acces => EstOuvert ? _acces : _acces.Take(Montres).ToList();
    public bool ADesAutres => _acces.Count > Montres;
    public string LibelleAutres => EstOuvert ? "Masquer les plus anciens" : $"Montrer {(_acces.Count - Montres == 1 ? "l'autre" : $"les {_acces.Count - Montres} autres")}";
    public string LibelleRegler => $"Régler dans Windows : {Nom.ToLowerInvariant()}";
    public ICommand RegleCommande { get; }
    public ICommand BasculerCommande { get; }

    public bool EstOuvert
    {
        get => _estOuvert;
        set
        {
            if (!Changer(ref _estOuvert, value))
                return;
            Signaler(nameof(Acces));
            Signaler(nameof(LibelleAutres));
        }
    }

    public override string ToString() => Nom;
}

public sealed class ExtensionVoitToutVM(ExtensionNavigateur extension, Action<ExtensionNavigateur> voir)
{
    public string Nom => extension.Nom;
    public bool EstAlerte { get; } = QuiRegarde.PoseeParUnAutre(extension);

    public string Detail { get; } = extension.Navigateur + (extension.Date is { } d ? $", depuis le {d.ToString("d MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("fr-FR"))}" : "") + ". " + extension.Origine switch
    {
        OrigineExtension.AutreProgramme => "Posée par un autre programme : si tu ne l'as pas voulue, retire-la.",
        OrigineExtension.Dossier => "Chargée depuis un dossier du PC, sans passer par la boutique : à garder seulement si c'est toi.",
        OrigineExtension.Imposee => "Imposée par une règle du PC : normal sur un PC d'entreprise, suspect ailleurs.",
        _ => "Installée par toi.",
    };

    public ICommand VoirCommande { get; } = new Commande(() => voir(extension));
    public override string ToString() => Nom;
}

/// <summary>Caméra, micro, position : qui s'en est servi et quand. Et les extensions qui lisent toutes les pages.</summary>
public sealed class QuiRegardeVM : Section
{
    private readonly Fraicheur _lecture = new(TimeSpan.FromMinutes(1));
    private bool _occupe;
    private string _verdict = "", _resumeExtensions = "";

    public override string Titre => "Qui regarde, qui écoute";
    public override string Icone => "\uE720";
    public override ICommand Rafraichir => ActualiserCommande;
    public override IEnumerable<(string, string, Action)> Contenu =>
    [
        ("Caméra", "webcam espion filmer vidéo", () => { }), ("Micro", "microphone écoute espion son", () => { }), ("Position", "localisation gps où je suis", () => { }),
        ("Extensions qui voient tout", "navigateur droits mots de passe", () => { }),
    ];

    public ICommand ActualiserCommande { get; }
    public IReadOnlyList<CapteurVM> Capteurs { get; private set; } = [];
    public IReadOnlyList<ExtensionVoitToutVM> Extensions { get; private set; } = [];

    public bool Occupe { get => _occupe; private set => Changer(ref _occupe, value); }

    /// <summary>Ce qui se passe à l'instant.</summary>
    public string Verdict { get => _verdict; private set => Changer(ref _verdict, value); }
    public bool EnCours { get; private set; }
    public string ResumeExtensions { get => _resumeExtensions; private set => Changer(ref _resumeExtensions, value); }

    public QuiRegardeVM() => ActualiserCommande = new CommandeAsynchrone(ChargerAsync, () => !Occupe);

    public override void Activer()
    {
        if (!Occupe && _lecture.EstPerimee)
            _ = ChargerAsync();
    }

    private async Task ChargerAsync()
    {
        _lecture.Noter();
        Occupe = true;
        try
        {
            if (Demonstration.Active)
                Montrer(Demonstration.Capteurs(), new Dictionary<string, string>());
            else
            {
                var capteurs = await Task.Run(QuiRegarde.Lire);
                Montrer(capteurs, new Dictionary<string, string>());
                // Lire des signatures prend du temps : les noms et les heures n'attendent pas.
                Montrer(capteurs, await Task.Run(() => Signer(capteurs)));
            }
        }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            Suivi.NoterErreur("capteurs", e);
            Verdict = $"Windows n'a pas laissé lire qui s'en sert : {e.Message.Trim()}";
        }
        try { Montrer(Demonstration.Active ? Demonstration.Extensions() : await Task.Run(ExtensionsNavigateur.Lister)); }
        catch (Exception e) when (ErreurWindows.Est(e))
        {
            Suivi.NoterErreur("extensions", e);
            ResumeExtensions = $"Les extensions n'ont pas pu être lues : {e.Message.Trim()}";
        }
        finally { Occupe = false; }
    }

    /// <summary>Seul ce qui inquiète se dit : la signature en règle d'un programme n'apprend rien.</summary>
    private static Dictionary<string, string> Signer(IReadOnlyList<CapteurWindows> capteurs) =>
        capteurs.SelectMany(c => c.Acces).Where(a => a is { DuBureau: true, Disparu: false }).Select(a => a.Cle).Distinct()
            .Select(c => (Chemin: c, Signature: Signatures.Lire(c))).Where(s => s.Signature.Etat is not (EtatSignature.Valide or EtatSignature.Inconnue))
            .ToDictionary(s => s.Chemin, s => s.Signature.Phrase);

    private void Montrer(IReadOnlyList<CapteurWindows> capteurs, IReadOnlyDictionary<string, string> signatures)
    {
        var ouverts = Capteurs.Where(c => c.EstOuvert).Select(c => c.Capteur.Cle).ToHashSet();
        Capteurs = capteurs.Select(c => new CapteurVM(c, signatures, DateTime.Now) { EstOuvert = ouverts.Contains(c.Cle) }).ToList();
        Verdict = Dire(capteurs);
        EnCours = capteurs.Any(c => c.EnCours);
        Signaler(nameof(Capteurs));
        Signaler(nameof(EnCours));
    }

    internal static string Dire(IReadOnlyList<CapteurWindows> capteurs)
    {
        var actifs = capteurs.Where(c => c.EnCours).Select(c => $"{c.Nom} : {string.Join(", ", c.Acces.Where(a => a.EnCours).Select(a => a.Nom))}").ToList();
        return actifs.Count == 0 ? "En ce moment, personne ne se sert de la caméra, du micro ni de ta position." : $"En ce moment. {string.Join(". ", actifs)}.";
    }

    private void Montrer(IReadOnlyList<ExtensionNavigateur> extensions)
    {
        var voient = QuiRegarde.ToutVoir(extensions);
        Extensions = voient.Select(e => new ExtensionVoitToutVM(e, x => FenetrePrincipaleVM.Courante?.Aller<ProgrammesVM>().MontrerExtension(x.Id))).ToList();
        int autres = voient.Count(QuiRegarde.PoseeParUnAutre);
        ResumeExtensions = voient.Count == 0 ? "Aucune extension en service ne lit toutes tes pages."
            : $"{Mots.Nombre(voient.Count, "extension lit", "extensions lisent")} toutes les pages que tu ouvres, mots de passe tapés compris. Un bloqueur de publicités ou un coffre à mots de passe en a besoin ; une barre d'achats, non."
                + (autres > 0 ? $" {Mots.Nombre(autres, "n'a pas été installée", "n'ont pas été installées")} par toi." : "");
        Signaler(nameof(Extensions));
    }
}
