# Feuille de route

## Fait (v0.1, 14/12/2026)

- Squelette : solution .NET 10, cœur séparé de l'interface, tests.
- Nettoyage du disque : 24 catégories (Windows, corbeille, navigateurs Chromium et Firefox, Discord, VS Code, Spotify, Steam, caches de shaders DirectX, AMD, NVIDIA), aperçu, confirmation, annulation, journal, relance en administrateur. Une catégorie n'apparaît que si le logiciel concerné est installé.

## Fait (v0.2, 14/12/2026)

- Démarrage : clés Run (utilisateur, machine, machine 32 bits), dossiers Démarrage (utilisateur et commun) et tâches planifiées lancées à l'ouverture de session ou au démarrage, hors tâches de Microsoft. Activation et désactivation par la clé `StartupApproved`, comme le Gestionnaire des tâches (rien n'est supprimé), ou par l'état de la tâche. Éditeur lu dans l'exécutable, entrées orphelines signalées, bouton vers l'emplacement du fichier.

## À faire, par ordre proposé

1. Démarrage, suite : services tiers (type de démarrage automatique ou manuel, par l'API du gestionnaire de services) ; suppression des seules entrées orphelines ; impact mesuré sur la durée du démarrage, si une source fiable existe.
2. Programmes : liste des logiciels installés (clés Uninstall), désinstallation par leur propre désinstallateur, puis recherche des restes avec aperçu.
3. Confidentialité : historique, cookies, données de formulaire par navigateur ; documents récents, listes de raccourcis, historique de l'Exécuter ; broyeur de fichiers.
4. Espace disque : dossiers les plus lourds, plus gros fichiers, doublons par empreinte.
5. Surveillance : processus gourmands, températures, santé SMART des disques ; nettoyage planifié via le Planificateur de tâches.
6. Dossiers protégés (remplace Wise Folder Hider) : masquage et verrouillage par droits NTFS, mot de passe haché en PBKDF2. Limite à afficher dans l'interface : un administrateur peut lever un verrou NTFS, et le contenu reste lisible depuis un autre système. Pour une protection réelle, chiffrement du contenu (AES-256), à concevoir avec soin car une erreur y fait perdre les fichiers.

## Écarté volontairement

- Nettoyeur et défragmenteur de registre : aucun gain mesurable sur Windows 10/11, risque de casser des applications ; Microsoft ne prend pas en charge ces outils.
- Défragmentation : inutile sur SSD, et Windows optimise seul les disques durs (« Défragmenter et optimiser les lecteurs »).
- Optimiseur de mémoire : vider la RAM force Windows à la recharger, ce qui ralentit.
- Vidage du dossier Prefetch : Windows s'en sert pour lancer les programmes plus vite.
- Windows.old et le magasin de composants (WinSxS) : à confier à `cleanmgr` et `DISM /StartComponentCleanup`, seuls sûrs ; un lancement depuis l'application est envisageable.

## Broyeur de fichiers : limite à dire

Écraser un fichier avant de le supprimer est efficace sur disque dur, pas sur SSD : le contrôleur écrit ailleurs (répartition de l'usure) et l'ancien contenu reste dans des cellules inaccessibles. Sur SSD, la protection réelle est le chiffrement intégral du disque (BitLocker).
