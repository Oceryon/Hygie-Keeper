# Architecture

.NET 10, WPF, aucune bibliothèque tierce dans l'interface. Windows 11 seulement.

| Dossier | Contenu |
|---|---|
| `src/Hygie.Coeur` | Toute la logique, sans interface ; se teste seule |
| `src/Hygie.App` | Fenêtre WPF, modèles de vues, zone de notification, modes sans fenêtre |
| `src/Hygie.Lanceur` | Petit programme natif qui ouvre Hygie en administrateur, sans variables piégées ; à l'installation, c'est lui que Windows autorise, puis il vérifie et lance l'installateur (`Relais.cs`) |
| `src/Hygie.Installateur` | L'installateur à télécharger |
| `tests/Hygie.Tests` | Essais xUnit du cœur, et contrôles des fichiers de vues |
| `outils` | Installation, essais par clics et sur un Windows jetable, fiche winget, publication, lecture du suivi, relevé des textes à traduire, dessin de l'icône et de la page GitHub |
| `.github` | Essais automatiques et formulaires de tickets |
| `docs` | Guide, cette page, étude du chiffrement, images |

## Le cœur

Un dossier par sujet : `Nettoyage`, `Registre`, `Espace`, `Demarrage`, `Programmes`, `Pilotes`, `Optimisation`, `Suggestions`, `Supervision`, `Surveillance`, `Confidentialite`, `Protection`, `Securite`, `Sauvegarde`, `Telephone`, `Depannage`, `Developpement`, `Entretien`. `Systeme` réunit ce que tous partagent :

- `Produit` : nom, version, dossier des données (déplaçable par `HYGIE_DONNEES`).
- `Preferences` : un fichier JSON. `Preferences.Modifier` relit, change et réécrit sous verrou, entre fils et entre processus. Ne jamais écrire le fichier autrement.
- `Corbeille` et `Sauvegardes` : les deux façons de rendre un retrait réversible.
- `Lancement.Ouvrir` : tout ce qu'Hygie ouvre passe par là, pour que l'administrateur ne se transmette pas.
- `CheminReel` et `DossierDonnees` : où mène vraiment un fichier ouvert, et l'écriture dans les dossiers d'Hygie. Tout ce qui écrit ou supprime passe par là.
- `Suivi` : journal détaillé, sans nom de fichier pour le Broyeur et les Dossiers protégés.
- `Mots` et `FormatTaille` : nombres accordés et tailles lisibles.
- `Langue`, `Traducteur` et `Parler` : les autres langues, voir plus bas.

### Catégorie de nettoyage

`ICategorieNettoyage` (dans `Nettoyage/Modele.cs`) analyse puis nettoie. Pour des fichiers dans des dossiers connus, une ligne de `CatalogueNettoyage` suffit, avec `CategorieDossiers` : elle apporte les règles de sûreté (liens, fichiers en nuage, âge, exclusions). Une catégorie dont le logiciel n'est pas installé ne s'affiche pas.

### Veilleur de supervision

Un `Veilleur` décrit (nom, groupe, période, seuil), une `Sonde` observe et rend des `Vu`. `Superviseur` fait le tour de tous sur un seul fil en basse priorité, et espace ceux qui échouent. Les sondes toutes faites couvrent la plupart des besoins :

| Sonde | Pour |
|---|---|
| `SondeEtat` | Dire ce qui change entre deux relevés |
| `SondeNouveaute` | Dire ce qu'on n'avait jamais vu, après une période d'apprentissage |
| `SondeDepassement` | Un seuil dépassé pendant un certain temps |
| `SondeQuota` | Une quantité cumulée sur une période |
| `SondeJournal` | Un journal de Windows |
| `SondeDossiers` | Ce qui bouge dans un dossier |

`SondeEtat` peut se souvenir (`seSouvenir`) : ce qui part et revient à l'identique devient « de retour » au lieu de « nouveau ». Un travail long ne bloque pas le tour : `SondeGonflement` pèse les dossiers à côté et rend son avis au passage suivant.

`SondeCoupures` et `SondeAntenne` (dans `SondesReseau.cs`) suivent la connexion. La première lit le journal NCSI de Windows par `JournalConnexions`, la seconde interroge l'antenne par `AntenneStarlink` : du gRPC minimal, lu champ par champ avec `Protobuf`, sans bibliothèque. Les numéros de champs viennent de l'antenne, qui se décrit elle-même ; s'ils changent, ces deux veilleurs se taisent. `FilDesCoupures` reconnaît les coupures, au fil de l'eau comme dans un an de journal ; `HistoriqueConnexion` les garde dans `connexion.jsonl`. `HYGIE_RESEAU=1` rejoue la journée du poste dans les essais. Un veilleur qui n'a rien à surveiller sur ce PC (`Utile`) tourne sans se montrer.

