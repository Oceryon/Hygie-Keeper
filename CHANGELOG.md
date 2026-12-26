# Journal des versions

La plus récente en haut. Les versions 0.1 à 1.45 datent toutes de la même semaine : Hygie est jeune.

## 1.45.0 (26/12/2026)

Hygie installe seule ses nouvelles versions, quand sa fenêtre est rangée. Celle-ci s'installe encore d'un clic.

### Ajouté

- Fenêtre rangée, rien en cours, pas de jeu ni de film en plein écran : Hygie se remplace et reprend sa place près de l'horloge, puis te le dit. Le fichier passe les mêmes contrôles qu'avant : signature de l'auteur et empreinte.
- Il faut qu'elle s'ouvre en administrateur. Sinon Windows te demanderait ton accord : elle te prévient et attend ton clic, comme avant.
- Le réglage « Installer les nouvelles versions toute seule » le coupe, dans Mises à jour, onglet « Hygie Keeper ».
- Une installation ratée rouvre l'ancienne version, et ne se retente pas seule.

### Pour qui lit le code

- L'installateur connaît `--rouvrir`, avec `--silencieux`.
- `outils/essai-maj-seule.ps1` installe la même Hygie sous un vieux numéro et attend qu'elle prenne la version publiée.

## 1.44.1 (25/12/2026)

« Mot de passe refusé » n'alerte plus sans raison quand Chrome est installé dans ton profil.

### Corrigé

- « Mot de passe refusé sur ce PC » alertait encore quand le navigateur qui ouvrait un profil neuf n'était pas dans Program Files : Chrome s'installe parfois dans le profil de l'utilisateur. Hygie le reconnaît maintenant à la signature de son éditeur. Un programme qui n'en a que le nom alerte toujours.

## 1.44.0 (25/12/2026)

Hygie retient la sauvegarde quand trop de fichiers disparaissent d'un coup, prépare le jour où Windows ne démarrera plus, convertit et allège des photos, range les photos par date, déplace Documents ou Images sur un autre disque, et dit où le Wi-Fi faiblit dans la maison.

### Ajouté

- Sauvegarde : quand beaucoup de fichiers ont disparu, changé, ou reçu une seconde fin de nom depuis la dernière copie, Hygie garde les copies telles quelles et te demande si c'est voulu. Les nouveaux fichiers se copient quand même.
- Sauvegarde, onglet « Secours » : la réparation de Windows est-elle allumée, une clé USB démarre-t-elle ce PC, et une fiche d'une page à imprimer, faite pour ce PC, qui dit quoi faire dans l'ordre. Elle dit où est la clé de récupération, jamais ses chiffres.
- Une page, « Préparer un fichier » : une photo d'iPhone en JPEG, des photos plus légères, plusieurs scans dans un seul PDF. Rien ne part sur Internet, et l'original ne change pas.
- Espace disque, onglet « Photos par date » : des photos en vrac, rangées par année et par mois d'après la date que la photo porte. Tu vois tout avant ; un clic défait tout.
- Espace disque, onglet « Changer de disque » : Documents, Images, Vidéos, Musique ou Téléchargements sur un autre disque du PC. Chaque fichier est relu avant que Windows ne change d'adresse, et « Ramener » fait le chemin inverse.
- Supervision, onglet « Wi-Fi » : la force du signal, pièce par pièce, et ce qui aiderait : déplacer la box, poser un relais, changer de canal.

### Corrigé

- « Mot de passe refusé sur ce PC » alertait sans raison quand un navigateur ouvrait un profil neuf : il essaie un mot de passe vide pour savoir si le compte en a un. Hygie nomme maintenant le programme en cause, et n'alerte plus dans ce cas.
- Un dossier Téléchargements déplacé sur un autre disque est protégé, analysé et sauvegardé là où il est vraiment.

### Pour qui lit le code

- `GrandChangement` regarde le plan de copie avant de l'exécuter ; `PassageSauvegarde.Trancher` retient ce qui écraserait ou retirerait une copie.
- `CarnetDeRangement` porte le rangement et son retour en arrière, pour « Ranger » comme pour « Photos par date ».
- `Chemins.Proteges` se relit quand un dossier de Windows change de place.
- `essai-clics.ps1` attend l'état voulu au lieu d'une seconde fixe dans deux contrôles qui échouaient sur un PC occupé.

## 1.43.0 (25/12/2026)

Hygie dit pourquoi un fichier refuse de s'ouvrir ou de s'effacer, compare un vieux disque avant qu'on l'efface, retire d'une photo ou d'un document ce qu'il dit en trop, lit les scans pour y chercher un mot, et met les favoris des navigateurs dans la sauvegarde.

### Ajouté

- « Ça ne marche pas », onglet « Un fichier qui résiste » : quel programme tient le fichier, s'il a une fausse extension, un nom trop long ou que Windows réserve, s'il n'existe qu'en ligne, et avec quoi l'ouvrir. Hygie demande au programme de se fermer comme un clic sur sa croix, et ne le force jamais.
- Espace disque, onglet « Disque à vider » : un vieux disque ou une clé, comparé à ce PC et à ta sauvegarde par le contenu, pas par le nom. Ce qui n'existe que là se récupère d'un clic, relu après la copie. Le disque n'est jamais modifié.
- Vie privée, onglet « Avant d'envoyer » : lieu, appareil, auteur, entreprise, modifications suivies que gardent les photos, vidéos et documents. Un bouton en fait une copie sans eux ; l'original ne change pas.
- « Un fichier perdu » et « Papiers » cherchent aussi un mot écrit dans un document, un scan ou une capture d'écran. C'est Windows qui lit les images, sur ce PC.
- Sauvegarde, onglet « Favoris » : ceux de Chrome, Edge, Brave, Vivaldi, Opera et Firefox partent avec la sauvegarde, dans un fichier que tout navigateur sait reprendre. Ni mots de passe, ni historique.
- Une épingle, en haut à droite de chaque page, la garde en haut du menu.

### Changé

- Dans les longues rangées, un onglet que tu n'as jamais ouvert en un mois se range sous « Plus ». La recherche le trouve toujours, et Réglages, « Toujours montrer tous les onglets », les remet tous.

### Pour qui lit le code

- `CheminReel.Exact` ouvre les noms que Windows corrige en silence (« lettre. », « con.txt ») au lieu de toucher au fichier d'à côté.
- `AvantDEnvoyer` relit chaque copie avant de la donner : si une information y est encore, la copie est effacée et la page le dit.

## 1.42.0 (24/12/2026)

Hygie dit ce qui a changé juste avant qu'un souci commence, retrouve de la place sans rien jeter, repère les photos et documents qui ne s'ouvriront plus, et montre qui est branché sur le réseau de la maison.

### Ajouté

- « Ça ne marche pas », onglet « Depuis quand ? » : dis quand le souci a commencé et ce qu'il touche. Hygie met devant les pilotes, mises à jour et logiciels qui ont changé dans les quatre jours d'avant, même si elle ne tournait pas, avec le moyen d'essayer sans.
- Programmes, onglet « Démarrage », en administrateur : la durée des derniers allumages, et depuis quel jour le PC s'allume moins vite. Un bouton mène à ce qui a changé ce jour-là.
- Espace disque, onglet « Sans rien jeter », pour compresser un jeu ou un logiciel : Windows range ses fichiers plus serrés, ils s'ouvrent comme avant, et un bouton défait tout. Hygie estime le gain d'abord : certains jeux n'y gagnent presque rien.
- Au même endroit, mettre un gros dossier de côté sur un autre disque : copié, relu et comparé fichier par fichier avant de proposer l'original à la Corbeille. Hygie se souvient d'où il vient et le ramène.
- « Ça ne marche pas », onglet « Fichiers abîmés » : photos, vidéos et documents vides, coupés ou altérés. Si ta sauvegarde en a une version saine, un bouton la pose à côté.
- Supervision, onglet « Appareils » : ce qui est branché sur le réseau de la maison, ce qui y est nouveau, et un nom à donner à chacun. Seulement quand tu cliques ; rien ne sort de chez toi.

### Pour qui lit le code

- `Compression` passe par le fournisseur de fichiers de Windows, comme `compact /exe`. Un fichier réécrit redevient ordinaire.
- `FichiersAbimes` lit la structure des fichiers, sans les ouvrir avec un logiciel ni ajouter de bibliothèque.

## 1.41.0 (24/12/2026)

Hygie cherche un fichier perdu partout à la fois, prépare la prochaine version de Windows, aide un proche à distance sans prendre la main, garde les factures du PC, et parle espagnol.

### Ajouté

- « Ça ne marche pas », onglet « Un fichier perdu » : une seule recherche dans tes dossiers, la Corbeille, tes sauvegardes, les anciennes versions que Windows garde et ce que Word, Excel ou ton éditeur de texte ont mis de côté. Rendre un fichier le recopie et n'écrase rien.
- Mises à jour, onglet « Version de Windows » : jusqu'à quand la tienne est corrigée, ce qui ferait échouer la suivante et, après, ce qu'elle a changé, avec un bouton pour remettre tes réglages. Tant que revenir en arrière est possible, la date limite est écrite.
- Sauvegarde, onglet « Famille » : un proche dit d'un choix ce qui ne va pas, tu lui proposes jusqu'à six gestes, il les trouve en gros boutons. Personne ne prend la main sur le PC de l'autre. Un dossier partagé en ligne convient aussi.
- Sauvegarde, onglet « Papiers » : factures, garanties et licences, un dossier par appareil dans Documents. Hygie prévient quarante-cinq jours avant la fin d'une garantie.
- Nettoyage, onglet « Développement » : modules téléchargés et sorties de compilation des projets délaissés, à envoyer à la Corbeille ; ce qui n'existe que sur ce PC est écrit à côté. Les arbres de travail de git y sont aussi, et les disques de Linux et de Docker se resserrent.
- Sur un PC d'entreprise ou d'école, Hygie marque ce que l'organisation a réglé et ne propose plus de le changer.
- L'interface en espagnol, installateur compris. Personne dont c'est la langue ne l'a encore relue : [signale](https://github.com/Oceryon/Hygie-Keeper/issues) ce qui sonne faux.

### Changé

- « Retrouver un fichier », dans l'affichage simple, ouvre la nouvelle recherche au lieu de la seule sauvegarde.
- Quand la fenêtre d'Hygie a mis du temps à répondre, le suivi détaillé dit quelle étape en est la cause.

### Corrigé

- La demande d'aide traduite gardait quelques lignes en français quand elle était longue.

### Pour qui lit le code

