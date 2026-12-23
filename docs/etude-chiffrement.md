# Étude : chiffrer le contenu des dossiers protégés

Décembre 2026. Question posée par la feuille de route : faut-il ajouter aux dossiers protégés un vrai chiffrement du contenu (AES-256), au-delà du masquage et du verrou NTFS ?

## Ce que fait aujourd'hui la protection

- Masquage : attributs Caché + Système. L'Explorateur ne les montre pas par défaut ; une case à cocher suffit à les révéler.
- Verrou : une règle NTFS « refuser » pour Tout le monde, héritée par tout le contenu. Elle arrête les autres comptes de la machine, les programmes lancés sous ton compte qui ne savent pas modifier les autorisations, et les curieux.
- Elle n'arrête pas : un administrateur (il peut prendre possession du dossier), toi-même en passant par les propriétés de sécurité, ni quiconque lit le disque depuis un autre système (clé USB de démarrage, disque branché sur un autre PC). Les données restent en clair sur le disque.

## Trois façons d'obtenir un vrai chiffrement

1. Chiffrer dans Hygie, fichier par fichier (AES-256-GCM, clé dérivée du mot de passe par PBKDF2 ou Argon2).
   - Pour : tout dans une seule application, aucun outil tiers.
   - Contre : c'est le seul choix où une erreur d'Hygie peut faire perdre des données pour de bon. Il faut gérer une coupure de courant au milieu d'un dossier de 20 Go (journal de reprise), les fichiers ouverts, les copies temporaires en clair que laissent les logiciels, la récupération en cas d'oubli du mot de passe (il n'y en a pas : c'est le principe). Le dossier n'est pas utilisable tant qu'il est chiffré : il faut tout déchiffrer pour travailler dedans, puis tout rechiffrer.
2. EFS, le chiffrement de fichiers intégré à NTFS (Windows Pro, que tu as).
   - Pour : transparent pour toi, illisible pour les autres comptes et hors de Windows ; Hygie n'aurait qu'à l'activer (`File.Encrypt`).
   - Contre : la clé est liée à ton compte Windows, pas à un mot de passe de dossier ; perdre le profil sans avoir exporté le certificat, c'est perdre les fichiers. Ne protège pas contre quelqu'un qui ouvre ta session.
3. Ce qui existe déjà et est éprouvé : BitLocker (tout le disque) ou un conteneur VeraCrypt (un fichier qui se monte comme un lecteur, avec son propre mot de passe).
   - Pour : audité, utilisé par des millions de personnes, résistant aux coupures, le conteneur s'utilise comme un lecteur ordinaire.
   - Contre : un outil de plus.

## Recommandation

Ne pas écrire de chiffrement maison dans Hygie. Le bénéfice (un seul outil) ne compense pas le risque de perte définitive de données, qui serait le pire défaut possible pour un utilitaire censé protéger. La page Dossiers protégés le dit et oriente vers BitLocker ou VeraCrypt pour les données vraiment sensibles.

Si le besoin se confirme, l'option la moins risquée serait d'ajouter une case « chiffrer avec EFS » : Windows fait le travail, Hygie ne fait que l'activer, et l'application devrait alors proposer l'export du certificat (`cipher /x`) dès la première utilisation.

## Suite donnée (v1.8, 15/12/2026)

L'option EFS est en place, avec la condition posée ci-dessus rendue plus stricte : la sauvegarde de la clé n'est pas proposée mais exigée, et relue avant de chiffrer quoi que ce soit. Elle passe par l'API de Windows plutôt que par `cipher /x`, qui ne sait demander le mot de passe que dans un terminal. Rien de maison : Windows chiffre, Hygie le demande.

## Et la sauvegarde ? (v1.36, décembre 2026)

Un disque de sauvegarde se perd et se vole plus facilement qu'un PC. La même réponse vaut : pas de chiffrement écrit dans Hygie. Une sauvegarde chiffrée par Hygie ne se lirait qu'avec Hygie, et une erreur de sa part emporterait la dernière copie.

La page Sauvegarde dit si le disque est chiffré par BitLocker et ouvre la page de Windows où le faire. Le disque s'ouvre ensuite sur tout PC sous Windows avec son mot de passe, et les copies y restent des fichiers ordinaires. Windows Famille sait ouvrir un tel disque, pas le créer : la page oriente alors vers VeraCrypt.

Un disque branché mais verrouillé n'est pas pris pour un disque absent : Hygie demande de l'ouvrir. Un dossier du réseau se chiffre sur l'appareil qui l'héberge.