### Désinstaller

`InventaireProgrammes.DesinstallerAsync` suit le désinstallateur et ceux qu'il lance (`SuiteDeProcessus`), puis croit la liste de Windows, pas le code de sortie. `RechercheRestes` trouve ce qui reste, services et tâches compris (`LanceursDisparus`) ; `RetraitDossier` part d'un dossier choisi à la main, avec les mêmes garde-fous. `ExtensionsNavigateur` lit les réglages des profils et n'y écrit jamais : le navigateur les signe. `ProgrammesAPart` ajoute à la page, et à elle seule, les paquets que leur éditeur signe lui-même ; `Occupation` pèse un programme, chaque fichier compté dans le dossier nommé le plus profond.

### Sécurité

`BaseFailles` télécharge les fichiers annuels du NIST et la liste de la CISA, les lit élément par élément (un an pèse des centaines de mégaoctets une fois déplié) et garde moins d'un mégaoctet : une faille par ligne, avec ses plages de versions. `Cibles` relie un programme installé à son nom dans la base ; une ligne de sa table suffit pour un logiciel que le rapprochement automatique manque. `ExamenFailles` compare. `ProtectionsWindows`, `ReglagesDefender`, `PointsFaibles` et `AttaquesBloquees` lisent l'état de Windows. `ARecognaitre` réunit ce qui agit tout seul sans que Windows sache l'attribuer, et `Signatures` dit qui a signé un fichier, sans réseau ; chaque `Inconnu` a une clé, à laquelle répond « Je connais ». Les réglages réversibles sont dans `Optimisation/Reglages.cs`, groupe « Sécurité ».

### Sauvegarde

`CopieSauvegarde` copie dans un seul sens et met de côté les versions d'avant ; `PassageSauvegarde` la lance depuis le Planificateur, vers un ou deux endroits. `Volumes` reconnaît un disque à son identifiant, pas à sa lettre, et un dossier du réseau à son chemin complet. `CarnetPc` écrit « Carnet du PC.json » à la racine de la sauvegarde ; à la relecture, il est traité comme un fichier que n'importe qui a pu modifier. `RepriseFichiers` rend tout sans rien remplacer, `EssaiRestauration` cinq fichiers pour voir.

### Lenteur et capteurs

`Surveillance/Lenteur.cs` prend trente secondes de mesures (`ObservationLenteur`), puis en tire des causes : la seconde moitié est une fonction pure, donc essayée sans PC lent. `Securite/QuiRegarde.cs` lit le registre des accès que Windows tient pour ses propres Paramètres.

### Suggestion, réglage, vérification

- `Suggestions/Examen.cs` : une méthode par constat, qui rend des `Suggestion`.
- `Optimisation/Reglages.cs` : un `Reglage` liste ses valeurs de registre ; l'état d'avant est écrit avant toute modification.
- `Systeme/VerificationGenerale.cs` : les points de « Tout vérifier ». L'échec de l'un n'arrête pas les autres.

### Rapport, avant / après, famille, rangement

- `Supervision/RapportMois.cs` : une fonction pure, des relevés du mois vers une page. Une seule chose à faire, jamais une liste.
- `Supervision/AvantApres.cs` : neuf lecteurs, chacun une clé et une valeur par chose. Un lecteur que Windows refuse ne se compare pas, au lieu de faire croire que tout a disparu.
- `Sauvegarde/PcDeLaFamille.cs` : le résumé d'un PC dans un dossier partagé. Ce qui s'y lit a pu être écrit par n'importe qui : sujets connus seulement, tailles bornées, et c'est ce PC-ci qui juge.
- `Espace/Rangement.cs` : le carnet s'écrit une première fois avant tout déplacement, pour qu'un disque plein se découvre là, puis au fil du rangement. En défaisant, il n'est pas cru : rien ne sort des dossiers qu'Hygie range.
- `Surveillance/LieuPanne.cs` : la box n'est mise en cause que si elle a déjà répondu un jour où tout allait bien.

### Dépannage, disques, téléphone, clé de secours

