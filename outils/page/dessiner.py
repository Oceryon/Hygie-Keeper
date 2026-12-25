"""Dessine les images de la page GitHub et du guide à partir des captures du PC inventé.

Il faut Pillow, Microsoft Edge, et un dossier de captures, produit après « dotnet build -c Release » par :
    $env:HYGIE_DONNEES = "$env:TEMP\\hygie-page"
    src\\Hygie.App\\bin\\Release\\net10.0-windows10.0.19041.0\\Hygie.exe --captures captures --demo --simple --sombre --attente 5
Puis : python outils/page/dessiner.py captures
Pour la page en anglais, des captures faites avec « --langue en », puis : python outils/page/dessiner.py captures-en --anglais
"""
import pathlib
import re
import subprocess
import sys
import tempfile

from PIL import Image, ImageDraw

ICI = pathlib.Path(__file__).resolve().parent
DEPOT = ICI.parent.parent
IMAGES = DEPOT / "docs" / "images"
ANGLAIS = "--anglais" in sys.argv
if ANGLAIS:
    IMAGES /= "en"

BANNIERE = {
    "Nettoyer, ranger et surveiller<br>Windows 11, sans rien supprimer<br>dans ton dos.": "Clean, tidy and watch over<br>Windows 11, without deleting<br>anything behind your back.",
    "Gratuite et libre": "Free and open source",
    "Ni compte, ni statistiques, ni publicité": "No account, no statistics, no ads",
    "Aperçu, accord et journal à chaque retrait": "Preview, approval and log for every removal",
}

# Le guide montre ces pages en entier. « Microsoft Store » et « Démarrage » liraient le vrai PC : elles n'y sont pas.
GUIDE = {
    "suggestions": "Accueil 2", "espace-disque": "Espace disque", "ranger": "Espace disque 9", "sans-rien-jeter": "Espace disque 10", "disque-a-vider": "Espace disque 11", "photos-par-date": "Espace disque 12", "changer-de-disque": "Espace disque 13", "preparer-un-fichier": "Préparer un fichier", "programmes": "Programmes", "avant-apres": "Programmes 2",
    "securite": "Sécurité", "reconnaitre": "Sécurité 5", "supervision": "Supervision", "semaine": "Supervision 2", "mois": "Supervision 3",
    "connexion": "Supervision 5", "internet": "Supervision 6", "appareils": "Supervision 7", "wifi": "Supervision 8", "veilleurs": "Supervision 9", "sauvegarde": "Sauvegarde", "pc-neuf": "Sauvegarde 7",
    "famille": "Sauvegarde 8", "telephone": "Sauvegarde 5", "cle-du-disque": "Sauvegarde 6", "favoris": "Sauvegarde 10", "secours": "Sauvegarde 11", "vie-privee": "Vie privée", "avant-d-envoyer": "Vie privée 3", "ceder": "Vie privée 6",
    "historique": "Historique 2", "depannage": "Ça ne marche pas", "depuis-quand": "Ça ne marche pas 2", "fichier-perdu": "Ça ne marche pas 3", "fichiers-abimes": "Ça ne marche pas 4", "fichier-qui-resiste": "Ça ne marche pas 5", "arnaque": "Ça ne marche pas 6", "materiel": "Ça ne marche pas 7", "developpement": "Nettoyage 3", "version-windows": "Mises à jour 6", "papiers": "Sauvegarde 9", "simple": "Affichage simple 2", "disques": "Optimisation 7",
}
EDGE = r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"


def capture(dossier, nom):
    """« Accueil » trouve « 01 Accueil.png » : le numéro change avec les pages demandées."""
    for f in dossier.rglob("*.png"):
        if re.fullmatch(r"\d+ " + re.escape(nom), f.stem):
            return Image.open(f).convert("RGB")
    raise SystemExit(f"Pas de capture « {nom} » dans {dossier}.")


