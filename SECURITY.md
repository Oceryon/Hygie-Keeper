# Sûreté

Un nettoyeur qui se trompe détruit des données, et une application qui s'ouvre en administrateur doit le mériter. Voici ce que le code s'impose ; l'essentiel est couvert par des essais.

## Signaler une faille

Par le [formulaire privé de GitHub](https://github.com/Oceryon/Hygie-Keeper/security/advisories/new) : seul l'auteur le lit. Dis la page concernée, ce qu'un attaquant y gagnerait, et comment le refaire. Pour un défaut sans risque, un ticket ordinaire suffit.

Seule la dernière version est corrigée.

## Règles de suppression

1. Jamais de traversée de jonction ni de lien symbolique : un lien dans `%TEMP%` vers Documents ne fait pas vider Documents.
2. Jamais de fichier « en nuage » OneDrive : supprimer l'espace réservé le supprimerait sur tous les appareils.
3. Jamais de forçage : un fichier verrouillé est laissé en place et compté.
4. Les fichiers récents sont gardés : moins de 24 heures dans les temporaires, 3 jours pour Windows Update.
5. Les dossiers racines sont conservés ; seuls leurs sous-dossiers vides partent.
6. Rien n'est effacé sans aperçu ni confirmation, et chaque suppression est tracée dans `%LocalAppData%\Hygie\journaux`. Le nettoyage planifié, réglé une fois, ne redemande pas.
7. Ce qui est dans les exclusions n'est jamais supprimé : vérifié à l'analyse, et de nouveau au nettoyage.
8. Ailleurs que dans le Nettoyage et les traces de la Vie privée, rien n'est définitif sans le dire : Corbeille pour les fichiers, sauvegarde `.reg` ou `.xml` avant tout retrait dans le registre ou le Planificateur. Seul le Broyeur détruit, après une confirmation qui le dit.
9. Le nettoyage planifié est plus prudent que le manuel : catégories cochées par défaut seulement, et toute catégorie dont un logiciel est ouvert est sautée.
10. Ce qui ne tient pas dans la Corbeille n'y est pas envoyé : Windows l'effacerait pour de bon.

## Face à un programme malveillant

Hygie administrateur ne doit pas devenir l'escabeau d'un programme qui, lui, n'a aucun droit. Ce que l'utilisateur peut écrire, ce programme le peut aussi : réglages, sauvegardes, variables d'environnement, liens. Hygie s'en méfie donc.

- Avant de supprimer ou d'écrire, elle demande à Windows où mène vraiment le fichier qu'elle tient ouvert. Un dossier échangé contre une jonction entre l'analyse et le nettoyage ne la détourne pas ; un fichier à plusieurs noms (lien physique) n'est jamais réécrit.
- En administrateur, elle tient ses dossiers de données ouverts : on ne peut ni les renommer ni les remplacer. S'ils mènent déjà ailleurs, elle refuse de s'ouvrir.
- Chaque sauvegarde prise en administrateur a son empreinte dans une partie du registre réservée aux administrateurs. Une sauvegarde sans ce sceau montre son contenu avant d'être restaurée, et « Annuler » est la réponse par défaut.
- L'ouverture en administrateur passe par `Hygie.Lanceur.exe`, un programme natif : il retire les variables qui feraient charger un fichier étranger au moteur .NET, avant que celui-ci démarre. L'installateur, qui tourne sur .NET Framework, passe par lui aussi : c'est le lanceur que Windows te demande d'autoriser. Il vérifie l'empreinte de l'installateur, le recopie dans Program Files et l'y démarre. Un fichier posé d'avance dans Téléchargements n'est donc pas chargé.
- Un passage planifié qui reçoit les droits d'administrateur est réécrit à neuf : seuls le jour et l'heure sont repris de l'ancien.
- Ce qu'un outil de Windows écrit pour Hygie administrateur, comme le rapport de batterie, va dans un dossier que seul un administrateur peut changer.
- Verrouiller, masquer ou chiffrer un dossier protégé est refusé si un lien a pris sa place.
- Les composants de Windows sont demandés par leur identifiant : leur nom se détourne dans le registre de l'utilisateur.
- Les outils de Windows se lancent par leur chemin complet, jamais par leur seul nom ; les bibliothèques se prennent dans System32 ou le dossier d'Hygie.
- Un carnet de PC est un fichier ordinaire, que n'importe quel programme peut réécrire. Rien n'en est appliqué sans une liste à relire et un clic : un logiciel ne s'installe que par son identifiant winget, un réglage de Windows que s'il est dans le catalogue d'Hygie, et les fichiers ne reviennent que dans ton dossier personnel ou sur un autre disque que celui de Windows.
- Un identifiant winget ou une adresse ne part dans une commande qu'après contrôle de sa forme.

Les essais d'`AttaquesTests.cs` et d'`EscaladeTests.cs` jouent le rôle de ce programme ; `outils/essai-jetable.ps1` pose les mêmes pièges à l'installateur, sur un vrai Windows.

## Fabrication

Ce qui compile Hygie peut la piéger autant que son code.

- Les actions de GitHub sont figées par leur empreinte, et les paquets par `packages.lock.json` : un contenu changé sous le même nom arrête la compilation.
- CodeQL relit le code à chaque demande de fusion et chaque semaine ; une dépendance connue pour une faille fait échouer la compilation.
- Aucun fichier publié ne contient de chemin du PC qui l'a compilé : `outils/construire.ps1` le vérifie.

## Vie privée

Hygie n'envoie rien de ce qu'elle voit sur ton PC. Ses échanges avec Internet :

- winget et Windows Update, quand tu lances « Tout vérifier », que tu ouvres la page Mises à jour, que la page Sécurité trouve un logiciel à corriger ou que tu as planifié des mises à jour ; winget aussi quatre fois par jour, pour dire ce qui attend, ce qui se coupe dans Mises à jour, onglet « Logiciels » ;
- GitHub, une fois par jour et à chaque ouverture, pour savoir si une nouvelle Hygie est sortie. La demande ne porte que le nom « Hygie » : ni version, ni identifiant. Comme tout site visité, GitHub (Microsoft) voit ton adresse IP. Cela se coupe dans Mises à jour, onglet « Hygie Keeper » ;
- le NIST (`nvd.nist.gov`) et la CISA (`cisa.gov`), seulement après ton premier « Chercher les failles », puis une fois par jour. Hygie prend leurs listes entières, les mêmes pour tout le monde, et compare ici : aucun nom de logiciel ne part. « Chaque jour » se coupe dans la page Sécurité. Le bouton « Fiche » ouvre la page d'une faille dans ton navigateur.

Le carnet du PC reste sur ton disque de sauvegarde. Il liste tes logiciels, tes réglages et le nom du PC ; aucun mot de passe ni clé de licence n'y est.

« Qui regarde, qui écoute » lit le registre que Windows tient lui-même de la caméra, du micro et de la position. Hygie n'ouvre aucun de ces appareils.

Un veilleur interroge l'antenne Starlink de la maison, si elle existe, à l'adresse locale 192.168.100.1. Hygie lit seulement son état et ses dernières coupures : elle ne règle rien, et ne demande ni n'affiche sa position géographique. La question ne franchit pas plus de quatre routeurs ; sans réponse, elle n'est reposée qu'une fois par heure. Si une antenne a répondu, son veilleur apparaît dans la Supervision, et le couper arrête tout échange avec elle.

Pendant une coupure d'Internet, et une fois de temps en temps quand tout va bien, Hygie demande à la box de la maison si elle répond (un simple « ping » à son adresse locale). La question ne va pas plus loin que la box. Couper le veilleur des coupures l'arrête.

« Ça ne marche pas », seulement quand tu choisis « Pas d'Internet », demande à la box si elle répond et au DNS de ta connexion l'adresse de `www.msftconnecttest.com`, le site que Windows interroge déjà lui-même pour savoir s'il est en ligne. Aucune page n'est chargée. Pour le micro et la caméra, Hygie lit les réglages de Windows : elle n'ouvre aucun des deux.

« Essayer le matériel » est le seul endroit où Hygie écoute : quatre secondes, quand tu cliques « Parler », pour te les faire réentendre. Rien ne va sur le disque. La caméra s'essaie dans l'application de Windows. L'essai du clavier ne voit que les touches frappées dans sa fenêtre, et n'en retient que lesquelles marchent.

« Demander de l'aide » écrit un texte et te le montre ; Hygie ne l'envoie nulle part. Elle en retire ce qu'elle reconnaît : ton nom, celui du PC, tes réseaux, les adresses, les comptes, les clés de licence. Les noms de tes programmes y restent, et un nom qu'elle ne connaît pas aussi : relis avant de le donner.

« Une arnaque » garde sur ce PC ce que tu as coché, rien d'autre. Les sites autorisés à t'envoyer des notifications se lisent dans les réglages de tes navigateurs, sans toucher à l'historique.

La clé de récupération d'un disque n'est ni affichée, ni gardée, ni notée dans un journal. Hygie la demande à Windows quand tu cliques « Écrire la clé », l'écrit où tu dis, et n'en retient que l'identifiant et la date. Ce fichier ouvre le disque : c'est à toi de le ranger loin du PC.

`telephone.txt` retient la taille, la date et le nom des photos déjà copiées, pour ne pas les reprendre. Il reste sur ce PC.

Faire revenir un fichier resté en ligne le demande à ton propre service (OneDrive ou autre), par Windows. Hygie ne parle pas à ce service et n'a pas accès à ton compte.

« Famille » n'existe que si tu choisis un dossier partagé. Ce PC y dépose son nom, sa place libre, l'âge de sa sauvegarde et le nom des points à voir ; ni fichier, ni logiciel, ni compte. Qui peut ouvrir ce dossier peut le lire. Et comme n'importe qui peut y écrire, ce qui en vient n'est que montré : Hygie ne reprend que les sujets qu'elle connaît, juge elle-même ce qui est grave, et n'agit jamais d'après un autre PC. Une demande d'aide ou un geste proposé y passe sous un simple nom, pris dans une liste écrite dans le code : une phrase, une adresse ou un ordre glissé dans le dossier est ignoré. Un geste ouvre une page, rien d'autre. Si ce dossier est en ligne, le service choisi voit ces résumés.

« Appareils », seulement quand tu cliques, envoie un « ping » à chaque adresse du réseau de la maison, lit les adresses de carte que Windows en retient, et demande leur nom à ta box ; si ta connexion emploie un serveur de noms d'Internet, elle ne demande rien, pour ne pas lui donner les adresses de la maison. Hygie n'essaie d'entrer nulle part, et ne parcourt ni un réseau public d'Internet, ni un grand réseau, ni celui d'un PC géré. Si Windows ne tient pas le réseau pour privé, elle demande d'abord s'il est à toi. `appareils.json` garde sur ce PC les adresses vues et les noms que tu donnes ; le suivi n'en retient que le nombre.

« Depuis quand ? » lit les journaux de Windows et « Fichiers abîmés » le contenu de tes documents, sans rien envoyer. Le suivi n'en garde que des nombres. `mis-de-cote.json` retient le chemin des dossiers que tu as mis de côté ; comme n'importe quel programme peut l'écrire, Hygie n'y lit que ce qui est dans son propre dossier de l'autre disque, et ne remet rien dans Windows, les programmes ou leurs données.

« Avant d'envoyer », « Un fichier qui résiste », « Disque à vider » et la recherche dans le texte lisent tes fichiers sur ce PC et n'envoient rien ; la lecture des images est celle de Windows, elle aussi sur place. Rien de ce qui est lu n'est gardé : le suivi n'en retient que des nombres. « Avant d'envoyer » ne modifie jamais l'original, et ne voit que ce qu'il connaît : ce que l'image montre, ou une note qu'un logiciel cache à sa façon, y reste.

« Favoris » lit les favoris des navigateurs, sans ouvrir leurs mots de passe ni leur historique, et n'écrit jamais dans un navigateur. La copie est un fichier ordinaire dans ta sauvegarde : qui ouvre ce disque peut le lire.

« Préparer un fichier » et « Photos par date » lisent et écrivent sur ce PC, par les outils d'image de Windows ; rien n'est envoyé, et le suivi n'en garde que des nombres. `photos-rangees.json` retient d'où vient chaque photo rangée, pour pouvoir la remettre ; Hygie n'y lit que des endroits du dossier rangé.

« Changer de disque » demande à Windows de changer l'adresse d'un dossier de ton compte. La copie n'est lisible que par toi, Windows et les administrateurs, dès sa création, et chaque fichier est comparé à l'original avant le changement. Si le disque choisi n'est pas chiffré alors que l'actuel l'est, Hygie le dit avant.

« Secours » lit l'état de la réparation de Windows. La fiche ne porte ni la clé de récupération, ni un mot de passe : elle laisse une ligne pour écrire où tu les ranges.

« Wi-Fi » lit le signal que la carte reçoit, seulement quand tu cliques. Windows exige pour cela que la localisation soit permise aux applications de bureau, parce que les réseaux voisins disent où tu es : Hygie ne demande pas ta position, et des réseaux voisins ne garde que leur nombre, ni nom ni adresse. `wifi-pieces.json` reste sur ce PC.

« Papiers » écrit dans Documents, « Papiers du PC », et n'en fait rien sortir. « Développement » interroge git sans rien envoyer, jamais en administrateur, et laisse de côté un dépôt dont la configuration nomme des commandes à lancer.

La supervision ne regarde jamais, quel que soit le réglage : les touches frappées, le presse-papiers, l'image de l'écran, le titre des fenêtres, les sites visités, le contenu des fichiers. Le Broyeur et les Dossiers protégés ne laissent aucun nom de fichier, ni dans le journal ni dans le suivi.

## Ouverture en administrateur

Le principe : une tâche du Planificateur sans déclencheur, « Hygie - administrateur », créée avec l'accord donné à la première installation si tu laisses la case cochée. Hygie lancée normalement lui demande de l'ouvrir, puis se retire. Les précautions :

- l'application est dans Program Files et la tâche n'est modifiable que par un administrateur : sinon, n'importe quel programme en ferait sa porte d'entrée ;
- la tâche ne laisse passer que trois demandes : ouvrir une page, se ranger dans la zone, attendre la fin d'une autre Hygie ;
- les dossiers, fichiers et sites ouverts depuis Hygie le sont par le Bureau, avec des droits ordinaires ; de même les mises à jour que winget refuse en administrateur, celles des logiciels installés pour ton seul compte.

Les passages hebdomadaires (nettoyage, mises à jour) prennent les mêmes droits que l'ouverture.

Ce que cela coûte : un logiciel malveillant déjà actif dans ta session peut viser un programme ouvert en administrateur plus facilement que la fenêtre d'accord de Windows. Un lecteur réseau monté dans l'Explorateur peut aussi être invisible d'Hygie. Le réglage se coupe dans Réglages, onglet Application.

## Mises à jour d'Hygie

Hygie tourne souvent en administrateur : ce qu'elle installe doit venir de son auteur, pas seulement de la bonne page.

- Chaque version est annoncée par un fichier signé (ECDSA P-256), qui donne l'empreinte de l'installateur. La clé secrète reste chez l'auteur, hors de GitHub ; sa moitié publique est dans le code.
- Signature absente ou fausse, empreinte différente, version plus ancienne : refus, et le fichier est supprimé. Un compte GitHub piraté ne suffit pas.
- En administrateur, l'installateur est posé dans Program Files et tenu ouvert entre son contrôle et son lancement : aucun programme sans ces droits ne peut le remplacer.
- L'ancienne version n'est retirée qu'une fois la nouvelle complète à sa place.
- Depuis la 1.45.0, Hygie ouverte en administrateur installe seule une version qui a passé ces contrôles, fenêtre rangée. Qui volerait la clé de l'auteur atteindrait donc ton PC sans ton clic. Le réglage « Installer les nouvelles versions toute seule », dans Mises à jour, le coupe.
- L'installateur accepte la commande `--silencieux`. En silence, il ne donne jamais à Hygie l'ouverture en administrateur permanente, et refuse de revenir à une version plus ancienne.

Cette signature ne remplace pas celle que Windows attend. Au premier téléchargement, rien ne prouve l'auteur à part la page d'où vient le fichier.

## Limites à connaître

- L'installateur n'est pas signé par un certificat que Windows reconnaît : la fenêtre d'accord dit « Éditeur inconnu ».
- La page Sécurité n'est pas un antivirus non plus. Elle ne connaît que les failles publiées, pour les logiciels que la base du NIST nomme clairement ; dans le doute, Hygie préfère ne pas rapprocher deux noms plutôt qu'alerter à tort.
- « Points faibles » vérifie les droits sur les programmes, pas ce qu'ils contiennent : un fichier déjà remplacé le reste.
- La supervision n'est pas un antivirus : elle signale, elle ne bloque rien, et elle ne voit que pendant qu'Hygie tourne.
- Le verrou des Dossiers protégés est une autorisation de Windows : un administrateur la lève. [Étude du chiffrement](docs/etude-chiffrement.md).
- « Vraie taille » d'une clé : si elle ment, l'essai peut écraser ce qu'elle contient déjà. Hygie le dit avant de commencer, et refuse le disque de Windows.
- Une clé de récupération qui se trouve « à l'abri » l'était au jour où tu l'as rangée : Hygie ne peut pas savoir si tu as perdu la feuille ou le support.
- Le Broyeur ne garantit rien sur un SSD ; la vraie protection y est BitLocker.
