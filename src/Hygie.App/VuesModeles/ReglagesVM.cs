using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

/// <summary>Réglages de l'application elle-même. Chaque case s'applique tout de suite.</summary>
public sealed class ReglagesVM : Section
{
    private const int OngletNettoyage = 1;

    private Preferences _preferences = Preferences.Lire();
    private bool _administrateur;
    private string _message = "";

    public override string Titre => "Réglages";
    public override string Icone => "";
    public override IReadOnlyList<string> Onglets { get; } = ["Application", "Nettoyage", "À propos"];
    public override IEnumerable<(string, string, Action)> Contenu =>
    [
        ("Thème clair ou sombre", "apparence couleur nuit", () => Onglet = 0),
        ("Taille de l'affichage", "texte grand gros zoom lire vue accessibilité police", () => Onglet = 0),
        ("Affichage simple", "gros boutons facile parent enfant senior débutant menu caché", () => Onglet = 0),
        ("Icône près de l'horloge", "zone de notification croix fenêtre", () => Onglet = 0),
        ("Démarrer avec Windows", "ouverture de session", () => Onglet = 0),
        ("Toujours ouvrir en administrateur", "droits UAC", () => Onglet = 0),
        ("Nettoyage planifié", "chaque semaine automatique", () => Onglet = OngletNettoyage),
        ("Exclusions du nettoyage", "protéger garder dossier fichier", () => Onglet = OngletNettoyage),
        ("Suivi détaillé", "journal problème", () => Onglet = 2),
        ("Désinstaller Hygie", "retirer supprimer application", () => Onglet = 2),
    ];

    /// <summary>La taille change aussi au clavier, d'où qu'on soit.</summary>
    public ReglagesVM() => TailleTexte.Change += () => Signaler(nameof(Taille));

    public string Version => $"{Produit.Nom} {Produit.Version}";
    public string Donnees => Produit.Donnees;
    public ICommand VoirSupervisionCommande { get; } = new Commande(() => FenetrePrincipaleVM.Courante?.Aller<SupervisionVM>());
    public PlanificationVM Planification { get; } = new();
    public ExclusionsVM Exclusions { get; } = new();

    public ICommand OuvrirDonneesCommande { get; } = new Commande(() =>
    {
        Directory.CreateDirectory(Produit.Donnees);
        Lancement.Ouvrir(Produit.Donnees);
    });

    public ICommand OuvrirDepotCommande { get; } = new Commande(() =>
        Lancement.Ouvrir("https://github.com/Oceryon/Hygie-Keeper"));

    // Dans un processus à part : celui-ci doit se fermer pour que son dossier puisse partir.
    public ICommand DesinstallerCommande { get; } = new Commande(() =>
        Process.Start(Environment.ProcessPath!, Installation.ArgumentDesinstaller));

    public IReadOnlyList<ChoixVM> Themes { get; } = [new("Comme Windows", (int)ChoixTheme.Windows), new("Clair", (int)ChoixTheme.Clair), new("Sombre", (int)ChoixTheme.Sombre)];

    public IReadOnlyList<ChoixVM> Tailles { get; } = [new("Comme Windows", 0), .. TailleTexte.Choix.Select(c => new ChoixVM($"{c} %", c))];

    public ChoixVM Taille
    {
        // Écrite à la main dans le fichier, une autre valeur se montre par la plus proche.
        get => Tailles.MinBy(t => Math.Abs(t.Valeur - Preferences.Lire().Taille))!;
        set
        {
            if (value is not null && value.Valeur != Taille.Valeur)
                TailleTexte.Choisir(value.Valeur);
        }
    }

    public IReadOnlyList<ChoixTexteVM> Langues { get; } = [new("Comme Windows", ""), .. Langue.Offertes.Select(l => new ChoixTexteVM(l.Nom, l.Code))];

    public ChoixTexteVM LangueChoisie
    {
        get => Langues.FirstOrDefault(l => l.Valeur == _preferences.Langue) ?? Langues[0];
        set
        {
            if (value is null || value.Valeur == _preferences.Langue)
                return;
            Regler(p => p.Langue = value.Valeur);
            Signaler(nameof(LangueAttend));
        }
    }