- `Depannage/` : `Constats` demande à Windows, `Jugement` en tire un `Verdict` sans rien demander d'autre, donc essayé sans panne. L'ordre des contrôles compte : le premier en défaut est nommé. Un service ne se relance que s'il est dans la liste écrite dans le code.
- `Entretien/EpreuveDisque.cs` : chaque bloc écrit dépend de sa place, pour qu'une clé qui réécrit sur elle-même se trahisse. La lecture se passe de la mémoire de Windows, qui rendrait ce qu'on vient d'écrire. Le dossier d'essai part même si l'on arrête.
- `Telephone/` : un téléphone n'a pas de lettre, il ne se lit que par l'Explorateur, sur un fil à lui (`FilExplorateur`). `IElement` permet d'essayer sans téléphone. `telephone.txt` retient ce qui est passé, par taille, date et nom.
- `Sauvegarde/CleDeSecours.cs` : la clé ne vit que le temps d'aller de Windows au fichier choisi. Seul son identifiant se garde, jamais elle.
- `Sauvegarde/EnLigne.cs` : un fichier resté en ligne se reconnaît à ses attributs, sans l'ouvrir : l'ouvrir le ferait revenir.
- `Entretien/Cession.cs` : une fonction pure, de l'état du PC vers les étapes.

### Arnaque, matériel d'occasion, demande d'aide, affichage simple

- `Securite/Arnaque.cs` : `Gestes` met les gestes dans l'ordre d'après ce qui est coché, `Examiner` lit ce qui est arrivé depuis une date, `Rediger` le dit. L'ordre est essayé : la banque d'abord, couper avant de nettoyer, nettoyer avant de changer les mots de passe.
- `Programmes/NotificationsSites.cs` : lit les réglages des navigateurs, jamais leur historique. Le droit se retire dans le navigateur, qui réécrirait son fichier.
- `Sauvegarde/HorsDesDossiers.cs` : la liste des lieux connus, à compléter là. À la restitution, un dossier venu d'AppData va dans Documents, « Repris de … » : réécrire dans AppData ouvrirait la porte à un disque trafiqué. Le Lisez-moi du disque dit d'où vient chaque dossier.
- `Entretien/ExamenMateriel.cs`, `ClavierEssai.cs`, `SonsEssai.cs` : les touches se suivent par leur code physique, donc dans toutes les langues de clavier.
- `Depannage/DossierAide.cs` : `Nettoyer` passe après la traduction, sur le texte que l'utilisateur verra.
- `SimpleVM` ne remplace aucune page : il se pose devant l'Accueil, qui continue de vérifier et de se tenir à jour.

### Développement, fichier perdu, version de Windows, aide et papiers

- `Developpement/Projets.cs` : un dossier ne se propose qu'avec, à côté, le fichier qui le refait. `EtatGit` écarte un dépôt dont la configuration nomme des commandes, et ne tourne jamais en administrateur.
- `Sauvegarde/FichierPerdu.cs` : tous les lieux, une seule recherche. L'endroit d'origine se lit dans des fichiers que n'importe quel programme peut écrire : `Destination` n'ouvre ni Windows ni les programmes.
- `Entretien/VersionWindows.cs` : l'état d'avant est dans `avant-windows.json`. Les services et tâches que Windows s'ajoute n'y sont pas, ils noieraient le reste.
- `Sauvegarde/AideFamille.cs` : le dossier `Aide` du dossier partagé ne porte que des noms de gestes. Les phrases et les liens sont dans le code.
- `Sauvegarde/PapiersPc.cs` : `fiche.json` à côté des papiers, un dossier par objet. Seuls des documents y entrent, jamais ce qui s'exécute.
- `Systeme/Entreprise.cs` : un PC géré, et les réglages qu'une stratégie tient. Toujours faux sur un PC personnel, où une stratégie vient d'un outil et peut se défaire.

### Depuis quand, sans rien jeter, fichiers abîmés et appareils

- `Depannage/DepuisQuand.cs` : réunit ce que Windows note déjà (Kernel-PnP, MsiInstaller, Windows Update, inscriptions des logiciels) et les journaux d'Hygie. Windows reconfigure les mêmes pilotes à chaque allumage : seul un changement de version compte.
- `Demarrage/Allumages.cs` : des médianes, au moins quatre allumages de chaque côté et un écart net. Sinon, la page ne dit rien.
- `Espace/Compression.cs` : WOF, fichier par fichier, par une poignée déjà ouverte. L'estimation serre deux cents morceaux avec Deflate, d'où « environ ».
- `Espace/MisDeCote.cs` : copie sous un nom provisoire, SHA-256 des deux côtés, puis le nom définitif. L'original ne part que par la Corbeille, et seulement s'il n'a pas changé entre-temps. Un lien ou un fichier en ligne arrête tout : la copie serait incomplète.
- `Sauvegarde/FichiersAbimes.cs` : un lecteur de structure par format. Dans le doute, le fichier est réputé sain ; un contenu connu sous une mauvaise extension aussi.
- `Reseau/Appareils.cs` : la box se reconnaît à l'adresse de sa carte, deux maisons ayant souvent les mêmes adresses IP. Pas de base de fabricants : elle vieillirait dans le code.

