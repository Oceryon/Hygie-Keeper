# Hygie Keeper

Outil de nettoyage et d'entretien de Windows 11, écrit sur mesure pour remplacer Wise Care 365, CCleaner et Wise Folder Hider. Code original : aucun logiciel existant n'a été décompilé ; les fonctions s'appuient sur les API Windows documentées.

Hygie, déesse grecque de la santé et de la propreté, a donné son nom à l'hygiène ; en anglais, « keeper » est celui qui garde et entretient. L'application s'affichait « Hygie Cleaner » jusqu'à la version 1.16, et s'est appelée NettoyeurPC jusqu'à sa version 1.0 : la version 1.1 reprend au premier lancement ses données (dossiers protégés compris) et son nettoyage planifié, et le script d'installation retire l'ancienne installation.

## Ce qu'il fait

- Accueil : « Tout vérifier » en un clic, sans rien modifier ; espace libre par lecteur, place libérée au fil des nettoyages, outils de Windows (point de restauration, Nettoyage de disque, DISM).
- Suggestions : ce que toi seul peux trancher, d'après ce qui est vu sur le PC (vieux téléchargements, programmes délaissés, dossiers qui grossissent, redémarrage, automatismes) ; cinq au plus, chacune se traite, se repousse d'un mois ou ne revient plus ; un conseil à la fois.
- Nettoyage : 30 catégories de fichiers temporaires et de caches, aperçu, confirmation, journal.
- Registre : entrées qui pointent vers un programme disparu, par familles, avec sauvegarde. Du rangement, pas de la vitesse.
- Démarrage : programmes, tâches et services tiers lancés avec Windows ; activation, désactivation, retrait des entrées orphelines avec sauvegarde.
- Programmes : taille, dernière ouverture et suggestion de désinstallation, avec sa raison ; désinstallation par le désinstallateur du logiciel, puis retrait prudent des restes (Corbeille, sauvegarde .reg) ; applications du Microsoft Store.
- Mises à jour : logiciels par winget, à la demande ou chaque semaine pour ceux que tu choisis ; pilotes proposés par Windows Update, avec point de restauration.
- Optimisation : diagnostic du matériel bridé, réglages de Windows réversibles un par un, session de jeu.
- Confidentialité : traces de Windows et des navigateurs ; jamais les mots de passe.
- Broyeur : destruction de fichiers, avec la limite des SSD dite à l'écran.
- Espace disque : dossiers les plus lourds, types de fichiers, plus gros fichiers, doublons par SHA-256, même photo en plusieurs définitions.
- Supervision : 44 veilleurs notent ce qui se passe et ce qui change sur le PC (ressources, démarrage, services, protections, caméra et micro, pannes, appareils, fichiers) ; chacun se coupe, se règle et notifie ou non. Un onglet montre en direct le processeur, la mémoire, les programmes actifs et la santé des disques.
- Historique : détail de chaque nettoyage, recherche d'un fichier supprimé, sauvegardes restaurables en un clic.
- Réglages : nettoyage planifié chaque semaine, exclusions, suivi détaillé, icône près de l'horloge, démarrage avec Windows, ouverture en administrateur, désinstallation.
- Dossiers protégés : masquage et verrou NTFS par mot de passe, chiffrement par Windows (EFS) en option ; limites dans [docs/etude-chiffrement.md](docs/etude-chiffrement.md).

## Installer

```powershell
powershell -NoProfile -File outils\installer.ps1
```

Publie l'application dans `C:\Program Files\Hygie` (Windows demande l'accord une fois), crée le raccourci du menu Démarrer et déclare l'application à Windows : elle se désinstalle depuis « Applications installées ». La même commande met à jour une installation (application quittée, icône de la zone de notification comprise).

## Ce que voit la supervision

Elle ne voit que pendant que l'application tourne, fenêtre ouverte ou rangée près de l'horloge. Au retour, elle compare avec ses derniers repères et signale ce qui a changé entre-temps.

Son journal reste dans `%LocalAppData%\Hygie\supervision`, 90 jours par défaut ; rien n'est envoyé. Elle ne regarde jamais, quel que soit le réglage : les touches frappées, le presse-papiers, l'image de l'écran, le titre des fenêtres, les sites visités, le contenu des fichiers. Elle signale, elle ne bloque rien : ce n'est pas un antivirus.

## Ouverture en administrateur

Installée, l'application s'ouvre en administrateur sans que Windows le demande à chaque fois. Cela se coupe dans les Réglages, et les mises à jour gardent ce choix.

Le principe : une tâche du Planificateur sans déclencheur, « Hygie - administrateur », créée avec l'accord donné à la première installation. Hygie lancée normalement lui demande de l'ouvrir, puis se retire. Les précautions :