    /// <summary>Les textes des pages se lisent à l'ouverture : la nouvelle langue attend la prochaine.</summary>
    public bool LangueAttend => Langue.CodePour(_preferences.Langue) != Langue.Code;
    public ICommand RouvrirCommande { get; } = new Commande(Elevation.Rouvrir);

    public ChoixVM Theme
    {
        get => Themes.First(t => t.Valeur == (int)_preferences.Theme);
        set
        {
            if (value is null || value.Valeur == (int)_preferences.Theme)
                return;
            Regler(p => p.Theme = (ChoixTheme)value.Valeur);
            Hygie.App.Theme.Choisir(Application.Current, _preferences.Theme);
        }
    }

    public bool IconeZone
    {
        get => _preferences.IconeZone;
        set
        {
            Regler(p => p.IconeZone = value);
            if (!value)
                LancerAvecWindows = false;
            ((App)Application.Current).AppliquerZone();
        }
    }

    /// <summary>Quatre gros boutons à la place du menu ; s'applique tout de suite.</summary>
    public bool AffichageSimple
    {
        get => _preferences.AffichageSimple;
        set
        {
            Regler(p => p.AffichageSimple = value);
            FenetrePrincipaleVM.Courante?.Simplifier(value);
        }
    }

    public bool TousLesOnglets
    {
        get => _preferences.TousLesOnglets;
        set
        {
            Regler(p => p.TousLesOnglets = value);
            Plus.Relire();
        }
    }

    public bool CroixRange
    {
        get => _preferences.CroixRange;
        set => Regler(p => p.CroixRange = value);
    }

    public bool LancerAvecWindows
    {
        get => Installation.LanceAvecWindows();
        set
        {
            if (value != Installation.LanceAvecWindows())
                Installation.LancerAvecWindows(value, Environment.ProcessPath!);
            Signaler();
        }
    }

    public bool PeutOuvrirEnAdministrateur { get; } = OuvertureAdministrateur.DossierSur(Environment.ProcessPath!);

    public string EtatAdministrateur => (Privileges.EstAdministrateur() ? "Hygie est ouverte en administrateur." : "Hygie est ouverte sans ces droits.")
        + (PeutOuvrirEnAdministrateur ? "" : " Réglage réservé à une installation dans Program Files : ailleurs, n'importe quel programme pourrait remplacer Hygie et recevoir ses droits.");

    public bool OuvrirEnAdministrateur
    {
        get => _administrateur;
        set
        {
            if (value != _administrateur && !Elevation.Regler(value))
                Message = value ? "Windows n'a pas donné son accord, rien n'a changé." : "Le réglage n'a pas pu être retiré, rien n'a changé.";
            else
                Message = value ? "C'est fait : dès la prochaine ouverture, sans question." : "";
            LireAdministrateur();
        }
    }

    public string Message
    {
        get => _message;
        private set => Changer(ref _message, value);
    }

    private void LireAdministrateur()
    {
        _administrateur = OuvertureAdministrateur.Active(Environment.ProcessPath!);
        Signaler(nameof(OuvrirEnAdministrateur));
    }

    public bool SuiviDetaille
    {
        get => _preferences.SuiviDetaille;
        set
        {
            Regler(p => p.SuiviDetaille = value);
            if (value)
                Suivi.Ouvrir("fenetre");
            else
                Suivi.Fermer("arrêté dans les Réglages");
        }
    }

    public ICommand OuvrirSuiviCommande { get; } = new Commande(() =>
        Lancement.Ouvrir(Suivi.Fichier!), () => Suivi.Fichier is not null);

    public ICommand OuvrirDossierSuiviCommande { get; } = new Commande(() =>
    {
        Directory.CreateDirectory(Suivi.Dossier);
        Lancement.Ouvrir(Suivi.Dossier);
    });

    public override void Activer()
    {
        _preferences = Preferences.Lire();
        Planification.LirePlanification();
        Exclusions.ChargerExclusions();
        LireAdministrateur();
        Signaler("");
    }

    private void Regler(Action<Preferences> changement)
    {
        _preferences = Preferences.Modifier(changement);
        Signaler("");
    }
}
