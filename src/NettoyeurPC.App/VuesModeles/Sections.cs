namespace NettoyeurPC.App.VuesModeles;

/// <summary>Une entrée du menu de gauche.</summary>
public abstract class Section : ObservableObject
{
    public abstract string Titre { get; }
    public abstract string Icone { get; }

    /// <summary>Appelé quand la page s'affiche (rafraîchir, démarrer un minuteur).</summary>
    public virtual void Activer() { }

    /// <summary>Appelé quand on la quitte.</summary>
    public virtual void Desactiver() { }
}

/// <summary>Module pas encore écrit : la page dit ce qu'il fera.</summary>
public sealed class SectionAVenir(string titre, string icone, string description, IReadOnlyList<string> fonctions) : Section
{
    public override string Titre => titre;
    public override string Icone => icone;
    public string Description => description;
    public IReadOnlyList<string> Fonctions => fonctions;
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
            new NettoyageVM(),
            new DemarrageVM(),
            new ProgrammesVM(),
            new NettoyageVM("Confidentialité", "\uEA18", "Confidentialité",
                "Traces d'utilisation de Windows et des navigateurs. Jamais les mots de passe ; cookies décochés (ils déconnectent des sites) ; navigateur fermé obligatoire pour ses bases.",
                NettoyeurPC.Coeur.Confidentialite.CatalogueConfidentialite.Toutes()),
            new BroyeurVM(),
            new EspaceVM(),
            new SurveillanceVM(),
            new SectionAVenir("Dossiers protégés", "\uE72E",
                "Masquer et verrouiller des dossiers par mot de passe.",
                ["Masquage et verrouillage par les droits NTFS, mot de passe haché (PBKDF2)",
                 "Limite assumée : un administrateur peut lever un verrou NTFS ; pour une vraie protection, chiffrement",
                 "Option de chiffrement réel du contenu (AES-256) à étudier"]),
        ];
        _sectionCourante = Sections[0];
    }
}
