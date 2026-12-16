# Sûreté

Un nettoyeur qui se trompe détruit des données, et une application qui s'ouvre en administrateur doit le mériter. Voici ce que le code s'impose ; l'essentiel est couvert par des essais.

## Signaler une faille

Ouvre un [ticket](https://codeberg.org/oceryon/hygie/issues) qui dit seulement « faille de sécurité » et la page concernée, sans le détail : on conviendra là d'un échange privé. Pour un défaut sans risque, un ticket ordinaire suffit.

Seule la dernière version est corrigée.

## Règles de suppression

1. Jamais de traversée de jonction ni de lien symbolique : un lien dans `%TEMP%` vers Documents ne fait pas vider Documents.
2. Jamais de fichier « en nuage » OneDrive : supprimer l'espace réservé le supprimerait sur tous les appareils.
3. Jamais de forçage : un fichier verrouillé est laissé en place et compté.
4. Les fichiers récents sont gardés : moins de 24 heures dans les temporaires, 3 jours pour Windows Update.
5. Les dossiers racines sont conservés ; seuls leurs sous-dossiers vides partent.
6. Rien n'est effacé sans aperçu ni confirmation, et chaque suppression est tracée dans `%LocalAppData%\Hygie\journaux`. Le nettoyage planifié, réglé une fois, ne redemande pas.
7. Ce qui est dans les exclusions n'est jamais supprimé : vérifié à l'analyse, et de nouveau au nettoyage.
8. Ailleurs que dans le Nettoyage et la Confidentialité, rien n'est définitif sans le dire : Corbeille pour les fichiers, sauvegarde `.reg` ou `.xml` avant tout retrait dans le registre ou le Planificateur. Seul le Broyeur détruit, après une confirmation qui le dit.
9. Le nettoyage planifié est plus prudent que le manuel : catégories cochées par défaut seulement, et toute catégorie dont un logiciel est ouvert est sautée.
10. Ce qui ne tient pas dans la Corbeille n'y est pas envoyé : Windows l'effacerait pour de bon.

## Vie privée

Hygie n'envoie rien. Les seuls échanges avec Internet passent par winget et Windows Update, quand tu lances « Tout vérifier », que tu ouvres la page Mises à jour ou que tu as planifié des mises à jour.

Un veilleur interroge l'antenne Starlink de la maison, si elle existe, à l'adresse locale 192.168.100.1. Hygie lit seulement son état et ses dernières coupures : elle ne règle rien, et ne demande ni n'affiche sa position géographique. La question ne franchit pas plus de quatre routeurs ; sans réponse, elle n'est reposée qu'une fois par heure. Couper le veilleur « Antenne Starlink déplacée » arrête tout échange avec elle.

La supervision ne regarde jamais, quel que soit le réglage : les touches frappées, le presse-papiers, l'image de l'écran, le titre des fenêtres, les sites visités, le contenu des fichiers. Le Broyeur et les Dossiers protégés ne laissent aucun nom de fichier, ni dans le journal ni dans le suivi.

## Ouverture en administrateur

Le principe : une tâche du Planificateur sans déclencheur, « Hygie - administrateur », créée avec l'accord donné à la première installation. Hygie lancée normalement lui demande de l'ouvrir, puis se retire. Les précautions :

- l'application est dans Program Files et la tâche n'est modifiable que par un administrateur : sinon, n'importe quel programme en ferait sa porte d'entrée ;
- la tâche ne laisse passer que trois demandes : ouvrir une page, se ranger dans la zone, attendre la fin d'une autre Hygie ;
- les dossiers, fichiers et sites ouverts depuis Hygie le sont par le Bureau, avec des droits ordinaires ; de même les mises à jour que winget refuse en administrateur, celles des logiciels installés pour ton seul compte.

Les passages hebdomadaires (nettoyage, mises à jour) prennent les mêmes droits que l'ouverture.

Ce que cela coûte : un logiciel malveillant déjà actif dans ta session peut viser un programme ouvert en administrateur plus facilement que la fenêtre d'accord de Windows. Un lecteur réseau monté dans l'Explorateur peut aussi être invisible d'Hygie. Le réglage se coupe dans Réglages, onglet Application.

## Limites à connaître

- La supervision n'est pas un antivirus : elle signale, elle ne bloque rien, et elle ne voit que pendant qu'Hygie tourne.
- Le verrou des Dossiers protégés est une autorisation de Windows : un administrateur la lève. [Étude du chiffrement](docs/etude-chiffrement.md).
- Le Broyeur ne garantit rien sur un SSD ; la vraie protection y est BitLocker.
