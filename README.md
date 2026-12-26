<p align="center">
  <img src="docs/images/banniere.webp" alt="Hygie Keeper : nettoyer, ranger et surveiller Windows 11, sans rien supprimer dans ton dos. Gratuite et libre, sans compte, ni statistiques, ni publicité." width="100%">
</p>

<p align="center">
  <a href="https://github.com/Oceryon/Hygie-Keeper/releases/latest"><img src="https://img.shields.io/github/v/release/Oceryon/Hygie-Keeper?style=for-the-badge&label=T%C3%A9l%C3%A9charger&color=2563EB&labelColor=101A33" alt="Télécharger la dernière version"></a>
  <a href="https://github.com/Oceryon/Hygie-Keeper/actions/workflows/essais.yml"><img src="https://img.shields.io/github/actions/workflow/status/Oceryon/Hygie-Keeper/essais.yml?branch=main&style=for-the-badge&label=Essais&labelColor=101A33" alt="État des essais automatiques"></a>
  <img src="https://img.shields.io/badge/Windows%2011-64%20bits-2563EB?style=for-the-badge&labelColor=101A33" alt="Windows 11, 64 bits">
  <a href="LICENSE"><img src="https://img.shields.io/badge/Licence-GPL%203-2563EB?style=for-the-badge&labelColor=101A33" alt="Licence GPL 3"></a>
</p>

<p align="center"><b>Français</b> &nbsp;·&nbsp; <a href="README.en.md">English</a></p>

<p align="center">
  <a href="#ce-quelle-fait">Ce qu'elle fait</a> &nbsp;·&nbsp;
  <a href="#ce-quelle-refuse-de-faire">Ce qu'elle refuse</a> &nbsp;·&nbsp;
  <a href="#installer">Installer</a> &nbsp;·&nbsp;
  <a href="docs/guide.md">Guide</a> &nbsp;·&nbsp;
  <a href="SECURITY.md">Sûreté</a> &nbsp;·&nbsp;
  <a href="CHANGELOG.md">Nouveautés</a>
</p>

Hygie réunit dans une seule application ce qu'on demande d'habitude à quatre ou cinq : nettoyeur, désinstallateur, analyse du disque, mises à jour des logiciels, sauvegarde des fichiers, surveillance du système. En français, en anglais et en espagnol.

<table>
<tr>
<td width="33%" valign="top"><b>Rien ne part sans ton accord</b><br><br>Aperçu, confirmation, journal. La Corbeille ou une sauvegarde partout où un retour en arrière a un sens.</td>
<td width="33%" valign="top"><b>Rien de ton PC n'est envoyé</b><br><br>Pas de compte, pas de statistiques, pas de publicité. <a href="SECURITY.md#vie-privée">Chaque connexion est listée</a>, avec sa raison.</td>
<td width="33%" valign="top"><b>Pas de chiffre pour faire peur</b><br><br>Ni note, ni « 1 247 problèmes trouvés ». Une entrée de registre orpheline n'est pas une panne, et Hygie le dit.</td>
</tr>
</table>

<p align="center">
  <img src="docs/images/tour.webp" alt="Tour animé des pages Accueil, Espace disque, Programmes, Sécurité, Supervision, Vie privée et Sauvegarde" width="820">
  <br><sub>Les images montrent un PC inventé.</sub>
</p>

## Ce qu'elle fait

<table>
<tr>
<td width="42%" valign="middle">
<h3>Retrouver le fichier d'hier</h3>
Tes dossiers copiés sur un autre disque, tenus à jour tout seuls. Un fichier effacé ou abîmé se cherche par son nom, et chacune de ses versions peut revenir. La version actuelle n'est jamais écrasée. Sans sauvegarde, Hygie cherche aussi dans la Corbeille et dans ce que Windows et Word ont gardé.<br><br>
Et le jour où le PC meurt : sur le suivant, Hygie remet les logiciels que tu coches, tes réglages et tes fichiers.
</td>
<td width="58%"><img src="docs/images/vue-retrouver.webp" alt="Page Sauvegarde, onglet Retrouver : cinq fichiers et leurs versions"></td>
</tr>
</table>

