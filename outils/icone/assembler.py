"""Assemble les PNG produits par dessiner.ps1 en un fichier .ico multi-tailles.

Le format ICO accepte des images PNG telles quelles depuis Windows Vista : un en-tête de 6 octets,
une entrée de 16 octets par image, puis les PNG bout à bout. Aucune bibliothèque n'est nécessaire.

Usage : python assembler.py <dossier des PNG> <fichier .ico de sortie>
"""
import pathlib
import struct
import sys

TAILLES = (16, 24, 32, 48, 64, 128, 256)


def assembler(dossier: pathlib.Path, sortie: pathlib.Path) -> None:
    images = [(t, (dossier / f"icone-{t}.png").read_bytes()) for t in TAILLES]
    entete = struct.pack("<HHH", 0, 1, len(images))
    decalage = len(entete) + 16 * len(images)
    entrees = b""
    for taille, png in images:
        cote = taille % 256  # 0 veut dire 256 dans le format ICO
        entrees += struct.pack("<BBBBHHII", cote, cote, 0, 0, 1, 32, len(png), decalage)
        decalage += len(png)
    sortie.parent.mkdir(parents=True, exist_ok=True)
    sortie.write_bytes(entete + entrees + b"".join(png for _, png in images))


if __name__ == "__main__":
    assembler(pathlib.Path(sys.argv[1]), pathlib.Path(sys.argv[2]))
