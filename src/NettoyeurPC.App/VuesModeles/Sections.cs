namespace NettoyeurPC.App.VuesModeles;

/// <summary>Une entrée du menu de gauche.</summary>
public abstract class Section : ObservableObject
{
    public abstract string Titre { get; }
    public abstract string Icone { get; }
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
        set => Changer(ref _sectionCourante, value);
    }

    public FenetrePrincipaleVM()
    {
        // Icônes : glyphes de la police Segoe Fluent Icons, présente sur Windows 11.
        Sections =
        [
            new NettoyageVM(),
            new SectionAVenir("Démarrage", "\uE7E8",
                "Ce qui se lance avec Windows, et ce que ça coûte au démarrage.",
                ["Programmes lancés à l'ouverture de session (clés Run, dossier Démarrage), activables et désactivables sans rien supprimer",
                 "Tâches planifiées tierces", "Services non Microsoft", "Impact mesuré sur la durée du démarrage"]),
            new SectionAVenir("Programmes", "\uE74C",
                "Désinstaller proprement.",
                ["Liste des programmes installés avec taille et date", "Désinstallation par le programme lui-même",
                 "Recherche des restes (dossiers, raccourcis) après désinstallation, avec aperçu avant suppression"]),
            new SectionAVenir("Confidentialité", "\uEA18",
                "Effacer les traces d'utilisation.",
                ["Historique, cookies et données de formulaire des navigateurs, au choix par navigateur",
                 "Documents récents, listes de raccourcis, historique de l'Exécuter",
                 "Broyeur de fichiers (écrasement avant suppression ; sans effet garanti sur SSD, ce sera dit)"]),
            new SectionAVenir("Espace disque", "\uEDA2",
                "Voir où va la place.",
                ["Carte des dossiers les plus lourds", "Plus gros fichiers", "Doublons (comparaison par empreinte)"]),
            new SectionAVenir("Surveillance", "\uE9D9",
                "L'état du PC en un coup d'œil.",
                ["Processus les plus gourmands", "Températures et santé des disques (SMART)",
                 "Nettoyage planifié par le Planificateur de tâches"]),
            new SectionAVenir("Dossiers protégés", "\uE72E",
                "Masquer et verrouiller des dossiers par mot de passe.",
                ["Masquage et verrouillage par les droits NTFS, mot de passe haché (PBKDF2)",
                 "Limite assumée : un administrateur peut lever un verrou NTFS ; pour une vraie protection, chiffrement",
                 "Option de chiffrement réel du contenu (AES-256) à étudier"]),
        ];
        _sectionCourante = Sections[0];
    }
}
