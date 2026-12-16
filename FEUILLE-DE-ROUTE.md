# Feuille de route

## Fait (v0.1, 14/12/2026)

- Squelette : solution .NET 10, cœur séparé de l'interface, tests.
- Nettoyage du disque : 24 catégories (Windows, corbeille, navigateurs Chromium et Firefox, Discord, VS Code, Spotify, Steam, caches de shaders DirectX, AMD, NVIDIA), aperçu, confirmation, annulation, journal, relance en administrateur. Une catégorie n'apparaît que si le logiciel concerné est installé.

## Fait (v0.2, 14/12/2026)

- Démarrage : clés Run (utilisateur, machine, machine 32 bits), dossiers Démarrage (utilisateur et commun) et tâches planifiées lancées à l'ouverture de session ou au démarrage, hors tâches de Microsoft. Activation et désactivation par la clé `StartupApproved`, comme le Gestionnaire des tâches (rien n'est supprimé), ou par l'état de la tâche. Éditeur lu dans l'exécutable, entrées orphelines signalées, bouton vers l'emplacement du fichier.

## Fait (v1.17, 16/12/2026)

- Nom affiché « Hygie Keeper » à la place de « Hygie Cleaner » : l'application garde et surveille autant qu'elle nettoie. L'exécutable, les données, les tâches et le dépôt gardent « Hygie », donc rien à migrer ; l'ancien raccourci est retiré à l'installation.
- Programmes, colonne « Suggestion » (demandée par Oceryon) : désinstallateur introuvable, plus corrigé par son éditeur, pas ouvert depuis plus de six mois, double emploi avec Hygie, version plus ancienne d'un logiciel présent deux fois, aucune ouverture connue. Chaque avis dit sur quoi il repose ; les composants (pilotes, bibliothèques, services) sont marqués comme tels et jamais dits inutiles. « Je le garde » fait taire l'avis, ici et dans Suggestions. Case « Seulement les suggestions ». Même chose pour le Microsoft Store, sur la seule dernière ouverture.
- Dernière ouverture : Windows note souvent le raccourci cliqué ou l'identifiant de l'application au lieu du programme. Hygie relie désormais les trois ; Edge, Office, VS Code ou LibreOffice restaient vides. La page Suggestions en profite.
- Un logiciel mis à jour ne passe plus pour fraîchement installé : la date de création de son dossier compte aussi.
- « Actualiser » garde le tri, la sélection et ce qui était affiché. Le tri de tous les tableaux survit au changement de page.

## Fait (v1.16.1, 15/12/2026)

- Les logiciels qui ne déclarent pas leur version se mettent à jour : il manquait `--include-unknown` à la commande de mise à jour, alors que la liste l'avait. Une fois posés, ils ne reviennent plus dans la liste jusqu'à la version suivante.
- « Réinstaller », pour une nouvelle version qui change d'installateur : télécharge, désinstalle, attend la fin, installe. Si le téléchargement échoue, l'ancienne version reste. Jamais sans accord, donc jamais dans le passage hebdomadaire.

## Fait (v1.16, 15/12/2026)

Tiré du suivi de la première vraie soirée d'usage :

- Supervision : un programme qui porte sa version dans son nom (7-Zip, Python, LibreOffice…) se dit « mis à jour » en une ligne, au lieu d'« installé » puis « désinstallé ». Les installateurs lancés pendant les mises à jour demandées à Hygie n'attirent plus l'attention, et Hygie ne signale plus son propre démarrage ni ses propres tâches.
- Mises à jour : « Ne plus proposer » pour les logiciels que winget ne sait pas traiter, « Arrêter après celle-ci », notification à la fin si la fenêtre n'est pas devant, échecs expliqués avec ce qu'il faut faire.
- Éteindre le PC pendant une installation : Windows affiche la raison et laisse choisir, au lieu de couper l'installateur.
- Nettoyage de Steam : les caches seulement. Son dossier « htmlcache » est un profil entier de navigateur, cookies compris.
- Les cases à cocher des listes portent un nom, pour les lecteurs d'écran comme pour le suivi détaillé.

## Fait (v1.15.1, 15/12/2026)

Corrections après le premier démarrage en administrateur :

- winget refuse de mettre à jour en administrateur un logiciel installé pour un seul compte (code 0x8A15007D, six échecs sur trente-cinq). Ces mises à jour sont relancées avec des droits ordinaires, sans fenêtre, et leur résultat s'affiche comme les autres.
- Les mises à jour hebdomadaires passent en administrateur comme le reste : sinon, Windows demanderait un accord pour chaque logiciel, sans personne devant l'écran. Celles déjà planifiées suivent à l'ouverture d'Hygie.
- winget est lancé depuis son dossier d'origine, et non par le raccourci du profil, que n'importe quel programme pourrait remplacer.
- La session de jeu arrête OneDrive avec des droits ordinaires, car il refuse l'administrateur.
- Les droits d'Hygie s'affichent sous son nom.

