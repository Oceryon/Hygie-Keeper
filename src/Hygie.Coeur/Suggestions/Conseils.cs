namespace Hygie.Coeur.Suggestions;

public sealed record Conseil(string Id, string Titre, string Raison);

/// <summary>Des habitudes, chacune avec sa raison. Une seule à la fois, et celle qu'on a comprise ne revient pas.</summary>
public static class Conseils
{
    public static IReadOnlyList<Conseil> Tous { get; } =
    [
        new("desinstaller", "Désinstalle un programme, ne supprime pas son dossier",
            "Son désinstallateur retire aussi ses services, ses tâches planifiées et ses entrées de démarrage. Le dossier effacé à la main les laisse derrière, et ils échouent en silence."),
        new("place-ssd", "Garde 10 à 15 % de libre sur un SSD",
            "Presque plein, il écrit plus lentement et s'use plus vite, faute de place pour déplacer ses données. Windows a aussi besoin de place pour ses grosses mises à jour."),
        new("source", "Télécharge chez l'éditeur ou par winget",
            "Certains sites de téléchargement enveloppent le programme dans un autre installateur, qui en ajoute. Pendant une installation, choisis « personnalisée » et décoche ce que tu n'as pas demandé."),
        new("registre", "N'attends pas de vitesse d'un nettoyage du registre",
            "Windows va droit à la clé qu'il cherche : quelques centaines d'entrées mortes ne le ralentissent pas. C'est du rangement, utile surtout après une désinstallation ratée."),
        new("redemarrer", "Redémarre de temps en temps, au lieu d'arrêter",
            "Avec le démarrage rapide, « Arrêter » met le cœur de Windows en veille et le reprend tel quel. Seul « Redémarrer » repart de zéro."),
        new("sauvegarde", "Une copie sur le même disque n'est pas une sauvegarde",
            "Si le disque tombe, les deux partent ensemble. Il faut un autre support, et de préférence un exemplaire ailleurs que chez toi."),
        new("corbeille", "La place ne revient qu'une fois la Corbeille vidée",
            "Un fichier supprimé y reste entier. C'est voulu : jette un œil dedans avant de la vider."),
        new("onedrive", "OneDrive : « Libérer de l'espace » plutôt que « Supprimer »",
            "Le premier retire la copie du PC et garde le fichier en ligne. Le second le supprime sur tous tes appareils."),
        new("antivirus", "Un seul antivirus à la fois",
            "Deux protections en temps réel se disputent chaque fichier ouvert, et le PC ralentit. Celle de Windows s'efface d'elle-même quand tu en installes une autre."),
        new("cache", "Ne vide pas le cache du navigateur par habitude",
            "Il se remplit de nouveau dès les premières visites, qui seront plus lentes. Vide-le pour un site qui s'affiche mal, ou quand la place manque vraiment."),
        new("editeur", "Lis le nom de l'éditeur avant de dire Oui à Windows",
            "La fenêtre qui demande les droits administrateur montre qui a signé le programme. Un « Éditeur inconnu » sur un fichier que tu n'as pas cherché est une bonne raison de dire Non."),
    ];

    /// <summary>Le conseil du jour parmi ceux qui restent ; <paramref name="decalage"/> passe aux suivants.</summary>
    public static Conseil? Choisir(IReadOnlyCollection<string> compris, DateTime maintenant, int decalage = 0)
    {
        var restants = Tous.Where(c => !compris.Contains(c.Id)).ToList();
        return restants.Count == 0 ? null : restants[(maintenant.DayOfYear + decalage) % restants.Count];
    }
}
