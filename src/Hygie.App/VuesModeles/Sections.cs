using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

/// <summary>Une entrée du menu de gauche.</summary>
public abstract class Section : ObservableObject
{
    public abstract string Titre { get; }
    public abstract string Icone { get; }

    /// <summary>Thème du menu, posé par la fenêtre ; vide pour les pages du haut.</summary>
    public string Groupe { get; init; } = "";

    /// <summary>Appelé quand la page s'affiche (rafraîchir, démarrer un minuteur).</summary>
    public virtual void Activer() { }

    /// <summary>Appelé quand on la quitte.</summary>
    public virtual void Desactiver() { }

    /// <summary>Nom lu par les lecteurs d'écran dans le menu.</summary>
    public override string ToString() => Titre;
}

public sealed class FenetrePrincipaleVM : ObservableObject
{
    private Section _sectionCourante;
    private IDisposable? _silence;

    public string Droits { get; } = Privileges.EstAdministrateur() ? "Administrateur" : "Droits ordinaires";

    public string DetailDroits { get; } = Privileges.EstAdministrateur()
        ? "Hygie est ouverte en administrateur : rien ne lui est interdit. Se change dans les Réglages."
        : "Certains nettoyages et réglages demandent l'administrateur. Les Réglages permettent de toujours ouvrir Hygie ainsi.";

    public IReadOnlyList<Section> Sections { get; }

    /// <summary>Les mêmes pages, réunies par thème.</summary>
    public System.Windows.Data.ListCollectionView Menu { get; }

    public Section SectionCourante
    {
        get => _sectionCourante;
        set
        {
            var ancienne = _sectionCourante;
            if (Changer(ref _sectionCourante, value))
            {
                long depart = System.Diagnostics.Stopwatch.GetTimestamp();
                SuiviFenetre.Action = value.Titre;
                ancienne.Desactiver();
                _silence?.Dispose();
                // Ces deux pages manient des fichiers qu'on veut faire disparaître : leur nom n'entre pas dans le suivi.
                _silence = value is BroyeurVM or ProtectionVM ? Suivi.Taire() : null;
                value.Activer();
                Suivi.NoterDuree("page", value.Titre, depart, 0.5);
            }
        }
    }

    /// <summary>Va à la page de ce titre ; ne fait rien si elle n'existe pas.</summary>
    public void Aller(string titre) => SectionCourante = Sections.FirstOrDefault(s => s.Titre == titre) ?? SectionCourante;

    /// <summary>Va à la page de ce type et la rend, pour lui dire quoi montrer.</summary>
    public T Aller<T>() where T : Section
    {
        var section = Sections.OfType<T>().First();
        SectionCourante = section;
        return section;
    }

    public static FenetrePrincipaleVM? Courante => System.Windows.Application.Current.MainWindow?.DataContext as FenetrePrincipaleVM;

    public FenetrePrincipaleVM()
    {
        // Icônes : glyphes de la police Segoe Fluent Icons, présente sur Windows 11.
        Sections =
        [
            new AccueilVM(),
            new SuggestionsVM(),
            new NettoyageVM { Groupe = "Ménage" },
            new RegistreVM { Groupe = "Ménage" },
            new EspaceVM { Groupe = "Ménage" },
            new DemarrageVM { Groupe = "Logiciels" },
            new ProgrammesVM { Groupe = "Logiciels" },
            new MisesAJourVM { Groupe = "Logiciels" },
            new OptimisationVM { Groupe = "Le PC" },
            new SupervisionVM { Groupe = "Le PC" },
            new NettoyageVM("Confidentialité", "\uEA18", "Confidentialité",
                "Traces d'utilisation de Windows et des navigateurs. Jamais les mots de passe ; cookies décochés (ils déconnectent des sites) ; navigateur fermé obligatoire pour ses bases.",
                Hygie.Coeur.Confidentialite.CatalogueConfidentialite.Toutes()) { Groupe = "Vie privée" },
            new BroyeurVM { Groupe = "Vie privée" },
            new ProtectionVM { Groupe = "Vie privée" },
            new HistoriqueVM { Groupe = "Hygie" },
            new ReglagesVM { Groupe = "Hygie" },
        ];
        Menu = new System.Windows.Data.ListCollectionView(Sections.ToList());
        Menu.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription(nameof(Section.Groupe)));
        _sectionCourante = Sections[0];
        _sectionCourante.Activer();
    }
}