<table>
<tr>
<td width="58%"><img src="docs/images/vue-plantages.webp" alt="Page Supervision, onglet Plantages : services qui échouent et programmes qui plantent, avec la cause probable"></td>
<td width="42%" valign="middle">
<h3>Comprendre une panne</h3>
Près de cinquante veilleurs notent ce qui change. Quand un logiciel se met à planter, Hygie rappelle ce qui a été installé juste avant, nomme le fichier en cause et dit quoi essayer.<br><br>
Elle montre aussi ce qui échoue en silence à chaque démarrage.
</td>
</tr>
</table>

<table>
<tr>
<td width="42%" valign="middle">
<h3>Savoir pourquoi c'est lent, et qui regarde</h3>
Un bouton pendant que le PC rame : trente secondes plus tard, Hygie nomme le programme, le disque ou la chaleur en cause.<br><br>
Une page dit qui se sert de la caméra, du micro et de ta position, en ce moment et avant.
</td>
<td width="58%"><img src="docs/images/vue-lenteur.webp" alt="Page Supervision, onglet En direct : l'antivirus occupe le processeur et le disque, et finira seul"></td>
</tr>
</table>

<table>
<tr>
<td width="58%"><img src="docs/images/vue-mises-a-jour.webp" alt="Page Mises à jour : quatre logiciels, dont deux corrigent des failles connues"></td>
<td width="42%" valign="middle">
<h3>Laisser les mises à jour se faire</h3>
Tous tes logiciels, ou ceux que tu choisis, à l'heure que tu veux. Hygie peut attendre que tu ne touches plus au PC et épargner ce qui est ouvert.<br><br>
Ce qui corrige une faille connue passe en tête.
</td>
</tr>
</table>

<table>
<tr>
<td width="42%" valign="middle">
<h3>Voir où va la place</h3>
Une carte du disque, les gros fichiers, les doublons, les photos presque identiques, et ce qui a grossi depuis la dernière fois.<br><br>
Ce que tu retires part à la Corbeille.
</td>
<td width="58%"><img src="docs/images/vue-disque.webp" alt="Page Espace disque : carte des dossiers selon leur taille"></td>
</tr>
</table>

<table>
<tr>
<td width="58%"><img src="docs/images/vue-famille.webp" alt="Page Sauvegarde, onglet Famille : trois PC, dont un plus sauvegardé et un presque plein"></td>
<td width="42%" valign="middle">
<h3>Veiller sur les PC de la famille</h3>
Chaque PC de la maison dépose un résumé dans un dossier que vous partagez déjà. Tu vois lequel n'est plus sauvegardé ou manque de place, sans aller les ouvrir un par un.<br><br>
Quand un proche appelle à l'aide, propose-lui des gestes : il les trouve en gros boutons, et personne ne prend la main sur son PC.
</td>
</tr>
</table>

<table>
<tr>
<td width="42%" valign="middle">
<h3>Quand ça ne marche pas</h3>
Pas de son, plus d'Internet, une imprimante muette : dis ce qui ne va pas, Hygie nomme la cause et propose le geste.<br><br>
Elle copie aussi les photos du téléphone, démasque une clé USB qui ment sur sa taille, essaie un PC d'occasion et t'accompagne quand tu t'en sépares.
</td>
<td width="58%"><img src="docs/images/vue-depannage.webp" alt="Page Ça ne marche pas : le son est en sourdine, un bouton le remet"></td>
</tr>
</table>

<table>
<tr>
<td width="58%"><img src="docs/images/vue-arnaque.webp" alt="Page Ça ne marche pas, onglet Une arnaque : ce qui s'est passé est coché, les gestes suivent dans l'ordre"></td>
<td width="42%" valign="middle">
<h3>Après une arnaque</h3>
Un faux technicien a pris la main, un code est parti. Coche ce qui s'est passé : Hygie met les gestes dans l'ordre et montre ce qui est arrivé sur le PC depuis.<br><br>
Et pour un parent ou un enfant, l'affichage simple : quatre gros boutons à la place du menu.
</td>
</tr>
</table>

<details>
<summary><b>Toutes les pages</b></summary>
<br>

