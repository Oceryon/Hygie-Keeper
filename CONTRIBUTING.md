# Contribuer

Un défaut, une idée, une question : ouvre un [ticket](https://github.com/Oceryon/Hygie-Keeper/issues). Pour une idée, jette d'abord un œil à ce qui est [écarté volontairement](FEUILLE-DE-ROUTE.md#écarté-volontairement).

## Compiler et essayer

```powershell
dotnet build -c Release
```

```powershell
dotnet test -c Release
```

Avant d'ouvrir l'application depuis le dépôt, donne-lui un dossier de données à part, pour ne pas toucher aux tiennes :

```powershell
$env:HYGIE_DONNEES = "$env:TEMP\hygie-essai"
```

```powershell
dotnet run --project src/Hygie.App
```

Quelques essais touchent au vrai PC (désinstallation, tâche planifiée, chiffrement) et sont ignorés, sauf si `HYGIE_ESSAI_REEL` ou `HYGIE_ESSAI_EFS` vaut 1. `HYGIE_ESSAI_ADMIN` écrit dans Program Files et sur un second disque : GitHub le met à 1.

## Voir et cliquer sans écran

Toutes les pages en PNG, avec un rapport des erreurs de liaison :

```powershell
.\src\Hygie.App\bin\Release\net10.0-windows10.0.19041.0\Hygie.exe --captures "$env:TEMP\captures" --sombre
```

Options : `--clair`, `--pages "Accueil,Programmes"`, `--taille 900x560`, `--verifier`, et `--demo` pour un PC inventé. Les images de la documentation viennent toujours de `--demo`, et seulement des pages qu'il remplit (Accueil, Espace disque, Programmes, Mises à jour, Supervision, Sauvegarde, Sécurité, Vie privée, Historique) : les autres montrent le vrai PC. `--pages` accepte aussi le nom d'un onglet (« Démarrage »). `--contraste` montre les couleurs d'un contraste élevé, `--zoom 200` les grandes tailles, `--langue en` montre l'anglais et écrit dans `manquants.txt` ce qui lui échappe. `--acces` parcourt chaque page comme un lecteur d'écran et comme la touche Tab, et écrit les manques dans le rapport. `outils/page/dessiner.py` refait d'un coup les images du guide et de la page d'accueil du dépôt, en français et en anglais ; `--langue es` montre l'espagnol.

De vrais clics, dans une fenêtre hors de l'écran et avec des données d'essai (trois minutes et demie) :

```powershell
pwsh -NoProfile -File outils\essai-clics.ps1
```

## Sur un Windows jetable

À chaque demande de fusion, GitHub compile, lance les essais, puis installe Hygie sur une machine qu'il jette ensuite et s'en sert pour de vrai : nettoyage, sauvegarde sur un second disque, restauration, broyage, changement de version, désinstallation. Le script, `outils/essai-jetable.ps1`, refuse de tourner ailleurs que là ou dans le Bac à sable de Windows.

À la sortie d'une version, un second passage écrit sa fiche winget (`outils/winget.ps1`), la fait vérifier et télécharger par winget, installe le fichier publié, puis demande à winget de le reconnaître et de le désinstaller.

## Lire le suivi

Le résumé du suivi détaillé des sept derniers jours : erreurs, gels, lenteurs, mémoire.

```powershell
pwsh -NoProfile -File outils\lire-suivi.ps1
```

## Conventions

- Le code, les commentaires et l'interface sont écrits en français, accents compris. Pas de tiret long. Les traductions viennent de `src/Hygie.Coeur/Langues` : une phrase ajoutée l'est dans chaque fichier.
- L'interface tutoie, dit ce qu'elle fait et ce qu'elle ne sait pas. Pas de superlatif, pas de chiffre inquiétant.
- Un nombre affiché s'accorde : `Mots.Nombre(n, "fichier")`.
- Une couleur vient de `Theme.cs`, une apparence de `Styles.xaml`.
- Un texte de page s'écrit `{app:T '…'}`, une valeur affichée `{app:Lu …}` et non `{Binding …}`, une liste déroulante porte `app:Choix.Par`. Dans le code, écris la phrase française entière, sans t'occuper de la langue ; [l'architecture](docs/architecture.md#les-langues) dit pourquoi.
- Une phrase nouvelle s'ajoute à `en.json` ; `pwsh -NoProfile -File outils\textes.ps1` dit celles qui manquent.
- Un bouton réduit à une icône porte un nom pour les lecteurs d'écran et une infobulle.
- Un commentaire dit pourquoi, pas quoi.
- Ce qui supprime respecte les [règles de suppression](SECURITY.md#règles-de-suppression), avec un essai qui échouerait sans elles.
- Pas de nouvelle dépendance sans raison forte.

[L'architecture](docs/architecture.md) dit où va chaque chose.

## Proposer un changement

Une branche, une demande de fusion par sujet, avec ce qui a été essayé. Une ligne dans `CHANGELOG.md` si l'utilisateur voit la différence. En contribuant, tu acceptes la licence GPL-3.0-or-later.

## Publier une version

Réservé à qui détient la clé de publication. Version dans `Directory.Build.props`, changements dans `CHANGELOG.md` (ils s'affichent dans Hygie), tout fusionné dans `main`, puis :

```powershell
pwsh -NoProfile -File outils\publier.ps1 -Cle <chemin de la clé>
```

Cela construit, signe et vérifie dans `publication\`, sans rien envoyer ; `-EnLigne` publie sur GitHub. Un dérivé d'Hygie doit avoir sa propre clé et sa propre adresse, toutes deux dans `MiseAJourHygie.cs`.
