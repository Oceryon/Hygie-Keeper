namespace Hygie.App.VuesModeles;

/// <summary>Une entrée du menu de gauche.</summary>
public abstract class Section : ObservableObject
{
    public abstract string Titre { get; }
    public abstract string Icone { get; }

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

    public IReadOnlyList<Section> Sections { get; }

    public Section SectionCourante
    {
        get => _sectionCourante;
        set
        {
            var ancienne = _sectionCourante;
            if (Changer(ref _sectionCourante, value))
            {
                ancienne.Desactiver();
                value.Activer();
            }
        }
    }

    public FenetrePrincipaleVM()
    {
        // Icônes : glyphes de la police Segoe Fluent Icons, présente sur Windows 11.
        Sections =
        [
            new AccueilVM(),
            new NettoyageVM(),
            new DemarrageVM(),
            new ProgrammesVM(),
            new MisesAJourVM(),
            new NettoyageVM("Confidentialité", "\uEA18", "Confidentialité",
                "Traces d'utilisation de Windows et des navigateurs. Jamais les mots de passe ; cookies décochés (ils déconnectent des sites) ; navigateur fermé obligatoire pour ses bases.",
                Hygie.Coeur.Confidentialite.CatalogueConfidentialite.Toutes()),
            new BroyeurVM(),
            new EspaceVM(),
            new SurveillanceVM(),
            new ProtectionVM(),
            new HistoriqueVM(),
        ];
        _sectionCourante = Sections[0];
        _sectionCourante.Activer();
    }
}