| Page | À quoi elle sert |
|---|---|
| Accueil | « Tout vérifier » en un clic, sans rien modifier ; et les suggestions, ce que toi seul peux trancher : vieux téléchargements, programmes délaissés, dossiers qui grossissent |
| Ça ne marche pas | Son, micro, caméra, Internet, Bluetooth, imprimante, clé USB : la cause trouvée dans Windows, et le geste qui la corrige ; ce qui a changé juste avant que le souci commence ; un fichier perdu, cherché partout à la fois ; photos et documents abîmés, avec leur bonne copie ; un fichier qui refuse de s'ouvrir ou de s'effacer, et qui le retient ; quoi faire après une arnaque ; essai du matériel d'un PC d'occasion ; un texte à donner à qui t'aide |
| Nettoyage | Fichiers temporaires et caches de Windows, des navigateurs, des jeux, des outils de développement ; entrées de registre qui pointent vers un programme disparu ; ce qui se refait tout seul dans les projets de code délaissés |
| Espace disque | Carte du disque, gros fichiers, doublons, photos presque identiques, dossiers vides, ce qui a grossi ; Téléchargements et Bureau rangés par genre, avec retour en arrière ; jeux et logiciels compressés, gros dossiers mis de côté sur un autre disque ; un vieux disque comparé avant de l'effacer ; photos rangées par date ; Documents ou Images déplacés sur un autre disque |
| Préparer un fichier | Photo d'iPhone convertie en JPEG, photos allégées pour un courriel, scans réunis en un seul PDF, sans site inconnu |
| Programmes | Dernière ouverture, suggestion de désinstallation et sa raison, retrait des restes ; ce qu'une installation a ajouté sans le dire ; ce qui se lance avec Windows, et depuis quand il s'allume moins vite ; applications du Microsoft Store, extensions de navigateur, sites autorisés à envoyer des notifications, menu du clic droit |
| Mises à jour | Logiciels par winget, à la demande, chaque semaine ou chaque jour ; pilotes par leur fabricant ou Windows Update ; échecs de Windows Update expliqués ; avant et après un changement de version de Windows |
| Optimisation | Ce qui bride le PC, fiche du matériel, réglages de Windows réversibles, session de jeu, imprimantes, réveils ; vitesse, vraie taille et relecture d'une clé ou d'un disque |
| Supervision | Près de cinquante veilleurs, bilan de la semaine, rapport du mois, « Pourquoi c'est lent, là ? », coupures d'Internet et endroit de la panne, test de débit, consommation par programme, appareils branchés à la maison, Wi-Fi pièce par pièce, plantages |
| Sauvegarde | Copie des dossiers personnels sur un ou deux disques ou sur le réseau, parties de jeux et courriels rangés ailleurs, anciennes versions, essai de restauration, fichiers restés en ligne, photos du téléphone, clé de secours du disque, reprise sur un PC neuf, état des PC de la famille, aide à un proche, factures et garanties, favoris des navigateurs ; retenue quand trop de fichiers disparaissent d'un coup ; clé et fiche de secours pour le jour où Windows ne démarre plus |
| Sécurité | Failles connues des logiciels installés et leur correctif, protections de Windows, points faibles, programmes lancés sans signature, attaques bloquées |
| Vie privée | Qui se sert de la caméra, du micro et de ta position ; traces d'utilisation, jamais les mots de passe ; photos et documents débarrassés du lieu et du nom avant de les envoyer ; destruction de fichiers ; dossiers masqués et verrouillés ; se séparer d'un PC sans rien y laisser |
| Historique | Chaque fichier supprimé, et les sauvegardes à restaurer en un clic |
| Réglages | Thème, langue, taille de l'affichage, affichage simple, nettoyage de chaque semaine, exclusions |

