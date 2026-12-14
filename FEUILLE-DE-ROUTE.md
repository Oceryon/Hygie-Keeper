# Feuille de route

## Fait (v0.1, 14/12/2026)

- Squelette : solution .NET 10, cœur séparé de l'interface, tests.
- Nettoyage du disque : 24 catégories (Windows, corbeille, navigateurs Chromium et Firefox, Discord, VS Code, Spotify, Steam, caches de shaders DirectX, AMD, NVIDIA), aperçu, confirmation, annulation, journal, relance en administrateur. Une catégorie n'apparaît que si le logiciel concerné est installé.

## Fait (v0.2, 14/12/2026)

- Démarrage : clés Run (utilisateur, machine, machine 32 bits), dossiers Démarrage (utilisateur et commun) et tâches planifiées lancées à l'ouverture de session ou au démarrage, hors tâches de Microsoft. Activation et désactivation par la clé `StartupApproved`, comme le Gestionnaire des tâches (rien n'est supprimé), ou par l'état de la tâche. Éditeur lu dans l'exécutable, entrées orphelines signalées, bouton vers l'emplacement du fichier.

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

## À réaliser (retenu par Oceryon le 14/12/2026)

Toutes les propositions soumises le 14/12/2026 ont été acceptées, une par une. Les entrées détaillées plus bas (registre, zone de notification, EFS, Store, impact au démarrage) en font partie.

Page Mises à jour en deux volets (demandé par Oceryon le 14/12/2026) :

- Applications : la page actuelle (winget, v1.2), complétée par les applications du Microsoft Store que winget connaît (source `msstore`) et par les mises à jour planifiées déjà retenues.
- Pilotes : ceux que Windows Update propose sans les avoir installés, lus par l'agent Windows Update (objet COM `Microsoft.Update.Session`, recherche `IsInstalled=0 and Type='Driver'`), installés à la demande avec les droits administrateur et un point de restauration avant. Le pilote graphique à part : Windows Update ne propose souvent qu'une version ancienne du pilote AMD ; Hygie affiche la version et la date en service et renvoie à la page officielle d'AMD, sans rien télécharger d'un site tiers. Jamais de « mise à jour de pilotes » tirée d'une base non officielle, ni de pilote de carte mère ou de BIOS : ceux-là se font chez le fabricant.

Optimisations retenues le 14/12/2026 (toutes acceptées), chaque réglage réversible depuis Hygie :

- Diagnostic : mémoire sous sa vitesse nominale (profil XMP/EXPO désactivé, repéré par la référence des barrettes ; constaté sur le poste : Corsair CMK32GX4M2E3200C16, 3200 MT/s prévus, 2133 en service), avec la marche à suivre dans le BIOS ; date du pilote graphique, alerte au-delà de trois mois ; TRIM des SSD vérifié et relancé à la demande ; mode d'alimentation affiché et modifiable.
- Windows : moins de publicités et de suggestions (menu Démarrer, écran de verrouillage, Explorateur, Bing dans la recherche) ; télémétrie au minimum autorisé ; effets visuels allégés ; réglage de l'Assistant de stockage.
- Jeux : profil « session de jeu » (pause de OneDrive et des mises à jour Windows, fermeture des programmes de fond choisis, rétablissement en fin de session) ; planification GPU accélérée par le matériel et Mode Jeu ; enregistrement en arrière-plan de la Xbox Game Bar désactivable ; caches web d'Epic Games, EA app et Ubisoft Connect dans le Nettoyage.

- Nom affiché « Hygie Cleaner » dans la fenêtre, le menu Démarrer et les notifications (le projet, l'exécutable et le dossier de données gardent « Hygie »).
- Test réel de la désinstallation : faux programme jetable inscrit dans le profil, désinstallé par Hygie, restes retirés et vérifiés.
- Restauration des sauvegardes depuis l'application : liste des .reg et .xml de `%LocalAppData%\Hygie\sauvegardes\`, restauration en un clic. À faire avant le nettoyage du registre.
- Désinstallation propre d'Hygie : entrée dans « Applications installées » de Windows, qui retire l'application, sa tâche planifiée, son identifiant de notification (`HKCU\Software\Classes\AppUserModelId\Hygie`) et, au choix, ses données.
- Quasi-doublons de photos dans l'Espace disque : empreinte visuelle (dHash), meilleure définition gardée.
- « Tout vérifier » sur l'Accueil : nettoyage possible, entrées orphelines, mises à jour en attente, santé des disques, puis une liste d'actions.
- Thème sombre qui suit le réglage de Windows.
- Journal des passages consultable dans l'application (historique et détail de chaque journal).
- Mises à jour winget planifiées : chaque semaine, pour une liste de logiciels choisis, avec notification.
- Nettoyage du registre (demandé par Oceryon le 14/12/2026, après avoir été écarté au départ : voir « Écarté volontairement »). Le gain de performance reste nul sur Windows 10/11 ; l'intérêt est l'ordre, retirer ce qui pointe vers rien. Garde-fous à tenir : seulement des entrées dont la cible est vérifiablement absente (fichier, dossier ou clé), par familles nommées (extensions de fichiers sans programme associé, chemins d'applications `App Paths`, listes récentes et MUICache vers des fichiers disparus, entrées de désinstallation et de démarrage orphelines, déjà couvertes ailleurs) ; jamais les classes COM ni les bibliothèques de types en masse, jamais `HKLM\SYSTEM` ; aperçu coché par famille, sauvegarde .reg avant toute suppression et restauration en un clic depuis l'application ; aucun « score » ni promesse de vitesse.
- Icône dans la zone de notification de la barre des tâches, en bas à droite (demandé par Oceryon le 14/12/2026) : Hygie y reste disponible fenêtre fermée. Menu au clic droit : ouvrir, lancer le nettoyage, état du dernier passage et du prochain ; option pour démarrer avec Windows directement dans la zone, et pour que la croix de la fenêtre l'y range au lieu de quitter. Une seule instance à la fois (un second lancement rouvre la fenêtre existante). Les notifications de fin de nettoyage existent déjà (v1.3) ; l'icône pourrait signaler un disque presque plein. Voie technique : `NotifyIcon` de Windows Forms, disponible dans .NET sans paquet tiers.
- Option « chiffrer avec EFS » dans les Dossiers protégés, avec export du certificat dès la première utilisation (voir l'étude).
- Applications du Microsoft Store (MSIX) dans la page Programmes.
- Impact de chaque programme sur la durée du démarrage, si une source fiable existe (journal Diagnostics-Performance, lisible seulement en administrateur).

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