## Fait (v1.15, 15/12/2026)

Ouverture en administrateur, demandée par Oceryon pour ne plus rencontrer de limitation :

- Une tâche du Planificateur, créée une seule fois avec l'accord de l'utilisateur, ouvre Hygie avec ces droits sans question, démarrage avec Windows compris. Exiger l'administrateur dans l'exécutable aurait posé la question à chaque ouverture et bloqué le démarrage avec Windows.
- Installation dans Program Files au lieu du profil : c'est la condition pour que cette tâche ne serve pas de porte d'entrée à un autre programme. L'ancienne installation est retirée ; démarrage avec Windows et tâches planifiées suivent.
- Le nettoyage planifié passe en administrateur si l'ouverture l'est.
- Dossiers, fichiers et sites ouverts depuis Hygie gardent des droits ordinaires.

## Fait (v1.14, 15/12/2026)

Supervision, demandée par Oceryon : des yeux pour l'application qui tourne en fond, chaque type de surveillance réglable.

- 44 veilleurs en cinq thèmes : ressources du PC, ce qui change, sécurité et vie privée, pannes et matériel, fichiers et habitudes. Chacun s'active, se coupe, notifie ou non, et dix ont un seuil. Un thème entier se coupe d'un geste, la supervision entière aussi.
- La page Surveillance devient Supervision, en trois onglets : Événements (par jour, avec filtres), En direct (l'ancienne page), Veilleurs (les réglages). L'Accueil en montre le résumé.
- L'alerte de disque presque plein quitte les Réglages pour devenir un veilleur, avec le seuil déjà choisi.
- Un seul fil en basse priorité fait le tour des veilleurs ; celui qui échoue est rappelé de moins en moins souvent sans gêner les autres.
- Contre le bruit : le premier passage prend ses repères en silence ; les nouveautés s'apprennent trois jours avant d'être dites, sauf ce qui est suspect ; une mise à jour qui ne change qu'un numéro de version n'est pas un changement ; plus de vingt changements d'un coup tiennent en une ligne ; six notifications par heure au plus.
- Journal local, 90 jours, effaçable. Le Broyeur retire du journal les fichiers qu'il détruit ; les Dossiers protégés n'y laissent aucun nom.
- Coupés d'origine : le temps passé par programme, et les dossiers surveillés tant qu'aucun n'est choisi. La température des disques et les mots de passe refusés demandent les droits d'administrateur.

Limites : un programme ouvert moins de trente secondes peut passer inaperçu ; l'envoi vers le réseau se mesure pour le PC entier, pas par programme.

## Fait (v1.13, 15/12/2026)

Suivi détaillé, demandé par Oceryon pour surveiller les premiers temps :

- Un fichier par lancement et par jour dans `%LocalAppData%\Hygie\suivi` : pages, clics, questions et réponses, durées, réglages changés, sauvegardes, winget, Corbeille, gels de la fenêtre, mémoire toutes les dix minutes.
- Les erreurs que l'application absorbe sans rien dire y sont aussi, avec la méthode d'où elles viennent ; une même erreur s'écrit une fois, puis se compte.
- Les pages Broyeur et Dossiers protégés n'y laissent aucun nom de fichier.
- En marche par défaut, se coupe dans les Réglages. Cinq mégaoctets par fichier au plus, trente jours de garde, rien n'est envoyé.
- `outils/lire-suivi.ps1` résume : erreurs, gels, lenteurs, évolution de la mémoire.

## Fait (v1.12, 15/12/2026)

Deuxième lot d'améliorations demandé par Oceryon :

- Programmes : dernière ouverture (Windows, Steam, ou en cours d'exécution), vide quand rien ne la dit ; taille pesée dans le dossier du programme quand il ne la déclare pas.
- Réglages : le nettoyage planifié et les exclusions y sont réunis, au lieu du bas de Surveillance et de l'Accueil ; un bouton « Chaque semaine… » y mène depuis Nettoyage.
- Nettoyage : les cases sont retenues d'une fois sur l'autre. Le passage hebdomadaire respecte celles qu'on décoche, mais n'en ajoute aucune : une case ajoutée a pu ne servir qu'une fois. Confidentialité repart toujours de ses cases d'origine, à cause des cookies.
- Surveillance : le nom que chaque programme se donne, à côté de celui du processus, et un bouton vers son emplacement.
- Espace disque : onglet « Types » (vidéos, images, archives, données de jeux…) ; les gros fichiers se cochent en un clic au lieu de deux.
- `outils/essai-clics.ps1` : quinze contrôles par de vrais clics, hors de l'écran et avec des données d'essai, jusqu'à l'envoi d'un fichier d'essai à la Corbeille.

## Fait (v1.11, 15/12/2026)

Améliorations choisies après les Suggestions, à la demande de Oceryon :

- Historique : ce qui part à la Corbeille depuis Espace disque, Suggestions et les restes de programmes y figure aussi, sans compter comme place libérée. Journaux gardés un an.
- Menu réuni par thèmes (Ménage, Logiciels, Le PC, Vie privée, Hygie), les quinze pages restant visibles sans défiler.
- Suggestions : raccourcis du Bureau et du menu Démarrer dont le programme a disparu ; les tailles des dossiers sont aussi relevées à chaque nettoyage planifié.
- Nettoyage : copies de paquets gardées par npm, pip et NuGet, décochées. Les paquets NuGet dépliés et les programmes de winget n'y sont pas : ils servent sur place.
- Dossiers protégés : copie de la liste, reprise si le fichier est abîmé ; sans elle, la page le dit et donne la commande de secours au lieu de planter. Réglages de Windows : un fichier abîmé est mis de côté.
- Journal des mises à jour borné à 512 Ko ; l'installateur retire les fichiers que la nouvelle version n'utilise plus, et une publication ratée ne touche plus à l'installation en place.

## Fait (v1.10, 15/12/2026)

- Suggestions, demandées par Oceryon : une page pour les décisions que l'application ne peut pas prendre seule, et les trois premières sur l'Accueil. « Tout vérifier » garde les pannes. Constats : vieux téléchargements et installateurs déjà utilisés (liste à cocher, Corbeille), programmes et jeux Steam pas ouverts depuis six mois, dossiers qui ont pris plus de 1 Go et un cinquième depuis un relevé précédent, Bureau encombré, redémarrage attendu, démarrage chargé, nettoyage automatique absent, sauvegarde et point de restauration. Cinq au plus, sans note ni compteur ni notification ; réponses « Dans un mois », « Ne plus proposer » et « Garder » pour un seul programme.
- Un programme dont Windows ne connaît pas la dernière ouverture n'est jamais dit inutilisé ; un dossier de téléchargement qui contient un lien, un fichier en nuage ou un chemin exclu n'est pas proposé.
- Un fichier plus gros que la Corbeille n'y est plus envoyé (Suggestions, Espace disque).

## Fait (v1.9.1, 15/12/2026)

- Revue complète du code : 32 défauts corrigés, 45 essais ajoutés, dont 23 vérifiés en échec sur la v1.9.0. Surtout des garde-fous de suppression : dossiers qui contiennent un dossier personnel (broyeur, restes, `%TEMP%`), liens physiques, fichiers tout juste arrivés, exclusion d'un lecteur entier. Aussi : protection des dossiers qui ne laisse plus rien à moitié fait, panne de winget distinguée de « à jour », analyse d'un lecteur entier, désinstallation relançable.

## Fait (v1.9, 15/12/2026)

- « Tout vérifier » sur l'Accueil : santé des disques, place libre, matériel, mises à jour, nettoyage possible, entrées orphelines du démarrage et du registre. Trois niveaux (alerte, à regarder, bon), un bouton « Voir » vers la page concernée, aucune note ni compteur de « problèmes ». Rien n'est modifié ; l'échec d'une vérification n'arrête pas les autres.

## Fait (v1.8, 15/12/2026)

- Espace disque, onglet Photos proches : la même photo redimensionnée ou recompressée, par empreinte visuelle (dHash sur 256 bits), groupée autour de la meilleure définition, avec vignettes. Seuils mesurés sur 6 300 photos : 8 bits d'écart entre définitions différentes, 3 à définition égale (au-delà, ce sont des rafales). Deux heures de prise de vue différentes ne sont jamais rapprochées. Rien n'est coché d'avance.
- Dossiers protégés : case « Chiffrer » (EFS). La sauvegarde de la clé, avec mot de passe, est obligatoire et relue avant le premier chiffrement ; le cœur refuse de chiffrer sans elle. Retirer la protection déchiffre. Essai réel disponible mais non lancé (`HYGIE_ESSAI_EFS=1`), car il crée un certificat dans le profil.

## Fait (v1.7, 15/12/2026)

- Optimisation, volet Diagnostic : mémoire sous sa vitesse de vente (lue dans la référence des barrettes, car Windows ne donne que la vitesse standard) avec la marche à suivre dans le BIOS ; pilote graphique de plus de trois mois ; TRIM des SSD et date du dernier passage, relancé par `defrag /L` ; mode d'alimentation. Aucune note globale.
- Optimisation, volet Windows : publicités et suggestions, données de diagnostic, effets visuels, Assistant de stockage. L'état d'avant est écrit dans `reglages.json` avant toute modification ; décocher le remet, valeurs absentes comprises (testé sur tout le catalogue).
- Optimisation, volet Jeux : session de jeu (programmes choisis priés de se fermer, OneDrive, pause de Windows Update de 12 heures au plus, rétablissement) ; Mode Jeu, planification graphique accélérée, enregistrement de la Game Bar. Les programmes sont rouverts par le Bureau, donc sans droits administrateur.
- Nettoyage : caches web d'Epic Games, EA app et Ubisoft Connect ; cookies et connexion gardés.

## Fait (v1.6, 15/12/2026)

- Mises à jour, volet Logiciels : source de chaque paquet (winget ou Microsoft Store), logiciels suivis et mis à jour chaque semaine par une tâche planifiée, avec trace (`mises-a-jour.log`) et notification. Les applications empaquetées du Store se mettent à jour par le Store lui-même : un bouton ouvre sa page.
- Mises à jour, volet Pilotes : ceux que Windows Update propose, installés à la demande en administrateur après un point de restauration dont l'existence est vérifiée. Microprogrammes montrés mais non installables. Pilote graphique à part : version et date en service, alerte au-delà de trois mois, page officielle d'AMD, NVIDIA ou Intel.

## Fait (v1.5, 15/12/2026)

- Page Registre : entrées vers un fichier ou un type vérifiablement absent, par familles (App Paths, « Ouvrir avec », extensions, MUICache, programmes récents et compatibilité). Absence affirmée seulement sur un disque fixe présent, dans un dossier lisible, hors du dossier de Windows. Jamais les classes COM, les bibliothèques de types ni `HKLM\SYSTEM`. Sauvegarde .reg avant, restauration depuis l'Historique, testée à l'identique. Extensions décochées par défaut. Aucun score ni promesse de vitesse.
- Applications du Microsoft Store dans la page Programmes : liste, taille, désinstallation pour l'utilisateur courant (API de déploiement de Windows).
- Durée du démarrage et programmes lents, lus dans le journal Diagnostics-Performance de Windows (administrateur seulement).
- Désinstallation éprouvée pour de vrai par un faux programme jetable (`HYGIE_ESSAI_REEL=1`, puis `dotnet test`) : désinstallateur lancé, restes trouvés, retirés, clé restaurée.

## Fait (v1.4, 15/12/2026)

- Nom affiché « Hygie Cleaner » (fenêtre, menu Démarrer, notifications) ; le projet, l'exécutable et le dossier de données gardent « Hygie ».
- Thème clair ou sombre selon le réglage de Windows, suivi en direct (thème Fluent de WPF, couleurs d'Hygie dans `Theme.cs`).
- Page Historique : détail de chaque passage de nettoyage, recherche d'un fichier dans tous les journaux, sauvegardes .reg et .xml restaurables en un clic.
- Icône dans la zone de notification : ouvrir, lancer le nettoyage, dernier et prochain passage, alerte de disque presque plein. Options dans la page Réglages : démarrer avec Windows dans la zone, croix qui range au lieu de quitter. Une seule instance à la fois.
- Désinstallation : entrée dans « Applications installées », qui retire l'application, ses tâches, son raccourci et ses inscriptions ; données vers la Corbeille au choix. Refusée tant que des dossiers sont protégés.

## Fait (v1.3, 14/12/2026)

- Nettoyage planifié : bouton « Lancer maintenant » (par la tâche quand elle existe, sinon par l'exécutable) et notification Windows à la fin de chaque passage, réussi ou non. L'identifiant de notification est déclaré sous `HKCU\Software\Classes\AppUserModelId\Hygie`.

## Fait (v1.2, 14/12/2026)

- Page Mises à jour : lecture de `winget upgrade --include-unknown` (tableau à colonnes fixes, en-têtes localisés, identifiants tronqués signalés), mise à jour de la sélection paquet par paquet (`--id --exact --silent`), état de chacun.

## Fait (v1.1, 14/12/2026)

- Renommage en Hygie : projet, exécutable, dossier de données, tâche planifiée et raccourci ; reprise automatique d'une installation de NettoyeurPC (données, dossiers protégés, nettoyage planifié), testée.

## Fait (v1.0, 14/12/2026)

- Démarrage, suite : services tiers (automatique, manuel, désactivé, par l'API du gestionnaire de services) ; retrait des entrées orphelines après export .reg ou .xml.
- Programmes : inventaire des clés Uninstall, désinstallation par le désinstallateur du logiciel, recherche des restes (dossiers à son nom, clés Software, entrée orpheline) avec gardes, retrait vers la Corbeille et sauvegarde .reg.
- Confidentialité : documents récents, listes de raccourcis, historiques de la boîte Exécuter et de l'Explorateur ; historique et cookies des navigateurs Chromium, cookies et formulaires de Firefox, navigateur fermé obligatoire. Broyeur avec détection du SSD.
- Espace disque : dossiers les plus lourds avec descente, 100 plus gros fichiers, doublons (taille, puis début, puis SHA-256).
- Surveillance : processeur, mémoire, programmes actifs, santé des disques (Storage de Windows) ; nettoyage planifié hebdomadaire en mode silencieux ; historique de la place libérée.
- Dossiers protégés : mot de passe PBKDF2, masquage, verrou NTFS hérité, commande de secours. Chiffrement étudié et écarté : [docs/etude-chiffrement.md](docs/etude-chiffrement.md).
- Améliorations : page d'Accueil, exclusions du nettoyage, lanceurs des outils de Windows (point de restauration, Nettoyage de disque, DISM), script d'installation.

## À réaliser

Rien : tout ce que Oceryon a retenu le 14/12/2026 est fait (v1.4 à v1.9).

## Feuille de route initiale (réalisée)

1. Démarrage, suite : services tiers (type de démarrage automatique ou manuel, par l'API du gestionnaire de services) ; suppression des seules entrées orphelines ; impact mesuré sur la durée du démarrage, si une source fiable existe.
2. Programmes : liste des logiciels installés (clés Uninstall), désinstallation par leur propre désinstallateur, puis recherche des restes avec aperçu.
3. Confidentialité : historique, cookies, données de formulaire par navigateur ; documents récents, listes de raccourcis, historique de l'Exécuter ; broyeur de fichiers.
4. Espace disque : dossiers les plus lourds, plus gros fichiers, doublons par empreinte.
5. Surveillance : processus gourmands, températures, santé SMART des disques ; nettoyage planifié via le Planificateur de tâches.
6. Dossiers protégés (remplace Wise Folder Hider) : masquage et verrouillage par droits NTFS, mot de passe haché en PBKDF2. Limite à afficher dans l'interface : un administrateur peut lever un verrou NTFS, et le contenu reste lisible depuis un autre système. Pour une protection réelle, chiffrement du contenu (AES-256), à concevoir avec soin car une erreur y fait perdre les fichiers.

## Écarté volontairement

- Défragmenteur de registre : aucun gain mesurable sur Windows 10/11, risque de casser des applications ; Microsoft ne prend pas en charge ces outils. Le nettoyage du registre, écarté pour les mêmes raisons au départ, est passé dans les pistes à la demande de Oceryon (14/12/2026), avec les garde-fous qui y sont décrits.
- Défragmentation : inutile sur SSD, et Windows optimise seul les disques durs (« Défragmenter et optimiser les lecteurs »).
- « Boosters » de jeu et réglages réseau miracles (algorithme de Nagle, paramètres TCP), désactivation de services Windows en masse, « debloat » agressif : sans gain mesurable ou avec un risque de casse ; non proposés le 14/12/2026.
- Optimiseur de mémoire : vider la RAM force Windows à la recharger, ce qui ralentit.
- Vidage du dossier Prefetch : Windows s'en sert pour lancer les programmes plus vite.
- Windows.old et le magasin de composants (WinSxS) : confiés à `cleanmgr` et `DISM /StartComponentCleanup`, seuls sûrs, lancés depuis l'Accueil.
- Mots de passe enregistrés des navigateurs, données de formulaire Chromium (même fichier que les adresses et les cartes), historique de Firefox (même base que les favoris) : jamais proposés.
- Température du processeur : illisible sans pilote noyau ; non affichée plutôt qu'inventée.

## Broyeur de fichiers : limite à dire

Écraser un fichier avant de le supprimer est efficace sur disque dur, pas sur SSD : le contrôleur écrit ailleurs (répartition de l'usure) et l'ancien contenu reste dans des cellules inaccessibles. Sur SSD, la protection réelle est le chiffrement intégral du disque (BitLocker).