- Une langue de plus, c'est un fichier dans `Langues` et ses nombres, dates et mots de liaison dans `Parler.cs`. Un essai vérifie que toutes connaissent les mêmes phrases.
- `EtatGit` n'interroge pas un dépôt dont la configuration nomme des commandes à lancer, et jamais en administrateur.
- `AideFamille` : les gestes sont écrits dans le code, le dossier partagé n'en porte que le nom.

## 1.40.0 (24/12/2026)

Hygie accompagne qui s'est fait avoir, retrouve les parties de jeux oubliées par la sauvegarde, essaie le matériel d'un PC d'occasion, et tient en quatre gros boutons pour qui n'en veut pas plus.

### Ajouté

- « Ça ne marche pas », onglet « Une arnaque » : quelqu'un a pris la main sur ton PC, tu as payé, donné un mot de passe, ouvert un fichier. Coche ce qui s'est passé, Hygie met les gestes dans l'ordre et montre ce qui est arrivé sur le PC depuis ce jour-là.
- « Ça ne marche pas », onglet « Essayer le matériel », pour un PC d'occasion : licence, batterie, disques, lien avec une entreprise ou une école, puis l'écran, le clavier, les haut-parleurs et le micro. Tout tient dans une fiche à garder.
- « Ça ne marche pas », onglet « Demander de l'aide » : ton problème, la fiche du PC, ses pannes et ce qui a changé, en un seul texte à relire. Les noms de personne, de PC et de réseau en sont retirés. Hygie ne l'envoie à personne.
- Affichage simple, dans les Réglages : quatre gros boutons à la place du menu, pour un parent, un enfant ou les jours pressés. « Tout afficher » ramène au reste.
- Programmes, onglet « Notifications » : les sites qui ont le droit d'afficher des messages en bas de l'écran. Beaucoup de fausses alertes de virus viennent de là.
- Sauvegarde, « Trouvé ailleurs, et pas copié » : parties de jeux, courriels, pense-bêtes et sauvegardes d'iPhone que des programmes rangent hors de tes dossiers. « Céder ce PC » le rappelle aussi.
- Programmes, « Ce qu'il occupe » : un programme et tout ce qu'il range ailleurs, dossier par dossier. Pour Claude, le détail va jusqu'à sa machine virtuelle, aux conversations et aux arbres de travail de Claude Code.
- Le [guide en anglais](docs/guide.en.md).

### Corrigé

- Claude, et les autres applications que leur éditeur distribue en paquet Windows, manquaient à la liste des programmes. Celles du Store gardent leur onglet, et la recherche y renvoie.
- « À reconnaître » pouvait prendre une demi-minute, à chaque visite, sur un PC tenu par un antivirus d'entreprise. Les signatures se lisent à plusieurs et se retiennent une demi-heure.
- Le certificat de développement que posent .NET ou Visual Studio n'est plus signalé : il ne vaut que pour le PC où il est.
- Une mise à jour ratée disait où est son journal au lieu de dire pourquoi elle a échoué.
- Dans les mises à jour de Windows, les applications du Store portaient leur numéro de produit à la place d'un nom lisible.
- Anciens pilotes : sur les versions de Windows qui ne savent pas les lister, Hygie le dit et indique l'outil qui le fait, au lieu d'un code d'erreur.
- À l'ouverture, la liste des mises à jour pouvait se lire deux fois en même temps.
- En anglais, la fiche du PC copiée gardait ses titres de lignes en français.

### Pour qui lit le code

- `LecturePartagee` : une lecture longue demandée par deux pages ne se fait qu'une fois.
- `Arnaque.Gestes` et `ExamenMateriel.Juger` sont des fonctions pures, `DossierAide.Nettoyer` aussi : l'ordre des gestes, le jugement et ce qui se retire s'essaient sans rien demander à Windows.
- `outils/essai-clics.ps1` ouvre pour de vrai l'essai de l'écran et celui du clavier.

## 1.39.0 (24/12/2026)

Hygie aide quand quelque chose ne marche pas, copie les photos du téléphone, éprouve une clé USB, et pense à la clé de secours du disque avant que Windows la réclame.

### Ajouté

- « Ça ne marche pas », juste sous l'Accueil : pas de son, micro muet, caméra noire, Internet, Bluetooth, imprimante, clé USB. Hygie regarde dans l'ordre ce qui peut l'empêcher, nomme la première cause et propose le geste. Regarder ne change rien.
- Sauvegarde, onglet « Clé du disque » : Windows chiffre souvent le disque d'un PC récent, et peut réclamer un jour une clé de 48 chiffres. Hygie dit si la tienne est à l'abri, l'écrit sur un autre support et reconnaît une copie que tu as déjà. Elle ne l'affiche pas et ne la garde pas.
- Sauvegarde, onglet « Téléphone » : les nouvelles photos d'un téléphone ou d'une carte, copiées et rangées par mois. Rien n'est retiré de l'appareil, et une photo jetée sur le PC ne revient pas.
- Sauvegarde, onglet « En ligne » : les fichiers dont OneDrive et ses semblables ne laissent que le nom sur le PC, et que la sauvegarde ne peut donc pas prendre. Coche ceux qui comptent, ils reviennent.
- Optimisation, onglet « Disques et clés » : la vitesse d'une clé ou d'un disque, sa vraie taille (certaines clés vendues à bas prix mentent), et les fichiers qui ne se lisent plus.
- Vie privée, onglet « Céder ce PC » : quoi mettre à l'abri, quelles licences libérer, puis comment effacer pour de bon, dans l'ordre. Hygie n'efface rien elle-même.
- « Tout vérifier » signale un disque chiffré dont rien ne dit que la clé est à l'abri.

### Corrigé

- En anglais, une cinquantaine de confirmations (supprimer, désinstaller, réparer…) s'affichaient encore en français. Le contrôle des traductions ne les voyait pas ; il les voit.
- Ouvrir un site ou un dossier depuis Hygie pouvait figer la fenêtre deux secondes.

### Pour qui lit le code

- `Depannage/` sépare ce que Windows dit (`Constats`), ce qu'Hygie en conclut (`Jugement`, une fonction pure, essayée sans panne) et le geste.
- `Hygie.exe --captures` compte une page et cinq onglets de plus ; `outils/page/dessiner.py` suit leurs nouveaux numéros.

## 1.38.0 (24/12/2026)

Hygie parle anglais, raconte le mois du PC, montre ce qu'une installation a ajouté, range Téléchargements et garde un œil sur les PC de la famille.

### Ajouté

- L'interface en anglais, installateur compris. Hygie prend la langue de Windows ; Réglages, « Langue » en choisit une. Les journaux et ce que Windows écrit lui-même restent en français.
- Supervision, onglet « Mois » : la place, les logiciels, les pannes et les sauvegardes du mois sur une page, avec la seule chose à faire s'il y en a une.
- Programmes, onglet « Avant / après » : note l'état du PC, installe, puis compare. Ce qui se lance maintenant tout seul passe en tête, et se coupe d'un clic. Avant une mise à jour de logiciels, Hygie note l'état toute seule.
- Sauvegarde, onglet « Famille » : chaque PC de la maison dépose un résumé dans un dossier partagé. On y voit lequel n'est plus sauvegardé ou manque de place. Rien ne passe par Internet.
- Espace disque, onglet « Ranger » : Téléchargements et le Bureau triés par genre dans un seul dossier, avec aperçu. Rien n'est supprimé, et le dernier rangement se défait.
- Supervision, onglet « Connexion » : où a eu lieu chaque coupure, la box, le Wi-Fi, le câble ou la ligne. Un filtre ne garde que celles à montrer à ton opérateur.

### Changé

- La carte du disque et les courbes suivent la langue ; les colonnes de dates sont un peu plus larges.
- L'export de la liste des programmes a ses titres dans la langue d'Hygie.

### Sécurité

- Ce qui se lit dans le dossier partagé de la famille, ou dans le carnet du rangement, a pu être écrit par n'importe quel programme : Hygie n'en suit aucune consigne, et ne déplace rien hors des dossiers qu'elle range. Voir SECURITY.md.

### Pour qui lit le code

- Hygie écrit toujours en français et traduit au moment d'afficher : `Langue`, `Traducteur`, `Langues/en.json`, `{app:Lu …}`, `app:Choix.Par`. L'explication est dans docs/architecture.md.
- `outils/textes.ps1` lit le code avec le compilateur C# et dit chaque phrase que l'anglais ne connaît pas.
- `outils/page/dessiner.py` refait toutes les images de la documentation, dans les deux langues.

## 1.37.0 (24/12/2026)

Tout le code relu avec l'œil d'un programme malveillant sans droits, qui voudrait se servir d'Hygie administrateur. Rien ne dit que l'un de ces défauts ait servi.

### Sécurité

- Installation : Windows te demande désormais d'autoriser le petit lanceur d'Hygie, qui vérifie l'installateur avant de le démarrer depuis Program Files. Un fichier déposé d'avance dans Téléchargements ne peut plus être chargé avec lui.
- Nettoyage et mises à jour planifiés : en recevant les droits d'administrateur, la tâche est réécrite à neuf. Avant, une tâche modifiée par un autre programme gardait ses arguments. Si tu as changé son horaire à la main dans le Planificateur, elle garde ses droits ordinaires ; règle-la depuis Hygie pour les lui donner.
- Dossiers protégés : verrouiller, masquer ou chiffrer un dossier échangé contre un lien est refusé. Un fichier de protection trafiqué est dit abîmé, au lieu d'arrêter la page.
- Rapport de batterie : écrit dans un dossier réservé aux administrateurs, et non plus dans le dossier temporaire sous un nom connu d'avance.
- Les dossiers de travail et les anciennes versions de la sauvegarde s'effacent sans suivre un lien qu'on y aurait glissé.
- Restauration : une clé de registre cachée par un retour à la ligne inhabituel ou un caractère nul est montrée, et demande l'administrateur.
- Davantage de variables d'environnement sont retirées de ce que lance Hygie administrateur (Java, Python, Node, Perl, Ruby, Qt, OpenSSL), et les dossiers de Windows y reprennent leur vraie valeur.
- winget n'est lancé en administrateur que s'il est installé par Windows, pas enregistré en mode développeur.
- Les réponses venues d'Internet ont une taille maximale. Le test de débit n'envoie plus la version d'Hygie.
- Un carnet du PC ou des réglages auxquels il manque un morceau se lisent quand même.
- Les fichiers publiés ne contiennent plus le chemin du PC qui les a compilés.

### Changé

- Le nettoyage planifié ne pèse plus les dossiers du disque quand un relevé du jour existe déjà : jusqu'à dix minutes de travail en moins.

### Pour qui lit le code

- Actions de GitHub figées par leur empreinte, paquets par `packages.lock.json`, CodeQL et Dependabot : voir « Fabrication » dans SECURITY.md.
- `NettoyagePlanifie.Enregistrer` ne prend plus d'arguments ni de description : chaque passage a les siens.