def arrondi(image, rayon=14):
    """Coins transparents, pour que l'image se pose sur le thème clair comme sur le sombre."""
    masque = Image.new("L", (image.width * 4, image.height * 4), 0)
    ImageDraw.Draw(masque).rounded_rectangle((0, 0, masque.width - 1, masque.height - 1), rayon * 4, fill=255)
    rendu = image.convert("RGBA")
    rendu.putalpha(masque.resize(image.size, Image.LANCZOS))
    ImageDraw.Draw(rendu).rounded_rectangle((0, 0, image.width - 1, image.height - 1), rayon, outline=(58, 71, 99, 255))
    return rendu


def sans_menu(image, bas=1.0):
    return image.crop((int(image.width * 0.195), 0, image.width, int(image.height * bas)))


def banniere(captures):
    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as bac:
        bac = pathlib.Path(bac)
        page = (ICI / "banniere.html").read_text(encoding="utf-8")
        for francais, anglais in BANNIERE.items() if ANGLAIS else ():
            if francais not in page:
                raise SystemExit(f"« {francais} » n'est plus dans banniere.html.")
            page = page.replace(francais, anglais)
        (bac / "banniere.html").write_text(page, encoding="utf-8")
        icone = Image.open(DEPOT / "src/Hygie.App/Ressources/Hygie.ico")
        icone.size = max(icone.info["sizes"])
        icone.convert("RGBA").save(bac / "icone.png")
        capture(captures, "Accueil").save(bac / "accueil.png")
        sans_menu(capture(captures, "Sauvegarde 2"), 0.62).save(bac / "retrouver.png")
        subprocess.run([EDGE, "--headless=new", "--disable-gpu", "--no-first-run", f"--user-data-dir={bac / 'edge'}", "--default-background-color=00000000",
                        "--force-device-scale-factor=2", "--window-size=1280,560", f"--screenshot={bac / 'b.png'}", (bac / "banniere.html").as_uri()],
                       check=True, capture_output=True, timeout=60)
        Image.open(bac / "b.png").convert("RGBA").resize((1920, 840), Image.LANCZOS).save(IMAGES / "banniere.webp", quality=90, method=6)


def tour(captures):
    """Une page toutes les deux secondes et demie, avec un fondu court."""
    noms = ["Accueil", "Espace disque", "Programmes", "Sécurité", "Supervision 4", "Ça ne marche pas", "Vie privée", "Sauvegarde 7"]
    pages = [arrondi(capture(captures, n).resize((1000, 812), Image.LANCZOS), 12) for n in noms]
    images, durees = [], []
    for i, page in enumerate(pages):
        images.append(page)
        durees.append(2500)
        for k in range(1, 6):
            images.append(Image.blend(page, pages[(i + 1) % len(pages)], k / 6))
            durees.append(40)
    images[0].save(IMAGES / "tour.webp", save_all=True, append_images=images[1:], duration=durees, loop=0, quality=82, method=4)


def vues(captures):
    for nom, fichier, bas in (("Sauvegarde 2", "vue-retrouver", 0.66), ("Mises à jour", "vue-mises-a-jour", 1), ("Supervision 10", "vue-plantages", 1), ("Espace disque", "vue-disque", 0.86), ("Supervision 4", "vue-lenteur", 0.98), ("Sauvegarde 8", "vue-famille", 0.8), ("Ça ne marche pas", "vue-depannage", 0.72), ("Ça ne marche pas 6", "vue-arnaque", 0.96)):
        arrondi(sans_menu(capture(captures, nom), bas)).save(IMAGES / f"{fichier}.webp", quality=90, method=6)


def guide(captures):
    for fichier, nom in GUIDE.items():
        capture(captures, nom).quantize(256, dither=Image.Dither.NONE).save(IMAGES / f"{fichier}.png", optimize=True)


if __name__ == "__main__":
    dossiers = [a for a in sys.argv[1:] if not a.startswith("--")]
    if len(dossiers) != 1:
        raise SystemExit(__doc__)
    dossier = pathlib.Path(dossiers[0])
    IMAGES.mkdir(exist_ok=True)
    guide(dossier)
    banniere(dossier)
    tour(dossier)
    vues(dossier)
    for f in sorted(IMAGES.glob("*.webp")):
        print(f"{f.name} : {f.stat().st_size // 1024} Ko")
