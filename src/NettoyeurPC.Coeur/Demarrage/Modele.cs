namespace NettoyeurPC.Coeur.Demarrage;

public enum OrigineDemarrage
{
    RegistreUtilisateur,
    RegistreMachine,
    RegistreMachine32,
    DossierUtilisateur,
    DossierCommun,
    TachePlanifiee,
}

/// <summary>
/// Un programme lancé au démarrage de Windows ou à l'ouverture de session.
/// <paramref name="Cle"/> identifie l'élément dans sa source : nom de la valeur de registre,
/// nom du fichier du dossier Démarrage, ou chemin complet de la tâche planifiée.
/// </summary>
public sealed record ElementDemarrage(
    string Nom,
    string Cle,
    string Commande,
    string? Executable,
    string? Editeur,
    OrigineDemarrage Origine,
    bool EstActif,
    bool CibleIntrouvable)
{
    /// <summary>
    /// Modifier ce qui est commun à tous les utilisateurs exige les droits administrateur. Pour une
    /// tâche planifiée, on ne le sait qu'en essayant : elle est traitée comme modifiable.
    /// </summary>
    public bool NecessiteAdmin => Origine is OrigineDemarrage.RegistreMachine or OrigineDemarrage.RegistreMachine32 or OrigineDemarrage.DossierCommun;

    public string Groupe => Origine switch
    {
        OrigineDemarrage.TachePlanifiee => "Tâches planifiées (ouverture de session ou démarrage)",
        OrigineDemarrage.DossierUtilisateur or OrigineDemarrage.DossierCommun => "Dossiers Démarrage",
        _ => "Registre",
    };

    public string Emplacement => Origine switch
    {
        OrigineDemarrage.RegistreUtilisateur => "Registre, utilisateur courant (HKCU\\…\\Run)",
        OrigineDemarrage.RegistreMachine => "Registre, tous les utilisateurs (HKLM\\…\\Run)",
        OrigineDemarrage.RegistreMachine32 => "Registre, tous les utilisateurs, 32 bits (HKLM\\WOW6432Node\\…\\Run)",
        OrigineDemarrage.DossierUtilisateur => "Dossier Démarrage de l'utilisateur",
        OrigineDemarrage.DossierCommun => "Dossier Démarrage commun",
        OrigineDemarrage.TachePlanifiee => $"Planificateur de tâches : {Cle}",
        _ => "",
    };
}