## 1.36.0 (24/12/2026)

La sauvegarde sait remonter un PC entier, Hygie dit pourquoi c'est lent et qui se sert de ta caméra, et le menu passe de dix-huit pages à douze.

### Ajouté

- Sauvegarde, onglet « PC neuf » : la sauvegarde tient un carnet du PC (logiciels, réglages de Windows, réglages d'Hygie). Sur un PC neuf ou réinstallé, Hygie le relit, réinstalle les logiciels que tu coches et rend les fichiers. Un fichier déjà là n'est jamais remplacé, et recommencer reprend où l'on s'était arrêté.
- Sauvegarde, onglet « Essayer » : une fois par an, Hygie propose de rendre cinq fichiers pris au hasard, à ouvrir toi-même.
- Sauvegarde : un second endroit, et les dossiers partagés du réseau. La page dit si le disque est chiffré par BitLocker, et comment le faire.
- Supervision, onglet « En direct » : « Pourquoi c'est lent, là ? » observe le PC trente secondes et nomme ce qui le ralentit : un programme, un disque, la mémoire, un pilote, la chaleur. Rien n'est fermé.
- Vie privée, onglet « Qui regarde, qui écoute » : quels programmes se servent de la caméra, du micro et de ta position, en ce moment et avant ; et les extensions de navigateur qui lisent toutes tes pages.
- Taille de l'affichage : Hygie suit la taille du texte de Windows, ou celle que tu choisis dans les Réglages. Ctrl + Plus, Ctrl + Moins, Ctrl + 0.

### Changé

- Douze pages au lieu de dix-huit, les mêmes fonctions. Suggestions rejoint l'Accueil ; Registre, le Nettoyage ; Démarrage, les Programmes ; Internet, la Supervision ; Confidentialité, Broyeur et Dossiers protégés forment « Vie privée ». Les anciens noms se trouvent toujours avec Ctrl + K.
- Dans une fenêtre étroite, le menu se réduit à ses icônes.

### Corrigé

- Lecteur d'écran et clavier : des listes, des tableaux et des boutons se lisaient par leur nom de code ou pas du tout, et la touche Tab s'arrêtait sur des cadres vides. Chaque page a été parcourue des deux façons.

### Sécurité

- Le dépôt a changé d'adresse : https://github.com/Oceryon/Hygie-Keeper. Hygie cherche désormais ses versions par le numéro du dépôt, qu'aucun changement de nom ne touche. Comme avant, elle refuse tout ce qui n'est pas signé par son auteur.

### Pour qui lit le code

- Les textes des pages passent par `{app:T '…'}` : ils sont prêts à être traduits. Les phrases construites dans le code restent à faire (`outils/textes.ps1` les compte).
- `--acces` parcourt chaque page comme un lecteur d'écran et comme la touche Tab, et dit ce qui manque.

## 1.35.0 (23/12/2026)

La sauvegarde sait rendre ce qu'elle a copié, les mises à jour peuvent se passer de toi, et la supervision rapproche une panne de ce qui l'a précédée.

### Ajouté

- Sauvegarde, onglet « Retrouver » : cherche un fichier par son nom, y compris s'il a disparu du PC, montre ses versions précédentes et rend celle que tu choisis. Rien n'est écrasé : une ancienne version revient à côté de l'actuelle, avec sa date dans son nom.
- Sauvegarde : une fois par mois, Hygie relit une part des copies et les compare aux originaux. Un disque qui rend autre chose que ce qu'on lui a confié se dit, avec le nom des fichiers. Le contrôle se lance aussi d'un bouton.
- Sauvegarde choisie mais jamais faite : elle se rappelle comme une sauvegarde en retard.
- Mises à jour planifiées : « Tout suivre » met à jour tous les logiciels sauf ceux que tu écartes, chaque jour si tu veux. « Attendre que le PC soit libre » patiente jusqu'à dix minutes sans clavier, souris ni plein écran, quatre heures au plus. « Épargner les logiciels ouverts » remet les leurs au passage suivant. Ces trois réglages sont coupés tant que tu ne les demandes pas, et le microprogramme de la carte mère n'est jamais suivi d'office.
- Mises à jour planifiées : « Retirer les absents » enlève de la liste les logiciels suivis qui ne sont plus installés.
- Supervision, onglet Plantages : les services et pilotes qui échouent à presque chaque démarrage, avec leur éditeur et ce que cela change ; et, pour un logiciel qui se met à planter, ce qui a été installé ou mis à jour juste avant.
- Contraste élevé de Windows : Hygie en prend les couleurs.
- Installateur : `--silencieux` installe sans fenêtre, `--journal <fichier>` écrit ce qui s'est passé. C'est ce que demande winget, où Hygie n'est pas encore proposée.

### Changé

- Mises à jour planifiées : une version que son installateur refuse n'est plus redemandée chaque jour, seulement chaque semaine.
- Suivi : la mémoire notée est celle d'Hygie seule. L'ancienne mesure comptait aussi les bibliothèques que Windows partage entre tous les programmes, et montrait le triple.

### Corrigé

- Ouvrir une page web ou un dossier depuis Hygie en administrateur pouvait figer la fenêtre une à deux secondes.
- Nettoyage planifié : le bilan s'annonce dès la fin du nettoyage, sans attendre que les dossiers du disque soient pesés. Cette pesée s'arrête au bout de dix minutes.
- Broyeur : un fichier placé sur un autre disque que celui d'Hygie était bien écrasé, mais restait en place et comptait pour un échec. Il est maintenant détruit jusqu'au bout. Défaut trouvé par le premier essai sur une machine de GitHub.

### Sécurité

- Sauvegarde en administrateur : un dossier du disque de sauvegarde remplacé par un lien pendant la copie ne peut plus la détourner vers un autre endroit du PC.

### Pour qui lit le code

- Chaque demande de fusion est compilée et essayée par GitHub, puis Hygie est installée et utilisée pour de vrai sur un Windows jeté ensuite : nettoyage, sauvegarde sur un second disque, restauration, changement de version, désinstallation (`outils/essai-jetable.ps1`).

## 1.34.3 (23/12/2026)

### Sécurité

- Installateur ouvert en administrateur : il retire les variables d'environnement qui feraient charger un fichier étranger à Hygie, avant de l'appeler. Jusqu'ici, seule l'ouverture normale d'Hygie était protégée.

## 1.34.2 (23/12/2026)

Hygie déménage : son code, ses versions et ses tickets sont maintenant sur GitHub.

### Changé

- Mises à jour, onglet Hygie Keeper : les nouvelles versions se cherchent sur GitHub. Rien à régler, et la signature reste la même : une version que l'auteur n'a pas signée est refusée, d'où qu'elle vienne.

## 1.34.1 (23/12/2026)

Une tâche planifiée abîmée ne vide plus la page Démarrage, ce que Windows refuse de lire se dit, et la réparation de Windows va jusqu'au bout.

### Changé

- Ouverture : Programmes et Démarrage ne se lisent plus qu'à leur première visite. Hygie demande près de trois fois moins de travail au processeur en s'ouvrant, ce qui se sent surtout quand le PC est déjà chargé.
- Supervision : après son premier passage, un veilleur de journal reprend là où il s'était arrêté, au lieu de faire relire le journal entier à Windows toutes les minutes. Quelques millièmes de seconde au lieu d'une, et jusqu'à dix sur un PC chargé.
- Fermer Hygie, ou la relancer en administrateur, pendant qu'elle travaille pose maintenant la question.
- Programmes : « Désinstaller les 3 » ne compte que ce qui peut l'être, et la question nomme les programmes cochés dont le désinstallateur a disparu.
- Supervision, température des disques : l'alerte dit depuis quand, la température habituelle, la limite que le disque annonce lui-même et quoi faire. Elle devient grave à l'approche de cette limite. Le retour au calme et le maximum d'un jour trop chaud s'écrivent aussi. Les disques qui donnent leur température d'eux-mêmes, dont la plupart des SSD NVMe, n'ont plus besoin des droits d'administrateur.
- À reconnaître : une autorité de confiance ajoutée dit quel programme l'a posée, quand il en garde une copie ou s'est installé dans la même heure.

### Corrigé

- Mises à jour, « Réparer les fichiers de Windows » : Hygie abandonnait au bout d'une heure, alors que Windows continuait. Elle attend maintenant la fin, dit depuis quand l'étape dure, ne lance pas une seconde réparation par-dessus la première, et vérifie les fichiers même si DISM a échoué. Quand des fichiers de Windows sont perdus, elle le dit et mène à la réinstallation sur place, qui garde fichiers et logiciels. « Nettoyer les composants » n'abandonne plus non plus.
- Windows Update : les mises à jour cumulatives successives comptaient chacune pour un échec, à jamais. Seule la plus récente compte, et plus du tout si le PC la contient déjà. Plusieurs codes d'erreur de plus sont expliqués, et des composants abîmés mènent à la réparation.
- Windows Update : en français, les signatures quotidiennes de l'antivirus n'étaient pas reconnues et encombraient l'historique.
- Sécurité : juste après l'allumage, Microsoft Defender était interrogé alors qu'un autre antivirus prenait sa place, d'où un « Antivirus inviolable » à revoir et une erreur.
- Programmes : une application web installée par Edge ou Chrome dans un profil effacé depuis se présentait comme un programme, que rien ne pouvait désinstaller. C'est maintenant un reste, à effacer par « Chercher les restes ». Quand une autre entrée de même nom demeure après un retrait, la page le dit.
- Démarrage : « Erreur inattendue : Le fichier spécifié est introuvable » et une page vide, dès qu'une seule tâche planifiée était abîmée. Les autres se lisent, et la page nomme celle qui manque. La même tâche faisait échouer « Tout vérifier » (Démarrage), le veilleur des tâches planifiées, l'examen des programmes dans Suggestions, « À reconnaître » et la recherche des restes après une désinstallation.
- Sécurité, Réseau, Internet, Pilotes, Imprimantes, Applications du Store : une seule lecture refusée par Windows effaçait la page ou montrait une erreur. Chaque partie se lit maintenant seule, et « rien à signaler » ne s'affiche plus pour ce qui n'a pas été lu.
- Suggestions : peser les dossiers en gardait des milliers ouverts à la fois.
- Mises à jour : un logiciel dont le désinstallateur a disparu le dit en français, au lieu de « Application not found ». Une liste courte ne prend plus la phrase du bilan pour un logiciel. « Tout régler » ne dit plus « à jour » quand winget n'a pas répondu.
- Démarrage : un programme rangé dans le profil d'un autre compte n'est plus donné pour disparu.
- Supervision : après une veille, une réponse manquée de Windows ne fait plus passer la nuit pour une coupure. Deux disques du même modèle ou deux copies d'un logiciel ne se cachent plus l'un l'autre.
- Imprimantes : « Débloquer » relance toujours le service d'impression, même après un échec, et compte des documents, pas des fichiers.
- Optimisation : une fiche du PC ne répète plus la même ligne d'affichage pour chaque carte graphique.
- Mises à jour Windows : un téléchargement dont le serveur ne répond plus s'arrête au bout d'une minute.

### Sécurité

- Sauvegarde : un fichier OneDrive libéré du PC, ou un sous-dossier devenu illisible, passait pour effacé ; sa copie partait dans « Anciennes versions », puis disparaissait. Elle reste maintenant en place, et le bilan dit ce que la copie ne contient pas. Une copie arrêtée en route est signalée et reprise.
- Dossiers protégés : la copie de la clé de chiffrement ne peut plus être rangée dans le dossier qu'elle ouvre, et n'est jamais chiffrée avec lui.
- Sauvegarde du registre : une valeur écrite dans une autre casse (« PATH » pour « Path ») partait sans copie.

## 1.34.0 (20/12/2026)

Une sauvegarde de tes fichiers, sur le disque de ton choix, et une page Internet.

### Ajouté

- Nouvelle page Sauvegarde (menu Le PC) : tes dossiers personnels copiés sur un autre disque, interne ou externe, puis tenus à jour toutes les heures, chaque jour ou chaque semaine. Bureau, Documents, Images, Vidéos, Musique et Téléchargements sont proposés ; chaque dossier se retire, d'autres s'ajoutent.
- La copie va dans un seul sens et n'efface jamais rien sur le PC. Sur le disque, la version d'avant d'un fichier modifié, et le fichier effacé du PC, partent dans « Anciennes versions », rangés par date, pendant une semaine, un mois, trois mois ou un an. Une synchronisation dans les deux sens recopierait sur la sauvegarde un fichier effacé par erreur, ou chiffré par un rançongiciel.
- Un disque externe est reconnu à son identifiant de volume, pas à sa lettre : branché, il est pris en charge dans l'heure, sans rien demander. Une tâche planifiée passe toutes les heures, sans droits d'administrateur, et ne copie que quand c'est l'heure et que le disque est là.
- Les copies sont des fichiers ordinaires, lisibles sur n'importe quel PC, dans `Hygie-Sauvegarde\<nom du PC>` ; un « Lisez-moi » à côté dit comment récupérer un fichier.
- Nouvelle page Internet (menu Le PC). Un test de débit, lancé seulement sur un clic : descente, montée, latence et sa variation, et la latence quand la ligne est pleine, ce que ressent un appel vidéo pendant un téléchargement. Il échange des données sans signification avec speed.cloudflare.com, en plusieurs flux, la première seconde écartée ; Hygie s'y présente sous son nom. Les tests passés restent, pour comparer une heure ou un jour à l'habitude, et chaque résultat est expliqué quand il y a quelque chose à en dire (plus lent que d'habitude, latence qui s'envole ligne pleine, carte réseau reliée à 100 Mbit/s, Wi-Fi).
- Internet : « Qui s'en est servi », programme par programme, sur 24 heures, 7 ou 30 jours, d'après le compte que Windows tient lui-même ; seulement des totaux. Pour les gros consommateurs connus (Steam et les lanceurs de jeux, OneDrive et semblables, Windows Update), où se trouve leur limite de débit.
- Internet : comment Windows partage ses mises à jour (Optimisation de la distribution), ce qu'il a envoyé ce mois-ci, et, s'il en envoie à des PC inconnus sur Internet, un bouton pour garder ce partage à la maison. Le plafond de débit des mises à jour s'ouvre dans les Paramètres.
- Internet : avec une antenne Starlink, la part du ciel qu'elle voit masquée, sa latence et ses pertes.
- Suggestions : plus d'un gigaoctet de mises à jour envoyé à des inconnus ce mois-ci ; une antenne Starlink qui voit plus de 5 % du ciel masqué.
- Accueil : « Tout vérifier » dit depuis quand date la dernière sauvegarde, et alerte au-delà de quatorze jours. La tâche ne notifie qu'un problème, la toute première copie, ou un disque pas branché depuis plus d'une semaine (une fois tous les trois jours au plus).

### Changé

- Suggestions : « Pas de sauvegarde automatique reconnue » mène maintenant à la page Sauvegarde, et se tait dès qu'une sauvegarde y est choisie.

### Sécurité

- Un dossier vide ou introuvable (disque débranché, dossier renommé) n'efface jamais sa copie : il est laissé de côté, et le bilan le dit. Une copie coupée net (disque arraché) porte un nom provisoire et n'est jamais prise pour la bonne. Le disque de sauvegarde ne peut pas être dans un dossier sauvegardé. Les fichiers gardés en ligne (OneDrive) ne sont pas lus, ce qui les téléchargerait. Deux copies ne tournent jamais en même temps.

## 1.33.0 (20/12/2026)

Le ménage courant en un clic, et des doublons qui ne peuvent plus viser Windows.

### Ajouté

- Accueil : « Tout régler… » enchaîne le nettoyage, le registre et les mises à jour des logiciels. Hygie montre d'abord ce que chacun ferait, chiffré ; rien ne commence avant « Régler », et chaque ligne se décoche. Mêmes limites que le nettoyage planifié : catégories d'origine, logiciels ouverts laissés de côté.

### Changé

- Espace disque, onglet Doublons : le premier de chaque groupe est maintenant celui à garder (hors de Téléchargements, rangé dans Images, Documents, Vidéos, Musique ou le Bureau plutôt qu'ailleurs, pas nommé « copie », le plus ancien). « Cocher tout sauf le premier » gardait le premier par ordre alphabétique.
- Accueil : « Créer un point de restauration » travaille dans Hygie quand elle est administrateur, et dit si Windows l'a vraiment créé.
- Mises à jour, onglet Windows Update : « Réparer les fichiers de Windows » aussi, avec son avancement et la conclusion de Windows. Sans ces droits, l'outil garde sa fenêtre.
- Supervision : « Mot de passe refusé pour - » dit maintenant si c'était le code PIN ou le mot de passe, et d'où : au clavier, par le réseau ou par le Bureau à distance. Le même fait répété ne prend plus qu'une ligne dans la notification et sur l'Accueil.

### Corrigé

- Espace disque : la recherche de doublons et celle de photos proches regardaient aussi Windows, les programmes et leurs données. Ils gardent exprès plusieurs exemplaires d'un même fichier, chacun à sa place : en retirer un pouvait casser un logiciel. Ces dossiers ne sont plus regardés, jeux installés sur un autre lecteur compris. La recherche sur tout un disque en devient aussi plus courte.

## 1.32.1 (20/12/2026)

### Ajouté

- Sécurité et Mises à jour : le nombre affiché dans le menu se retrouve sur l'onglet concerné, et le survol du menu le dit (« Réseau : 1 »). Jusqu'ici, il fallait ouvrir chaque onglet pour trouver de quoi il parlait.

### Changé

- Accueil : « Nettoyer les composants (DISM) » travaille dans Hygie quand elle est administrateur, avec son avancement et la place gagnée, au lieu d'ouvrir une fenêtre noire. Sans ces droits, la fenêtre se ferme maintenant sur une touche ; elle restait ouverte, avec les droits d'administrateur.

### Corrigé

- Accueil : « Tout vérifier » s'arrêtait sur une erreur inattendue en cherchant la nouvelle version d'Hygie. La vérification n'était pas gardée, et le tour quotidien ne pouvait pas commencer. Défaut apparu avec la 1.32.0.
- Mises à jour, onglet Pilotes : un pilote installé depuis le catalogue restait affiché dans son ancienne version, et « Installer » revenait après une nouvelle recherche. Un second clic répondait alors que Windows avait gardé l'ancien, ce qui était faux. Hygie relit maintenant ce que Windows utilise vraiment, après chaque installation et avant chaque recherche.
- Mises à jour, onglet Logiciels : quand winget hésite entre plusieurs fiches pour un même programme, Hygie tranche d'après le processeur du PC, puis d'après ce qui est installé (version normale, bêta ou de développement). Jusqu'ici, elle prenait la fiche au nom le plus court : elle passait à côté de certains programmes et pouvait prendre une version d'essai pour la version normale.

## 1.32.0 (20/12/2026)

L'Accueil se tient à jour tout seul ; les Suggestions se défont, et disent ce qu'elles rapportent.

### Ajouté

- Accueil : une fois « Tout vérifier » lancé, Hygie refait le tour chaque jour en silence, suggestions comprises. L'état affiché est celui du jour, sans avoir à y penser. Rien n'est modifié.
- Accueil : les suggestions et les événements se cliquent. Une suggestion s'ouvre dépliée sur sa page.
- Accueil et Suggestions : la place à gagner en tout. Les dossiers qui ont grossi n'y comptent pas, ils ne sont pas forcément à jeter.
- Accueil et Suggestions : les logiciels dont la nouvelle version corrige une faille connue sont nommés et passent devant, si la base de la page Sécurité a été prise.
- Suggestions : « Annuler » défait la dernière réponse. Jusqu'ici, il fallait tout reproposer.
- Suggestions : les anciens pilotes gardés par Windows, quand ils pèsent plus d'un gigaoctet (droits d'administrateur nécessaires).

### Changé

- Accueil : chaque bouton dit ce qu'il fait (« Nettoyer », « Choisir », « Corriger ») au lieu de « Voir ». Le bloc Suggestions ne répète plus les mises à jour déjà annoncées en haut.

### Corrigé

- Une suggestion réglée (PC redémarré, nettoyage planifié, fichier jeté) restait comptée sur l'Accueil jusqu'à l'examen suivant.

## 1.31.2 (20/12/2026)

### Ajouté

- Les mises à jour qui attendent se voient sans ouvrir leur page : sur l'Accueil, en tête des Suggestions, et par un nombre à côté de Mises à jour dans le menu. Cela vaut pour Hygie elle-même et pour les logiciels que winget connaît, qu'elle cherche maintenant quatre fois par jour. Rien ne s'installe sans toi, et la recherche se coupe dans Mises à jour, onglet Logiciels.
- Une mise à jour faite disparaît aussitôt de l'Accueil et des Suggestions. « Ne plus proposer » une version d'Hygie ne fait taire que celle-là.

### Corrigé

- Une nouvelle version d'Hygie trouvée la veille n'était plus annoncée nulle part après une réouverture, jusqu'à la recherche du lendemain. Hygie cherche maintenant à chaque ouverture.
- Mises à jour, onglet Logiciels : une mise à jour de Discord ou de Brave n'était jamais annoncée. Le catalogue de winget a deux fiches pour chacun (la version normale, et celle pour processeur ARM ou d'essai) ; ne sachant laquelle choisir, winget se tait. Hygie repère ces cas et l'interroge un par un. Discord pose lui-même ses versions quand on le rouvre : Hygie l'annonce et le dit, sans l'installer.
- Mises à jour, onglet Logiciels : la liste de winget ne se lisait qu'une fois par lancement. Hygie restant allumée des jours, elle finissait par ne plus rien dire de vrai. Elle se relit maintenant quand tu reviens sur la page après une demi-heure, et toute seule si la page reste à l'écran. L'heure de lecture est écrite au-dessus ; ce que tu avais coché le reste. Si winget ne répond pas, la liste précédente reste affichée, et c'est dit.
- Même défaut, même remède pour les programmes installés, les applications du Store, les extensions, le clic droit, le démarrage, Windows Update, les anciens pilotes, les plantages, le réseau, les imprimantes et les réveils. Les pilotes proposés par Windows Update, longs à chercher, se relisent après six heures.

