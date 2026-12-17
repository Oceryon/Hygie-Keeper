# Hygie Keeper

Nettoyer, ranger et surveiller Windows 11, sans rien envoyer ailleurs et sans rien supprimer dans ton dos.

![Page d'accueil : état du PC, disques, suggestions et place libérée](docs/images/accueil-sombre.png)

Hygie réunit dans une seule application ce qu'on demande d'habitude à quatre ou cinq : nettoyeur, désinstallateur, analyse du disque, mises à jour des logiciels, failles de sécurité, surveillance du système. Elle est gratuite, libre (GPL 3) et ne fait que ce qu'elle annonce :

- **Rien ne part sans ton accord.** Aperçu, confirmation, journal ; la Corbeille et une sauvegarde partout où un retour en arrière a un sens.
- **Rien ne quitte le PC.** Pas de compte, pas de statistiques, pas de publicité.
- **Pas de note ni de « 1 247 problèmes trouvés ».** Une entrée de registre orpheline n'est pas une panne, et Hygie le dit.
- **Pas de remède miracle.** Ce qui ne sert à rien n'y est pas, avec [la raison](FEUILLE-DE-ROUTE.md#écarté-volontairement).

## Ce qu'elle fait

| Page | À quoi elle sert |
|---|---|
| Accueil | « Tout vérifier » en un clic, sans rien modifier ; disques, suggestions, événements, place libérée |
| Suggestions | Ce que toi seul peux trancher : vieux téléchargements, programmes délaissés, dossiers qui grossissent |
| Nettoyage | Fichiers temporaires et caches de Windows, des navigateurs, des jeux, des outils de développement |
| Registre | Entrées qui pointent vers un programme disparu, avec sauvegarde |
| Espace disque | Carte du disque, gros fichiers, doublons, photos presque identiques, dossiers vides, ce qui a grossi |
| Démarrage | Programmes, tâches et services lancés avec Windows |
| Programmes | Dernière ouverture, taille, suggestion de désinstallation et sa raison, plusieurs à la suite, retrait des restes, programmes sans désinstallateur, extensions de navigateur |
| Mises à jour | Logiciels par winget, à la demande ou chaque semaine ; pilotes par Windows Update |
| Optimisation | Ce qui bride le PC, fiche du matériel, réglages de Windows réversibles, session de jeu |
| Sécurité | Failles connues des logiciels installés et leur correctif, protections de Windows, points faibles, programmes lancés sans signature, attaques bloquées |
| Supervision | Près de cinquante veilleurs notent ce qui se passe et ce qui change ; bilan de la semaine et historique des coupures d'Internet |
| Confidentialité | Traces d'utilisation de Windows et des navigateurs, jamais les mots de passe |
| Broyeur | Destruction de fichiers, limite des SSD dite à l'écran |
| Dossiers protégés | Masquage, verrou par mot de passe, chiffrement de Windows en option |
| Historique | Chaque fichier supprimé, et les sauvegardes à restaurer en un clic |

Le détail, page par page : [guide d'utilisation](docs/guide.md).

| | |
|---|---|
| ![Carte du disque](docs/images/espace-disque.png) | ![Programmes et suggestions de désinstallation](docs/images/programmes.png) |
| ![Failles connues des logiciels installés](docs/images/securite.png) | ![Journal de la supervision](docs/images/supervision.png) |

Les images montrent un PC inventé.

## Installer

Il faut Windows 11, en 64 bits.

1. Télécharge `Installer-Hygie-Keeper` sur la [page des versions](https://codeberg.org/oceryon/hygie/releases/latest) et ouvre-le.
2. Windows affiche sans doute « Windows a protégé votre ordinateur » : il ne connaît pas l'éditeur, car un certificat reconnu par lui se paie chaque année. « Informations complémentaires », puis « Exécuter quand même ». Si le Contrôle intelligent des applications est actif, il peut refuser pour de bon.
3. Accepte l'accord que Windows demande pour écrire dans `C:\Program Files\Hygie`.

S'il manque .NET 10, le moteur gratuit de Microsoft dont Hygie a besoin, l'installateur l'ajoute avec winget.

Ensuite, Hygie prévient quand une nouvelle version sort et l'installe d'un clic, dans la page Mises à jour. Elle se désinstalle depuis « Applications installées » de Windows.

Pour la compiler toi-même, il faut le [SDK .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0) :

```powershell
git clone https://codeberg.org/oceryon/hygie.git
```

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File hygie\outils\installer.ps1
```

Installée, Hygie s'ouvre en administrateur sans que Windows le demande à chaque fois. Ce choix a un coût, expliqué dans [SECURITY.md](SECURITY.md), et se coupe dans les Réglages.

## Documentation

- [Guide d'utilisation](docs/guide.md) : chaque page, les raccourcis, les questions fréquentes
- [Sûreté](SECURITY.md) : les règles que le code s'impose, l'ouverture en administrateur, signaler une faille
- [Journal des versions](CHANGELOG.md)
- [Feuille de route](FEUILLE-DE-ROUTE.md) : la suite, et ce qui est écarté avec ses raisons
- [Contribuer](CONTRIBUTING.md) et [architecture du code](docs/architecture.md)

## Le nom

Hygie, déesse grecque de la santé et de la propreté, a donné son nom à l'hygiène ; en anglais, « keeper » est celui qui garde et entretient. L'exécutable, le dossier de données et le dépôt s'appellent simplement « Hygie ».

Le code est original : il s'appuie sur les interfaces documentées de Windows, et aucun autre logiciel n'a été décompilé.

## Licence

Hygie est un logiciel libre, distribué sous la licence publique générale GNU, version 3 ou toute version ultérieure (GPL-3.0-or-later). Chacun peut l'utiliser, l'étudier, le modifier et le redistribuer ; toute version modifiée redistribuée reste sous la même licence. Texte complet : [LICENSE](LICENSE).