Le détail, page par page : [guide d'utilisation](docs/guide.md).

</details>

## Ce qu'elle refuse de faire

- **Vider la mémoire.** Windows la remplit exprès ; la vider l'oblige à tout relire.
- **« Accélérer » les jeux ou la connexion** avec des réglages miracles : aucun gain mesurable.
- **Défragmenter le registre**, ou vider le dossier Prefetch : du risque ou du ralentissement, pour rien.
- **Toucher aux mots de passe enregistrés**, même quand tu effaces tes traces.

Chaque refus a sa raison dans la [feuille de route](FEUILLE-DE-ROUTE.md#écarté-volontairement).

## Installer

1. **[Télécharge `Installer-Hygie-Keeper`](https://github.com/Oceryon/Hygie-Keeper/releases/latest)** et ouvre-le. Il faut Windows 11, en 64 bits.
2. Windows affiche sans doute « Windows a protégé votre ordinateur » : « Informations complémentaires », puis « Exécuter quand même ».
3. Accepte l'accord que Windows demande pour écrire dans `C:\Program Files\Hygie`.

Hygie installe ensuite seule ses nouvelles versions, quand sa fenêtre est rangée. Si elle ne s'ouvre pas en administrateur, elle te prévient et attend ton clic.

<details>
<summary>Pourquoi cet avertissement de Windows ?</summary>
<br>

Windows ne connaît pas l'éditeur : un certificat reconnu par lui se paie chaque année. Si le Contrôle intelligent des applications est actif, il peut refuser pour de bon.

Une fois Hygie installée, elle vérifie elle-même chaque nouvelle version : l'annonce est signée par l'auteur, avec une clé gardée hors de GitHub, et l'empreinte de l'installateur doit correspondre. [Le détail](SECURITY.md#mises-à-jour-dhygie).

</details>

<details>
<summary>Ce qui s'installe avec elle, et comment la retirer</summary>
<br>

S'il manque .NET 10, le moteur gratuit de Microsoft dont Hygie a besoin, l'installateur l'ajoute avec winget.

L'installateur propose d'ouvrir Hygie en administrateur sans que Windows le demande à chaque fois. Ce choix a un coût, expliqué dans [SECURITY.md](SECURITY.md#ouverture-en-administrateur), et se coupe dans les Réglages.

Elle se désinstalle depuis « Applications installées » de Windows.

</details>

<details>
<summary>Sans fenêtre, pour plusieurs PC</summary>
<br>

```powershell
.\Installer-Hygie-Keeper-1.45.0.exe --silencieux --journal "$env:TEMP\hygie.txt"
```

Le code de sortie vaut 0 si tout s'est bien passé ; le journal dit le reste. Depuis une console sans droits d'administrateur, Windows demande quand même son accord.

</details>

<details>
<summary>La compiler toi-même</summary>
<br>

Il faut le [SDK .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
git clone https://github.com/Oceryon/Hygie-Keeper.git
```

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File Hygie-Keeper\outils\installer.ps1
```

</details>

## Pourquoi lui faire confiance

Un outil qui supprime des fichiers en administrateur doit des comptes.

- **Tout se lit.** Le code est ouvert, commenté en français, et ne s'appuie que sur des bibliothèques de Microsoft.
- **Tout s'essaie.** Plus de mille essais à chaque changement. Puis Hygie s'installe, nettoie, sauvegarde, restaure et se désinstalle pour de vrai, sur [un Windows que GitHub jette ensuite](outils/essai-jetable.ps1).
- **Ses règles sont écrites.** Ce qu'elle a le droit de supprimer, à qui elle parle, ce qu'elle ne sait pas faire : [SECURITY.md](SECURITY.md).
- **Ses défauts aussi.** Le [journal des versions](CHANGELOG.md) les raconte, y compris ceux que personne n'avait vus.

Hygie est jeune, écrite par une seule personne. Garde une sauvegarde, avec elle ou sans elle.

## Participer

Un problème ou une idée : [ouvre un ticket](https://github.com/Oceryon/Hygie-Keeper/issues/new/choose). Pour le code, [CONTRIBUTING.md](CONTRIBUTING.md) et [l'architecture](docs/architecture.md). Une faille de sécurité se signale [en privé](SECURITY.md#signaler-une-faille).

## Le nom

Hygie, déesse grecque de la santé et de la propreté, a donné son nom à l'hygiène ; en anglais, « keeper » est celui qui garde et entretient. L'exécutable et le dossier de données s'appellent simplement « Hygie ».

Le code est original : il s'appuie sur les interfaces documentées de Windows, et aucun autre logiciel n'a été décompilé.

## Licence

Logiciel libre sous licence publique générale GNU, version 3 ou ultérieure (GPL-3.0-or-later). Chacun peut l'utiliser, l'étudier, le modifier et le redistribuer ; toute version modifiée redistribuée reste sous la même licence. Texte complet : [LICENSE](LICENSE).