### Fichier qui résiste, disque à vider, avant d'envoyer, texte écrit et favoris

- `Depannage/FichierQuiResiste.cs` : le gestionnaire de redémarrage de Windows dit qui tient un fichier. Le genre du fichier se lit dans ses premiers octets. Fermer un programme, c'est lui envoyer la demande de sa croix, à lui seul : numéro et heure de départ doivent concorder.
- `Systeme/CheminReel.cs` : `Exact` évite que Windows corrige un nom qui finit par un point ou un espace, ce qui mènerait à un autre fichier.
- `Espace/DisqueAVider.cs` : taille d'abord, contenu ensuite. Au-delà de 4 Mo, huit morceaux suffisent si les dates concordent, sinon tout est lu. Ce qui ne se laisse pas lire est annoncé, jamais compté comme retrouvé.
- `Confidentialite/AvantDEnvoyer.cs` : un lecteur par format, sans décompresser l'image, donc sans perte. La copie est relue ; dans une photo HEIC ou une vidéo, les informations sont effacées sur place pour ne déplacer aucune adresse.
- `Sauvegarde/TexteEcrit.cs` : lecture de caractères de Windows (`Windows.Media.Ocr`), textes gardés en mémoire le temps de la page, jamais sur le disque.
- `Sauvegarde/Favoris.cs` : le fichier `Bookmarks` des navigateurs Chromium, la copie quotidienne de Firefox. Douze états par navigateur, un nouveau seulement quand quelque chose a changé.
- `Systeme/OngletsReplies.cs` : la règle ; `OngletsRepliables`, dans l'application, l'affichage. Le premier onglet et ceux qui portent un nombre ne se rangent jamais.

### Grand changement, secours, préparer un fichier, photos par date, changer de disque et Wi-Fi

- `Sauvegarde/GrandChangement.cs` : lit le plan de copie, pas le disque. Un fichier retrouvé ailleurs avec le même nom et la même taille n'est pas perdu, il est rangé. Deux seuils à la fois, un nombre et une part, pour qu'un petit ménage passe sans question.
- `Sauvegarde/Secours.cs` : `reagentc /info` pour la réparation, l'étiquette et les fichiers d'une clé pour la reconnaître, la touche de démarrage selon la marque. La fiche est une liste de phrases ; `Impression.cs`, dans l'application, en fait une page.
- `Fichiers/PreparerFichier.cs` : les décodeurs de Windows (`Windows.Graphics.Imaging`, `Windows.Data.Pdf`). Le PDF s'écrit à la main, une image JPEG par page, puis se rouvre pour compter ses pages.
- `Espace/PhotosParDate.cs` : la date de la photo, sinon celle du nom, sinon rien de coché. `CarnetDeRangement.cs` déplace et sait défaire.
- `Systeme/DossiersConnus.cs` et `Espace/DossiersDeplaces.cs` : `SHSetKnownFolderPath`, appelé après la copie et la relecture. Si Windows refuse, la copie est retirée et rien n'a bougé.
- `Reseau/SignalWiFi.cs` : `wlanapi`, lu octet par octet, chaque taille vérifiée. `WiFiParPiece.cs` en tire des conseils sans jamais nommer un réseau voisin.

Pour revoir l'alerte de la sauvegarde avec des données inventées : `Hygie.exe --captures … --demo --arret`, ou `--otage`.

### Les langues

Hygie pense, garde et journalise en français, et traduit au moment d'afficher. Le code écrit une phrase française finie, `$"{Mots.Nombre(n, "fichier")} dans {dossier}"` ; `Langue.T` retrouve dans `Langues/en.json` le modèle « {0} dans {1} », et traduit ce qui remplit les trous. Aucun code n'a donc à connaître la langue, et aucune clé, aucun lien, aucun fichier n'en dépend.