- l'application est dans Program Files et la tâche n'est modifiable que par un administrateur : sinon, n'importe quel programme en ferait sa porte d'entrée ;
- la tâche ne laisse passer que trois demandes : ouvrir une page, se ranger dans la zone, attendre la fin d'une autre Hygie ;
- les dossiers, fichiers et sites ouverts depuis Hygie le sont par le Bureau, avec des droits ordinaires ; de même les mises à jour que winget refuse en administrateur, celles des logiciels installés pour ton seul compte.

Les passages hebdomadaires (nettoyage, mises à jour) prennent les mêmes droits que l'ouverture.

Ce que cela coûte : un logiciel malveillant déjà actif dans ta session peut viser un programme ouvert en administrateur plus facilement que la fenêtre d'accord de Windows. Un lecteur réseau monté dans l'Explorateur peut aussi être invisible d'Hygie.

## Développer

Prérequis : SDK .NET 10 (`winget install Microsoft.DotNet.SDK.10`).

```powershell
dotnet run --project src/Hygie.App
```

```powershell
dotnet test
```

Un essai désinstalle pour de vrai un faux programme inscrit dans le profil ; il ne tourne que si la variable `HYGIE_ESSAI_REEL` vaut 1.

`pwsh -NoProfile -File outils\lire-suivi.ps1` résume le suivi détaillé des sept derniers jours (`%LocalAppData%\Hygie\suivi`, réglable dans l'application) : erreurs, gels, lenteurs, mémoire. Il reste sur le PC ; relis-le avant de le joindre à un signalement, des noms de fichiers peuvent y figurer.

`pwsh -NoProfile -File outils\essai-clics.ps1` clique pour de vrai dans une fenêtre hors de l'écran, avec des données d'essai.

Pour essayer l'application sans toucher à ses vraies données, donner un autre dossier à la variable `HYGIE_DONNEES`. Pour voir toutes les pages d'un coup, en PNG, avec un rapport des erreurs de liaison :

```powershell
$env:HYGIE_DONNEES = "$env:TEMP\hygie-essai"; .\src\Hygie.App\bin\Release\net10.0-windows10.0.19041.0\Hygie.exe --captures "$env:TEMP\captures" --sombre
```

Compilée et lancée depuis le dépôt, l'application démarre sans droits administrateur. Les catégories système (Windows Update, Windows\Temp, vidages mémoire) sont alors grisées ; le bouton « Relancer en administrateur » les débloque.

## Organisation

- `src/Hygie.Coeur` : la logique, sans interface (catégories de nettoyage, parcours du disque, journal). Testable seule.
- `src/Hygie.App` : l'interface WPF (MVVM sans bibliothèque tierce).
- `tests/Hygie.Tests` : tests xUnit du cœur.
- `outils/installer.ps1` : publication et raccourci.
- `docs/` : études et choix de conception.
- `outils/icone` : source de l'icône. `dessiner.ps1` la trace en vectoriel avec WPF à chaque taille (à lancer avec `powershell.exe`, qui tourne en STA), `assembler.py` réunit les PNG en `.ico` sans bibliothèque.

## Règles de sûreté du nettoyage

Un nettoyeur qui se trompe détruit des données ; ces règles sont testées.

1. Jamais de traversée de jonction ni de lien symbolique (un lien dans %TEMP% vers Documents ne fait pas vider Documents).
2. Jamais de fichier « en nuage » OneDrive : supprimer l'espace réservé le supprimerait sur tous les appareils.
3. Jamais de forçage : un fichier verrouillé est laissé en place et compté comme ignoré.
4. Les fichiers récents (moins de 24 h dans les temporaires, 3 jours pour Windows Update) sont gardés.
5. Les dossiers racines sont conservés, seuls leurs sous-dossiers vides partent.
6. Rien n'est effacé sans aperçu ni confirmation ; chaque suppression est tracée dans `%LocalAppData%\Hygie\journaux\`.
7. Les chemins listés dans les exclusions ne sont jamais supprimés, vérifiés à l'analyse et de nouveau au nettoyage.
8. Ailleurs que dans le Nettoyage, rien n'est définitif sans le dire : Corbeille pour les fichiers, export .reg ou .xml avant toute suppression dans le registre ou le Planificateur (`%LocalAppData%\Hygie\sauvegardes\`). Seul le Broyeur détruit, après une confirmation qui le dit.
9. Le nettoyage planifié est plus prudent que le manuel : catégories cochées par défaut seulement, et toute catégorie dont un logiciel est ouvert est sautée.

10. Ce qui ne tient pas dans la Corbeille n'y est pas envoyé : Windows l'effacerait pour de bon.

Les erreurs imprévues sont détaillées dans `%LocalAppData%\Hygie\erreurs.log`.

La suite : [FEUILLE-DE-ROUTE.md](FEUILLE-DE-ROUTE.md).

## Licence

Hygie est un logiciel libre, distribué sous la licence publique générale GNU, version 3 ou toute version ultérieure (GPL-3.0-or-later). Chacun peut l'utiliser, l'étudier, le modifier et le redistribuer ; toute version modifiée redistribuée doit rester sous la même licence. Texte complet : [LICENSE](LICENSE).