## 1.31.1 (19/12/2026)

### Corrigé

- Mises à jour, onglet Logiciels : Hygie proposait de mettre à jour Microsoft Edge, puis de le réinstaller, et les deux échouaient toujours. winget ne sait pas mettre à jour l'Edge livré avec Windows, et Windows refuse qu'on le désinstalle. Edge se met à jour tout seul, quand Microsoft propose la version à ton PC : la ligne le dit maintenant, ne se coche plus, et ne compte plus ni dans « Tout vérifier », ni dans les mises à jour de la semaine. Même chose pour WebView2, le composant d'Edge dont d'autres programmes se servent.

## 1.31.0 (19/12/2026)

« Tout vérifier » regarde aussi Hygie et Windows Update ; deux nouveaux onglets, clic droit et veille.

### Ajouté

- Accueil : « Tout vérifier » cherche la nouvelle version d'Hygie (sauf si la recherche est coupée dans les Réglages), comme la recherche quotidienne, et allume le menu quand il y en a une. Il signale aussi une mise à jour de Windows qui échoue, ou un redémarrage que Windows attend pour finir d'installer.
- Programmes, onglet Clic droit : les entrées que les programmes ajoutent au menu du clic droit de l'Explorateur, et celles dont le fichier a disparu, qui ralentissent l'ouverture du menu. « Masquer » les retire de ton menu sans rien désinstaller ni demander de droits, « Remettre » les rétablit. Celles de Windows ne sont pas montrées.
- Optimisation, onglet Veille : les appareils qui peuvent sortir le PC de veille (souris, clavier, carte réseau), et les réveils notés par Windows depuis un mois, ceux de la nuit mis en avant avec leur cause probable. « Ne plus réveiller » retire ce droit à un appareil (droits d'administrateur nécessaires), « Rendre le réveil » le lui redonne.
- Optimisation, Diagnostic : un écran réglé sous sa fréquence (60 Hz pour un écran qui monte à 144 Hz) ou sous sa définition, et un câble réseau qui ne passe qu'à 100 Mb/s, souvent un câble ou une prise abîmés.

## 1.30.0 (18/12/2026)

Les volets de la 1.29, en plus utiles.

### Ajouté

- Sécurité, onglet Réseau : « À la demande » pour un réseau Wi-Fi. Le PC ne s'y connecte plus tout seul, mais le réseau reste mémorisé, mot de passe compris : moins radical qu'« Oublier ». Un réseau ouvert passé à la demande n'est plus une alerte.
- Les réseaux Wi-Fi en alerte comptent dans le nombre de la page Sécurité, dans le menu.
- Supervision, onglet Plantages : un bouton suit chaque conseil. « Voir les pilotes » quand un pilote est en cause, « Tester la mémoire » (l'outil de Windows) pour un écran bleu qui la désigne, « Réparer Windows », « Santé des disques », ou « Son dossier » pour un programme.
- Sécurité, onglet Protections : les points de restauration. Coupés, ni Windows ni Hygie ne peuvent revenir en arrière après une mise à jour ou un pilote qui tourne mal ; « Protection du système » ouvre le réglage de Windows.

### Corrigé

- Les avis longs (Wi-Fi, files d'impression, erreurs de Windows Update) étaient coupés en hauteur : la ligne s'agrandit maintenant pour les montrer en entier.
- Sans droits d'administrateur, l'onglet Réseau dit pourquoi les dates de dernière connexion Wi-Fi manquent.

## 1.29.0 (18/12/2026)

Quatre nouveaux onglets et une carte : Windows Update, plantages, réseau, imprimantes, batterie.

### Ajouté

- Mises à jour, onglet Windows Update : les mises à jour de Windows qui échouent encore (une réussite plus tard efface les échecs d'avant), avec ce que veut dire leur code d'erreur et quoi essayer ; l'historique, sans les dizaines de mises à jour quotidiennes de l'antivirus ; un redémarrage en attente ; « Chercher ce qui attend », sur demande, parce que Windows Update peut mettre une minute à répondre. « Réparer les fichiers de Windows » lance DISM puis le vérificateur de fichiers système, le remède quand une mise à jour échoue sans cesse.
- Supervision, onglet Plantages : trente jours de plantages, regroupés par programme, le plus fréquent en tête ; les programmes qui se figent, les coupures brutales et les écrans bleus de Windows. Le fichier où un programme s'arrête dit souvent d'où vient le problème (un pilote graphique, le moteur .NET, un pilote), et le code d'un écran bleu désigne le plus souvent la mémoire, un pilote, le disque ou la carte graphique. Pour un programme .NET, l'erreur qui l'a fait tomber. « Moniteur de fiabilité » ouvre l'outil de Windows.
- Sécurité, onglet Réseau : les dossiers et imprimantes que ce PC partage, avec « Ne plus partager » (les fichiers ne changent pas) ; les partages administratifs de Windows, comptés à part ; l'Assistance à distance, à fermer d'un clic si tu ne t'en sers pas. Les réseaux Wi-Fi mémorisés : leur sécurité, leur dernière connexion, et un avis sur ceux qui posent problème (ouvert et rejoint tout seul, WEP, ancien chiffrement, inutilisé depuis plus d'un an). « Oublier » efface le réseau et son mot de passe ; Hygie ne lit jamais ces mots de passe.
- Optimisation, onglet Imprimantes : les files d'attente, une file bloquée signalée, et « Débloquer l'impression », qui arrête le service d'impression, vide les files et le relance. Une imprimante qui n'existe plus se retire d'un clic.
- Optimisation, Diagnostic, sur un portable : l'usure de la batterie (sa capacité actuelle contre celle d'origine, les cycles de charge) et le rapport complet de Windows. Un PC fixe ne voit rien.

### Corrigé

- Outil de captures (développement) : sans dossier d'essai, la démonstration s'arrête en le disant au lieu de planter, et une erreur pendant la fermeture n'écrit plus dans un rapport déjà fermé.

## 1.28.0 (18/12/2026)

Les pilotes, suite : installer la version du catalogue, et le matériel en erreur.

### Ajouté

- Mises à jour, onglet Pilotes : quand le catalogue de Microsoft Update a une version plus récente, « Installer » la prend. Le fichier vient des serveurs de Windows Update, en https ; Hygie vérifie que c'est bien celui que le catalogue annonce (même empreinte, taille plafonnée), le pose dans un dossier que seuls les administrateurs modifient, puis c'est Windows qui l'installe, après avoir vérifié sa signature et qu'il convient à ce matériel. Un point de restauration est créé d'abord. Demande les droits d'administrateur.
- Matériel en erreur : ce que le Gestionnaire de périphériques signale (pas de pilote, pilote qui ne démarre pas, matériel désactivé…), dit en mots, avec le catalogue de Microsoft cherché sur l'identifiant du matériel. Un matériel sans pilote rejoint aussi la liste, et « Installer » lui en propose un quand le catalogue en a.

### Modifié

- La recherche dans le catalogue écarte les pilotes réservés à une version de Windows plus récente que celle du PC.
- Une ligne qui peut s'installer ne montre plus le lien « Catalogue » : « Installer » y prend déjà le pilote.

## 1.27.0 (18/12/2026)

Les pilotes : où trouver le bon, et ce que Windows garde des anciens.

### Ajouté

- Mises à jour, onglet Pilotes : la liste des pilotes de ton matériel qui ne viennent pas de Windows (carte graphique, chipset, son, réseau, Wi-Fi, Bluetooth, stockage), avec la version installée et un lien direct vers la page de téléchargement du fabricant quand elle se déduit du matériel : la page exacte d'une Radeon et du chipset AMD de la carte mère, celles d'Intel pour le Wi-Fi, le Bluetooth, l'Ethernet, le chipset et les graphiques, celle de Realtek pour ses cartes réseau, celle de NVIDIA ; sinon le site du fabricant de la carte mère ou du PC. Un second lien ouvre le catalogue de Microsoft Update sur ce matériel, quel qu'il soit.
- « Chercher les dernières versions », sur demande seulement : le catalogue de Microsoft Update (l'identifiant du matériel, comme Windows Update) et NVIDIA (le nom de la carte) disent leur dernière version, et une version plus récente que la tienne ressort en couleur. Hygie se présente sous son nom : AMD, Intel et les fabricants de cartes mères refusent les programmes, leur page s'ouvre d'un clic.
- Mises à jour, onglet Anciens pilotes : les versions que Windows garde après chaque mise à jour d'un pilote, souvent plusieurs centaines de Mo pour un pilote graphique. La plus récente reste toujours, une version dont un périphérique se sert n'est pas proposée, et Windows refuse de lui-même d'en retirer une en service.
- Optimisation, Diagnostic : la veille prolongée. Sans démarrage rapide, son fichier ne sert qu'à elle : Hygie propose de la couper et rend sa place (souvent plus de 10 Go). Avec le démarrage rapide, elle propose de réduire le fichier, qui le garde. « Réactiver » la remet.
- Nettoyage : les fichiers que les installateurs d'AMD et de NVIDIA décompressent dans C:\AMD et C:\NVIDIA. Non cochés d'avance.

### Modifié

- La page d'AMD du Diagnostic et de la Sécurité mène à celle du modèle de Radeon, quand son nom le permet.
- En démonstration, le Diagnostic et la Fiche du PC ne montrent plus le vrai matériel.

## 1.26.0 (18/12/2026)

Ce que les mises à jour laissent derrière elles, et le BIOS.

### Ajouté

- Registre : les dossiers du PATH de ton compte qui n'existent plus, souvent ceux d'une version qu'une mise à jour a remplacée. Le retrait ne touche qu'à ces dossiers, garde le reste tel qu'il est écrit, et se sauvegarde comme le reste du registre.
- Sécurité, onglet Protections : l'âge du BIOS. Au-delà d'un an et demi, Hygie donne le modèle et la version, et ouvre la page d'assistance du fabricant. Le modèle ne part pas sur Internet : c'est toi qui le cherches sur la page.
- Sécurité, onglet Failles : un moteur .NET que Microsoft ne corrige plus dit quels programmes s'en servent encore. Sans personne, il se désinstalle tout de suite.
- Chaque logiciel que son éditeur ne corrige plus a un bouton vers sa ligne dans Programmes, ou vers Windows Update pour Windows.

### Modifié

- Office plus corrigé : Hygie cite aussi les suites gratuites, ONLYOFFICE et LibreOffice.
- Failles : quand aucune version ne corrige encore, Hygie rappelle qu'un logiciel qui ne sert plus se désinstalle.

## 1.25.0 (17/12/2026)

Ce que les désinstallateurs oublient, et des portes que la page Sécurité ne voyait pas.

### Ajouté

- Démarrage : les services, pilotes et tâches dont le programme n'existe plus, avec un bouton pour les retirer après sauvegarde. « Tout vérifier » les compte aussi.
- Programmes : la recherche des restes trouve ceux du programme désinstallé, et le dossier de son éditeur quand il n'y reste plus un seul fichier.
- Points faibles : le script qu'une tâche ou un service lance avec tous les droits, la bibliothèque que charge un service, le service que tout programme peut régler, et celui dont le programme a disparu d'un endroit où n'importe qui peut en remettre un.

### Corrigé

- À reconnaître et Points faibles : une tâche qui lance « powershell.exe » ou « python.exe » sans donner son chemin complet était ignorée. Des scripts jamais vus peuvent donc apparaître.
- Points faibles : un dossier réservé à un service de Windows, comme celui de l'impression, n'est plus pris pour un dossier ouvert à tous.
- Démarrage : une tâche qui lance plusieurs programmes n'est plus dite orpheline quand seul le premier a disparu.
- Démarrage sécurisé : les certificats de 2011 ont expiré, Hygie n'en parle plus au futur.

## 1.24.0 (17/12/2026)

La page Sécurité s'explique mieux, et voit ce que la carte mère installe.

### Ajouté

- Renforcer : « La carte mère n'installe rien dans Windows ». Certaines font lancer un programme à chaque démarrage, avec tous les droits, depuis leur BIOS.
- À reconnaître : ce programme se montre, même signé.

### Modifié

- Une commande arrêtée par l'antivirus est présentée comme telle, en une ligne : elle ressemblait à un virus installé. Détection et traitement ne font plus qu'une ligne.
- Failles : un logiciel installé en double le dit, avec la version de l'autre copie. Quand aucune version ne corrige encore, Hygie ne t'envoie plus en chercher une.

### Corrigé

- Pilotes : un refus de Windows sans explication, au moment de créer le point de restauration, donne maintenant son code.

## 1.23.0 (17/12/2026)

Une page Sécurité, et un audit du code : Hygie s'ouvre en administrateur, elle doit tenir face à un programme malveillant déjà entré sur le PC. Installe cette version dès que possible.

### Ajouté

- Page Sécurité, onglet Failles : les logiciels installés comparés aux failles publiées par le NIST, et à celles que des attaquants utilisent d'après la CISA. Pour chacun, la version qui corrige et le bouton pour y aller. La liste est téléchargée en entier et comparée ici : personne n'apprend quels logiciels tu as. Les logiciels que leur éditeur ne corrige plus sont signalés aussi.
- Onglet Protections : antivirus, pare-feu, correctifs de Windows, contrôle de compte, démarrage sécurisé, chiffrement… avec quoi faire quand il en manque une.
- Onglet Renforcer : onze réglages de Windows et trois de Microsoft Defender, tous réversibles. Ceux de Defender ne se proposent que s'il est bien ton antivirus.
- Onglet Points faibles : services, tâches et dossiers qui tournent avec tous les droits mais que n'importe quel programme peut remplacer. « Réparer » referme la porte quand c'est possible.
- Onglet À reconnaître : ce qui agit sans que tu le lances et que Windows ne sait pas attribuer. Programmes et pilotes sans signature, scripts, adresses détournées, certificats ajoutés, exclusions de l'antivirus. « Je connais » range la ligne.
- Onglet Attaques : ce que Windows et Defender ont bloqué depuis trois mois.
- Page Mises à jour : celles qui corrigent une faille connue passent en tête, et un bouton les coche toutes.
- Deux veilleurs : une faille connue touche un de tes logiciels, ou Windows arrête une tentative d'exploitation.
- « Tout vérifier » regarde aussi les protections et les failles connues.

### Modifié

- La supervision dit qui a signé un programme qui s'ajoute au démarrage, aux tâches ou aux services.
- Sans antenne Starlink à la maison, Hygie n'en parle plus nulle part.

### Sûreté

- Hygie ne suit plus un dossier remplacé en cours de route par un lien vers un autre : elle contrôle le fichier qu'elle tient ouvert, pas seulement son chemin.
- Ses propres dossiers de données ne peuvent plus être détournés pendant qu'elle tourne en administrateur.
- Les sauvegardes du registre portent un sceau. Restaurer une sauvegarde modifiée, ou faite par un autre programme, montre son contenu et demande confirmation.
- En administrateur, Hygie passe par un petit lanceur qui écarte les variables d'environnement capables de lui faire charger un programme étranger.
- Les outils de Windows se lancent par leur chemin complet, et les bibliothèques ne se cherchent plus dans le dossier courant.

### Retiré

- La reprise des réglages de « NettoyeurPC », l'ancien nom d'Hygie avant sa publication.

## 1.22.2 (17/12/2026)

### Corrigé

- Après une mise à jour, Hygie efface du registre les traces de son propre installateur.
- L'Accueil ne signale plus une poignée d'entrées orphelines : chaque logiciel installé en laisse une ou deux, sans effet. En dessous de cinquante, le point est vert ; la page Registre les montre toujours.

## 1.22.1 (16/12/2026)

### Corrigé

- L'Accueil ne réclame plus ce qui vient d'être fait. À l'ouverture et au retour d'une page, il relit les points à regarder : mises à jour, nettoyage, registre…

## 1.22.0 (16/12/2026)

Hygie s'installe d'un double-clic et se met à jour depuis sa propre fenêtre.

### Ajouté

- Un installateur à télécharger : plus besoin d'outils de développement. S'il manque .NET 10, il l'installe depuis Microsoft.
- Page Mises à jour, onglet « Hygie Keeper » : chercher une nouvelle version, lire ce qui change, l'installer d'un clic. Hygie se ferme, change de version et se rouvre.
- Une notification quand une nouvelle version sort, une seule fois. La recherche, une par jour, se coupe dans le même onglet.
- Le même raccourci dans le menu de l'icône près de l'horloge, et sur le numéro de version, en bas à gauche.

### Sûreté

- Hygie refuse toute mise à jour que son auteur n'a pas signée, même si elle vient de la bonne page.
- L'ancienne version reste entière tant que la nouvelle n'est pas complètement posée.

### Changé

- L'accord de Windows porte maintenant le nom de l'installateur, plus celui de PowerShell.

## 1.21.0 (16/12/2026)

La page Programmes va plus loin.

### Ajouté

- Chaque programme a son icône.
- Des cases à cocher pour en désinstaller plusieurs à la suite. Chacun ouvre son propre désinstallateur, le suivant attend, et les restes de tous se trient à la fin.
- « Programme absent de la liste… » : retirer un programme copié à la main, ou dont le désinstallateur a disparu, en partant de son dossier.
- Onglet « Extensions » : celles de tous les navigateurs, qui les a posées et les pages qu'elles peuvent lire.

### Changé

- Hygie attend vraiment la fin d'une désinstallation, même quand le désinstallateur passe la main à un autre. Avant, elle pouvait conclure « toujours installé » au bout de dix secondes.
- Un reste trop gros pour la Corbeille n'y est plus envoyé : la page le dit et le laisse en place.
- La supervision ne s'étonne plus d'un désinstallateur lancé depuis Hygie.

### Corrigé

- Les tailles au-delà de cent mégaoctets étaient coupées quand la liste avait une barre de défilement.

## 1.20.0 (16/12/2026)

Deux jours de journal relus sur un vrai PC : moins de bruit, plus de recul.

### Ajouté

- Supervision, onglet « Connexion » : les coupures d'Internet par jour ou par mois, leur durée, leur relais et leur cause. Il reprend ce que Windows avait déjà noté, souvent plus d'un an, et le garde deux ans. Un relevé daté à la seconde se copie pour le fournisseur.
- Supervision, onglet « Semaine » : ce qui mérite un regard, ce qui a changé, ce qu'Hygie a fait, du lundi au dimanche. Ni note ni score.
- Espace disque, onglet « Ce qui a grossi » : chaque dossier comparé à une pesée passée, dans les deux sens.
- Veilleur « Dossier qui gonfle » : 10 Go de plus en une semaine, seuil réglable. Il note, sans notification tant que tu ne l'as pas demandée.

### Changé

- Hygie tient deux fois moins de mémoire une fois rangée près de l'horloge : environ 60 Mo au lieu de 140.
- L'examen des suggestions passe de quinze secondes à trois : les dossiers se pèsent six fois plus vite.
- L'installateur ferme Hygie de lui-même, la rouvre à la fin, et prévient que la demande de Windows affichera « Windows PowerShell ».
- Une tâche planifiée, un service ou un pilote qui part puis revient à l'identique est dit « de retour », sans alerte. Un pilote mis à jour sous un autre nom n'est plus annoncé comme nouveau.
- Les installateurs d'une mise à jour tiennent en une ligne qui les nomme.

### Corrigé

- Changer de Wi-Fi habituel n'annonce plus ses serveurs DNS à chaque fois.
- Un écran que son pilote fait reconnaître à nouveau n'est plus « jamais vu », puis « débranché ».
- Une pesée faite en administrateur comparée à une pesée ordinaire faisait croire à des dossiers disparus.
- Le nom d'un dossier broyé ou protégé quitte aussi les pesées passées.

## 1.19.0 (16/12/2026)

Née d'un coup de vent : une antenne Starlink couchée, onze coupures dans l'après-midi, et un veilleur qui en avait raté quatre.

### Ajouté

- Supervision : veilleur « Antenne Starlink déplacée ». Hygie retient où l'antenne vise, prévient si elle bouge de plus de 5° pendant deux minutes, et dit de combien la tourner pour la remettre. Une antenne déjà de travers est signalée, et sa position n'est pas retenue. Sans antenne, il ne fait rien.

### Changé

- Veilleur « Coupures d'Internet » : une alerte à partir de trois coupures en une heure (réglable), avec la comparaison aux trente jours d'avant, puis un bilan une fois le calme revenu, au lieu de deux lignes par coupure.
- Chaque coupure nomme la connexion tombée, celle qui a pris le relais, et sa cause quand une antenne Starlink la connaît : obstacle, recherche des satellites, surchauffe, réseau de Starlink. Une connexion comptée, comme un partage de téléphone, est signalée.

### Corrigé

- Les coupures courtes, ou masquées par une autre connexion, échappaient au veilleur : elles viennent maintenant du journal de Windows, à la seconde près.

## 1.18.0 (16/12/2026)

Grande passe sur l'apparence, l'ergonomie et la solidité.

### Ajouté

- Recherche dans toute l'application, dans le menu (Ctrl + K) : pages, onglets, réglages, catégories et veilleurs, sans se soucier des accents.
- Raccourcis : F5 relit la page, Ctrl + F va au filtre, Alt + Gauche revient en arrière.
- Thème clair, sombre ou celui de Windows, au choix dans les Réglages.
- Espace disque : carte du disque où chaque dossier prend la surface de son poids, et recherche des dossiers vides.
- Optimisation : fiche du PC, à copier pour demander de l'aide ; ni numéro de série, ni nom d'utilisateur.
- Supervision : courbes du processeur, de la mémoire et du réseau dans « En direct » ; un nombre dans le menu pour les événements pas encore vus.
- Historique : bilan de la place libérée, mois par mois.
- Export des listes de programmes pour un tableur.
- La fenêtre retrouve sa place et sa taille.

### Changé

- Toutes les pages redessinées : menu par thèmes, cartes, onglets, boutons et tableaux communs, état du PC en tête de l'Accueil. La dernière vérification y reste affichée.
- Réglages en trois onglets.
- Les nombres s'accordent : plus de « fichier(s) ».
- L'ancienne version d'un programme, retirée après coup, se dit « ancienne version retirée » et non « désinstallé ».

### Corrigé

- Petite fenêtre : les listes et les messages restent lisibles jusqu'à la taille minimale.
- Broyeur interrompu : la liste ne montre plus les fichiers déjà détruits.
- Historique : une sauvegarde que Windows refuse de jeter n'est plus annoncée comme partie.
- Applications du Store dont le nom portait des guillemets.

### Pour les développeurs

- `--captures … --demo` : images de la documentation sur un PC inventé.
- Essais sur les vues elles-mêmes : liaisons, couleurs, noms lus par les lecteurs d'écran, onglets, accords.

## 1.17 (16/12/2026)

- Nom affiché « Hygie Keeper » à la place de « Hygie Cleaner » : l'application garde et surveille autant qu'elle nettoie. L'exécutable, les données, les tâches et le dépôt gardent « Hygie », donc rien à migrer ; l'ancien raccourci est retiré à l'installation.
- Programmes, colonne « Suggestion » : désinstallateur introuvable, plus corrigé par son éditeur, pas ouvert depuis plus de six mois, double emploi avec Hygie, version plus ancienne d'un logiciel présent deux fois, aucune ouverture connue. Chaque avis dit sur quoi il repose ; les composants (pilotes, bibliothèques, services) sont marqués comme tels et jamais dits inutiles. « Je le garde » fait taire l'avis, ici et dans Suggestions. Case « Seulement les suggestions ». Même chose pour le Microsoft Store, sur la seule dernière ouverture.
- Dernière ouverture : Windows note souvent le raccourci cliqué ou l'identifiant de l'application au lieu du programme. Hygie relie désormais les trois ; Edge, Office, VS Code ou LibreOffice restaient vides. La page Suggestions en profite.
- Un logiciel mis à jour ne passe plus pour fraîchement installé : la date de création de son dossier compte aussi.
- « Actualiser » garde le tri, la sélection et ce qui était affiché. Le tri de tous les tableaux survit au changement de page.

## 1.16.1 (15/12/2026)

- Les logiciels qui ne déclarent pas leur version se mettent à jour : il manquait `--include-unknown` à la commande de mise à jour, alors que la liste l'avait. Une fois posés, ils ne reviennent plus dans la liste jusqu'à la version suivante.
- « Réinstaller », pour une nouvelle version qui change d'installateur : télécharge, désinstalle, attend la fin, installe. Si le téléchargement échoue, l'ancienne version reste. Jamais sans accord, donc jamais dans le passage hebdomadaire.

## 1.16 (15/12/2026)

Tiré du suivi de la première vraie soirée d'usage :

- Supervision : un programme qui porte sa version dans son nom (7-Zip, Python, LibreOffice…) se dit « mis à jour » en une ligne, au lieu d'« installé » puis « désinstallé ». Les installateurs lancés pendant les mises à jour demandées à Hygie n'attirent plus l'attention, et Hygie ne signale plus son propre démarrage ni ses propres tâches.
- Mises à jour : « Ne plus proposer » pour les logiciels que winget ne sait pas traiter, « Arrêter après celle-ci », notification à la fin si la fenêtre n'est pas devant, échecs expliqués avec ce qu'il faut faire.
- Éteindre le PC pendant une installation : Windows affiche la raison et laisse choisir, au lieu de couper l'installateur.
- Nettoyage de Steam : les caches seulement. Son dossier « htmlcache » est un profil entier de navigateur, cookies compris.
- Les cases à cocher des listes portent un nom, pour les lecteurs d'écran comme pour le suivi détaillé.

## 1.15.1 (15/12/2026)

Corrections après le premier démarrage en administrateur :

- winget refuse de mettre à jour en administrateur un logiciel installé pour un seul compte (code 0x8A15007D, six échecs sur trente-cinq). Ces mises à jour sont relancées avec des droits ordinaires, sans fenêtre, et leur résultat s'affiche comme les autres.
- Les mises à jour hebdomadaires passent en administrateur comme le reste : sinon, Windows demanderait un accord pour chaque logiciel, sans personne devant l'écran. Celles déjà planifiées suivent à l'ouverture d'Hygie.
- winget est lancé depuis son dossier d'origine, et non par le raccourci du profil, que n'importe quel programme pourrait remplacer.
- La session de jeu arrête OneDrive avec des droits ordinaires, car il refuse l'administrateur.
- Les droits d'Hygie s'affichent sous son nom.

## 1.15 (15/12/2026)

Ouverture en administrateur, pour ne plus rencontrer de limitation :

- Une tâche du Planificateur, créée une seule fois avec l'accord de l'utilisateur, ouvre Hygie avec ces droits sans question, démarrage avec Windows compris. Exiger l'administrateur dans l'exécutable aurait posé la question à chaque ouverture et bloqué le démarrage avec Windows.
- Installation dans Program Files au lieu du profil : c'est la condition pour que cette tâche ne serve pas de porte d'entrée à un autre programme. L'ancienne installation est retirée ; démarrage avec Windows et tâches planifiées suivent.
- Le nettoyage planifié passe en administrateur si l'ouverture l'est.
- Dossiers, fichiers et sites ouverts depuis Hygie gardent des droits ordinaires.

## 1.14 (15/12/2026)

Supervision : des yeux pour l'application qui tourne en fond, chaque type de surveillance réglable.

- 44 veilleurs en cinq thèmes : ressources du PC, ce qui change, sécurité et vie privée, pannes et matériel, fichiers et habitudes. Chacun s'active, se coupe, notifie ou non, et dix ont un seuil. Un thème entier se coupe d'un geste, la supervision entière aussi.
- La page Surveillance devient Supervision, en trois onglets : Événements (par jour, avec filtres), En direct (l'ancienne page), Veilleurs (les réglages). L'Accueil en montre le résumé.
- L'alerte de disque presque plein quitte les Réglages pour devenir un veilleur, avec le seuil déjà choisi.
- Un seul fil en basse priorité fait le tour des veilleurs ; celui qui échoue est rappelé de moins en moins souvent sans gêner les autres.
- Contre le bruit : le premier passage prend ses repères en silence ; les nouveautés s'apprennent trois jours avant d'être dites, sauf ce qui est suspect ; une mise à jour qui ne change qu'un numéro de version n'est pas un changement ; plus de vingt changements d'un coup tiennent en une ligne ; six notifications par heure au plus.
- Journal local, 90 jours, effaçable. Le Broyeur retire du journal les fichiers qu'il détruit ; les Dossiers protégés n'y laissent aucun nom.
- Coupés d'origine : le temps passé par programme, et les dossiers surveillés tant qu'aucun n'est choisi. La température des disques et les mots de passe refusés demandent les droits d'administrateur.

Limites : un programme ouvert moins de trente secondes peut passer inaperçu ; l'envoi vers le réseau se mesure pour le PC entier, pas par programme.

## 1.13 (15/12/2026)

Suivi détaillé pour surveiller les premiers temps :

- Un fichier par lancement et par jour dans `%LocalAppData%\Hygie\suivi` : pages, clics, questions et réponses, durées, réglages changés, sauvegardes, winget, Corbeille, gels de la fenêtre, mémoire toutes les dix minutes.
- Les erreurs que l'application absorbe sans rien dire y sont aussi, avec la méthode d'où elles viennent ; une même erreur s'écrit une fois, puis se compte.
- Les pages Broyeur et Dossiers protégés n'y laissent aucun nom de fichier.
- En marche par défaut, se coupe dans les Réglages. Cinq mégaoctets par fichier au plus, trente jours de garde, rien n'est envoyé.
- `outils/lire-suivi.ps1` résume : erreurs, gels, lenteurs, évolution de la mémoire.

## 1.12 (15/12/2026)

Deuxième lot d'améliorations :

- Programmes : dernière ouverture (Windows, Steam, ou en cours d'exécution), vide quand rien ne la dit ; taille pesée dans le dossier du programme quand il ne la déclare pas.
- Réglages : le nettoyage planifié et les exclusions y sont réunis, au lieu du bas de Surveillance et de l'Accueil ; un bouton « Chaque semaine… » y mène depuis Nettoyage.
- Nettoyage : les cases sont retenues d'une fois sur l'autre. Le passage hebdomadaire respecte celles qu'on décoche, mais n'en ajoute aucune : une case ajoutée a pu ne servir qu'une fois. Confidentialité repart toujours de ses cases d'origine, à cause des cookies.
- Surveillance : le nom que chaque programme se donne, à côté de celui du processus, et un bouton vers son emplacement.
- Espace disque : onglet « Types » (vidéos, images, archives, données de jeux…) ; les gros fichiers se cochent en un clic au lieu de deux.
- `outils/essai-clics.ps1` : quinze contrôles par de vrais clics, hors de l'écran et avec des données d'essai, jusqu'à l'envoi d'un fichier d'essai à la Corbeille.

## 1.11 (15/12/2026)

Améliorations choisies après les Suggestions :

- Historique : ce qui part à la Corbeille depuis Espace disque, Suggestions et les restes de programmes y figure aussi, sans compter comme place libérée. Journaux gardés un an.
- Menu réuni par thèmes (Ménage, Logiciels, Le PC, Vie privée, Hygie), les quinze pages restant visibles sans défiler.
- Suggestions : raccourcis du Bureau et du menu Démarrer dont le programme a disparu ; les tailles des dossiers sont aussi relevées à chaque nettoyage planifié.
- Nettoyage : copies de paquets gardées par npm, pip et NuGet, décochées. Les paquets NuGet dépliés et les programmes de winget n'y sont pas : ils servent sur place.
- Dossiers protégés : copie de la liste, reprise si le fichier est abîmé ; sans elle, la page le dit et donne la commande de secours au lieu de planter. Réglages de Windows : un fichier abîmé est mis de côté.
- Journal des mises à jour borné à 512 Ko ; l'installateur retire les fichiers que la nouvelle version n'utilise plus, et une publication ratée ne touche plus à l'installation en place.

## 1.10 (15/12/2026)

- Suggestions : une page pour les décisions que l'application ne peut pas prendre seule, et les trois premières sur l'Accueil. « Tout vérifier » garde les pannes. Constats : vieux téléchargements et installateurs déjà utilisés (liste à cocher, Corbeille), programmes et jeux Steam pas ouverts depuis six mois, dossiers qui ont pris plus de 1 Go et un cinquième depuis un relevé précédent, Bureau encombré, redémarrage attendu, démarrage chargé, nettoyage automatique absent, sauvegarde et point de restauration. Cinq au plus, sans note ni compteur ni notification ; réponses « Dans un mois », « Ne plus proposer » et « Garder » pour un seul programme.
- Un programme dont Windows ne connaît pas la dernière ouverture n'est jamais dit inutilisé ; un dossier de téléchargement qui contient un lien, un fichier en nuage ou un chemin exclu n'est pas proposé.
- Un fichier plus gros que la Corbeille n'y est plus envoyé (Suggestions, Espace disque).

## 1.9.1 (15/12/2026)

- Revue complète du code : 32 défauts corrigés, 45 essais ajoutés, dont 23 vérifiés en échec sur la v1.9.0. Surtout des garde-fous de suppression : dossiers qui contiennent un dossier personnel (broyeur, restes, `%TEMP%`), liens physiques, fichiers tout juste arrivés, exclusion d'un lecteur entier. Aussi : protection des dossiers qui ne laisse plus rien à moitié fait, panne de winget distinguée de « à jour », analyse d'un lecteur entier, désinstallation relançable.

## 1.9 (15/12/2026)

- « Tout vérifier » sur l'Accueil : santé des disques, place libre, matériel, mises à jour, nettoyage possible, entrées orphelines du démarrage et du registre. Trois niveaux (alerte, à regarder, bon), un bouton « Voir » vers la page concernée, aucune note ni compteur de « problèmes ». Rien n'est modifié ; l'échec d'une vérification n'arrête pas les autres.

## 1.8 (15/12/2026)

- Espace disque, onglet Photos proches : la même photo redimensionnée ou recompressée, par empreinte visuelle (dHash sur 256 bits), groupée autour de la meilleure définition, avec vignettes. Seuils mesurés sur 6 300 photos : 8 bits d'écart entre définitions différentes, 3 à définition égale (au-delà, ce sont des rafales). Deux heures de prise de vue différentes ne sont jamais rapprochées. Rien n'est coché d'avance.
- Dossiers protégés : case « Chiffrer » (EFS). La sauvegarde de la clé, avec mot de passe, est obligatoire et relue avant le premier chiffrement ; le cœur refuse de chiffrer sans elle. Retirer la protection déchiffre. Essai réel disponible mais non lancé (`HYGIE_ESSAI_EFS=1`), car il crée un certificat dans le profil.

## 1.7 (15/12/2026)

- Optimisation, volet Diagnostic : mémoire sous sa vitesse de vente (lue dans la référence des barrettes, car Windows ne donne que la vitesse standard) avec la marche à suivre dans le BIOS ; pilote graphique de plus de trois mois ; TRIM des SSD et date du dernier passage, relancé par `defrag /L` ; mode d'alimentation. Aucune note globale.
- Optimisation, volet Windows : publicités et suggestions, données de diagnostic, effets visuels, Assistant de stockage. L'état d'avant est écrit dans `reglages.json` avant toute modification ; décocher le remet, valeurs absentes comprises (testé sur tout le catalogue).
- Optimisation, volet Jeux : session de jeu (programmes choisis priés de se fermer, OneDrive, pause de Windows Update de 12 heures au plus, rétablissement) ; Mode Jeu, planification graphique accélérée, enregistrement de la Game Bar. Les programmes sont rouverts par le Bureau, donc sans droits administrateur.
- Nettoyage : caches web d'Epic Games, EA app et Ubisoft Connect ; cookies et connexion gardés.

## 1.6 (15/12/2026)

- Mises à jour, volet Logiciels : source de chaque paquet (winget ou Microsoft Store), logiciels suivis et mis à jour chaque semaine par une tâche planifiée, avec trace (`mises-a-jour.log`) et notification. Les applications empaquetées du Store se mettent à jour par le Store lui-même : un bouton ouvre sa page.
- Mises à jour, volet Pilotes : ceux que Windows Update propose, installés à la demande en administrateur après un point de restauration dont l'existence est vérifiée. Microprogrammes montrés mais non installables. Pilote graphique à part : version et date en service, alerte au-delà de trois mois, page officielle d'AMD, NVIDIA ou Intel.

## 1.5 (15/12/2026)

- Page Registre : entrées vers un fichier ou un type vérifiablement absent, par familles (App Paths, « Ouvrir avec », extensions, MUICache, programmes récents et compatibilité). Absence affirmée seulement sur un disque fixe présent, dans un dossier lisible, hors du dossier de Windows. Jamais les classes COM, les bibliothèques de types ni `HKLM\SYSTEM`. Sauvegarde .reg avant, restauration depuis l'Historique, testée à l'identique. Extensions décochées par défaut. Aucun score ni promesse de vitesse.
- Applications du Microsoft Store dans la page Programmes : liste, taille, désinstallation pour l'utilisateur courant (API de déploiement de Windows).
- Durée du démarrage et programmes lents, lus dans le journal Diagnostics-Performance de Windows (administrateur seulement).
- Désinstallation éprouvée pour de vrai par un faux programme jetable (`HYGIE_ESSAI_REEL=1`, puis `dotnet test`) : désinstallateur lancé, restes trouvés, retirés, clé restaurée.

## 1.4 (15/12/2026)

- Nom affiché « Hygie Cleaner » (fenêtre, menu Démarrer, notifications) ; le projet, l'exécutable et le dossier de données gardent « Hygie ».
- Thème clair ou sombre selon le réglage de Windows, suivi en direct (thème Fluent de WPF, couleurs d'Hygie dans `Theme.cs`).
- Page Historique : détail de chaque passage de nettoyage, recherche d'un fichier dans tous les journaux, sauvegardes .reg et .xml restaurables en un clic.
- Icône dans la zone de notification : ouvrir, lancer le nettoyage, dernier et prochain passage, alerte de disque presque plein. Options dans la page Réglages : démarrer avec Windows dans la zone, croix qui range au lieu de quitter. Une seule instance à la fois.
- Désinstallation : entrée dans « Applications installées », qui retire l'application, ses tâches, son raccourci et ses inscriptions ; données vers la Corbeille au choix. Refusée tant que des dossiers sont protégés.

## 1.3 (14/12/2026)

- Nettoyage planifié : bouton « Lancer maintenant » (par la tâche quand elle existe, sinon par l'exécutable) et notification Windows à la fin de chaque passage, réussi ou non. L'identifiant de notification est déclaré sous `HKCU\Software\Classes\AppUserModelId\Hygie`.

## 1.2 (14/12/2026)

- Page Mises à jour : lecture de `winget upgrade --include-unknown` (tableau à colonnes fixes, en-têtes localisés, identifiants tronqués signalés), mise à jour de la sélection paquet par paquet (`--id --exact --silent`), état de chacun.

## 1.1 (14/12/2026)

- Renommage en Hygie : projet, exécutable, dossier de données, tâche planifiée et raccourci ; reprise automatique d'une installation de NettoyeurPC (données, dossiers protégés, nettoyage planifié), testée.

## 1.0 (14/12/2026)

- Démarrage, suite : services tiers (automatique, manuel, désactivé, par l'API du gestionnaire de services) ; retrait des entrées orphelines après export .reg ou .xml.
- Programmes : inventaire des clés Uninstall, désinstallation par le désinstallateur du logiciel, recherche des restes (dossiers à son nom, clés Software, entrée orpheline) avec gardes, retrait vers la Corbeille et sauvegarde .reg.
- Confidentialité : documents récents, listes de raccourcis, historiques de la boîte Exécuter et de l'Explorateur ; historique et cookies des navigateurs Chromium, cookies et formulaires de Firefox, navigateur fermé obligatoire. Broyeur avec détection du SSD.
- Espace disque : dossiers les plus lourds avec descente, 100 plus gros fichiers, doublons (taille, puis début, puis SHA-256).
- Surveillance : processeur, mémoire, programmes actifs, santé des disques (Storage de Windows) ; nettoyage planifié hebdomadaire en mode silencieux ; historique de la place libérée.
- Dossiers protégés : mot de passe PBKDF2, masquage, verrou NTFS hérité, commande de secours. Chiffrement étudié et écarté : [docs/etude-chiffrement.md](docs/etude-chiffrement.md).
- Améliorations : page d'Accueil, exclusions du nettoyage, lanceurs des outils de Windows (point de restauration, Nettoyage de disque, DISM), script d'installation.

## 0.2 (14/12/2026)

- Démarrage : clés Run (utilisateur, machine, machine 32 bits), dossiers Démarrage (utilisateur et commun) et tâches planifiées lancées à l'ouverture de session ou au démarrage, hors tâches de Microsoft. Activation et désactivation par la clé `StartupApproved`, comme le Gestionnaire des tâches (rien n'est supprimé), ou par l'état de la tâche. Éditeur lu dans l'exécutable, entrées orphelines signalées, bouton vers l'emplacement du fichier.

## 0.1 (14/12/2026)

- Squelette : solution .NET 10, cœur séparé de l'interface, tests.
- Nettoyage du disque : 24 catégories (Windows, corbeille, navigateurs Chromium et Firefox, Discord, VS Code, Spotify, Steam, caches de shaders DirectX, AMD, NVIDIA), aperçu, confirmation, annulation, journal, relance en administrateur. Une catégorie n'apparaît que si le logiciel concerné est installé.