- `Traducteur` cherche dans l'ordre : la phrase exacte, une valeur (date, taille, nombre), un modèle à trous, plusieurs phrases à la suite, une énumération. Plusieurs lectures sont souvent possibles ; il garde celle qui laisse le moins de français. Une phrase dont il ne connaît que deux mots reste entière en français.
- `{app:T '…'}` pour un texte de page, `{app:Lu Propriete}` pour une valeur affichée ; avec `Propre=True`, le nom d'un dossier ou d'un programme garde sa langue. `app:Choix.Par` fait de même pour une liste déroulante.
- `Langue.T` ne s'appelle qu'aux portes de l'affichage : dialogue, notification, presse-papiers, dessin.
- `outils/textes.ps1` relève tout ce que le code peut écrire et dit ce que l'anglais ou l'espagnol ne connaissent pas. `Hygie.exe --captures … --langue en` écrit `manquants.txt`, ce qui est apparu à l'écran sans être traduit, en tout ou en partie.
- Une langue de plus : un fichier dans `Langues`, une ligne dans `Langue.Offertes`, ses nombres, ses dates et ses mots de liaison dans `Parler.cs`, les noms de la démonstration.
- L'installateur a ses propres phrases, les langues côte à côte (`Dit.cs`).

## L'application

`FenetrePrincipaleVM` liste les pages ; chacune dérive de `Section`, qui porte titre, icône, onglets, commande de relecture et ce que la recherche peut y trouver. `App.xaml` associe chaque modèle à sa vue par un `DataTemplate`. `Sections.cs` dresse la liste du menu.

Une `PageReunie` rassemble plusieurs sections sous une rangée d'onglets : « Vie privée » réunit quatre pages qui s'ignorent. Un lien nomme une page, un onglet ou les deux (« Programmes › Démarrage ») ; un essai vérifie que chaque lien écrit dans le code mène quelque part.

- `Mvvm.cs` : le socle (`ObservableObject`, `Commande`, `CommandeAsynchrone`, convertisseurs).
- `Theme.cs` : toutes les couleurs, en clair et en sombre. Une vue n'écrit jamais une couleur : un essai le vérifie.
- `Styles.xaml` : boutons, cartes, onglets, tableaux. Une vue emploie ces styles au lieu de régler ses propres marges.
- `TailleTexte.cs` : l'affichage agrandi, dans la limite de ce qui tient dans la fenêtre.
- `Choix.cs`, `LuExtension.cs`, `TExtension.cs` : ce qui s'affiche, dans la langue choisie.
- `ControleAcces.cs` : ce qu'un lecteur d'écran et la touche Tab trouvent sur chaque page.
- `Dessins/` : carte du disque et courbes.
- `Ronde.cs` : le superviseur vivant, les notifications et le nombre d'événements à voir.

Modes sans fenêtre, par argument : nettoyage et mises à jour planifiés, inscription, désinstallation, zone de notification. `App.xaml.cs` les aiguille.

La fenêtre est dessinée par le processeur (`RenderMode.SoftwareOnly`, dans `App.xaml.cs`) : la carte graphique y coûterait 60 Mo de pilote, gardés même fenêtre fermée, sans rien gagner sur des pages immobiles. `HYGIE_MESURES=1` mesure la pesée des dossiers et relit l'historique de connexion du poste.

## Installer et mettre à jour

`src/Hygie.Installateur` est en .NET Framework 4.8, présent sur tout Windows 11 : il doit s'ouvrir là où .NET 10 manque. Il porte l'application en archive et ne demande l'administrateur que pour la copie. `Pose.cs` échange les dossiers d'un seul geste ; tout le reste (raccourci, « Applications installées », tâches) est fait par `Hygie.exe --inscrire`.

`MiseAJourHygie` cherche, vérifie et télécharge ; `VeilleVersion` s'en sert une fois par jour et lance l'installateur avec `--mise-a-jour`, suivi de ce qu'Hygie doit recevoir en se rouvrant. Sans clic, c'est `--silencieux --rouvrir` ; `VersionTentee`, dans les préférences, empêche une version qui échoue de se retenter à chaque ouverture.

## Données

Tout est dans `%LocalAppData%\Hygie` : `preferences.json`, `exclusions.txt`, `journaux`, `sauvegardes`, `supervision`, `connexion.jsonl`, `telephone.txt`, `avant-windows.json`, `releves.json`, `securite`, `suivi`, `erreurs.log`. Un fichier abîmé est mis de côté et n'empêche pas l'application de s'ouvrir.
