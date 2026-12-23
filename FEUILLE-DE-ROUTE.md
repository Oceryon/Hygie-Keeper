# Feuille de route

Ce qui est fait : [CHANGELOG.md](CHANGELOG.md).

## Pistes

Rien n'est promis, et rien n'est commencé.

- Certificat reconnu par Windows pour l'installateur : plus d'avertissement au premier lancement, mais un coût annuel.
- winget : la fiche est prête et essayée à chaque version. La proposer à Microsoft demande que l'auteur signe leur accord de contribution.
- Interface en anglais : les textes des pages sont prêts à être traduits, pas encore les phrases construites dans le code (`outils/textes.ps1` dit combien il en reste).

## Écarté volontairement

- Défragmenteur de registre : aucun gain mesurable sur Windows 10/11, risque de casser des applications ; Microsoft ne prend pas en charge ces outils. Le rangement des entrées orphelines, lui, existe, avec sauvegarde et sans promesse de vitesse.
- Défragmentation : inutile sur SSD, et Windows optimise seul les disques durs (« Défragmenter et optimiser les lecteurs »).
- « Boosters » de jeu et réglages réseau miracles (algorithme de Nagle, paramètres TCP), désactivation de services Windows en masse, « debloat » agressif : sans gain mesurable ou avec un risque de casse ; non proposés le 14/12/2026.
- Optimiseur de mémoire : vider la RAM force Windows à la recharger, ce qui ralentit.
- Vidage du dossier Prefetch : Windows s'en sert pour lancer les programmes plus vite.
- Windows.old et le magasin de composants (WinSxS) : confiés à `cleanmgr` et `DISM /StartComponentCleanup`, seuls sûrs, lancés depuis l'Accueil.
- Mots de passe enregistrés des navigateurs, données de formulaire Chromium (même fichier que les adresses et les cartes), historique de Firefox (même base que les favoris) : jamais proposés.
- Température du processeur : illisible sans pilote noyau ; non affichée plutôt qu'inventée.
- Note de « santé » ou total de « problèmes » : un chiffre inquiétant pousse à cliquer, il ne dit rien du PC.

## Broyeur de fichiers : limite à dire

Écraser un fichier avant de le supprimer est efficace sur disque dur, pas sur SSD : le contrôleur écrit ailleurs (répartition de l'usure) et l'ancien contenu reste dans des cellules inaccessibles. Sur SSD, la protection réelle est le chiffrement intégral du disque (BitLocker).
