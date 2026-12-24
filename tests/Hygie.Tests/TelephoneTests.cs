using Hygie.Coeur.Systeme;
using Hygie.Coeur.Telephone;

namespace Hygie.Tests;

public sealed class TelephoneTests : IDisposable
{
    private readonly string _bac = Directory.CreateTempSubdirectory("hygie-telephone-").FullName, _ancien = PhotosDuTelephone.Fichier;
    private static readonly DateTime Decembre = new(2026, 12, 3, 14, 5, 0), Mars = new(2025, 3, 9, 8, 0, 0);

    private string Telephone => Path.Combine(_bac, "telephone");
    private string Images => Path.Combine(_bac, "images");
    private string Cible => Path.Combine(Images, "Téléphone");

    public TelephoneTests()
    {
        PhotosDuTelephone.Fichier = Path.Combine(_bac, "telephone.txt");
        Directory.CreateDirectory(Images);
    }

    public void Dispose()
    {
        PhotosDuTelephone.Fichier = _ancien;
        Directory.Delete(_bac, recursive: true);
    }

    private void Poser(string relatif, int taille, DateTime date)
    {
        var chemin = Path.Combine(Telephone, relatif);
        Directory.CreateDirectory(Path.GetDirectoryName(chemin)!);
        var octets = new byte[taille];
        new Random(taille).NextBytes(octets);
        File.WriteAllBytes(chemin, octets);
        File.SetCreationTime(chemin, date);
        File.SetLastWriteTime(chemin, date);
    }

    private async Task<(RelevePhotos Releve, BilanPhotos? Bilan)> Passer(bool copier = true)
    {
        using var photos = new PhotosDuTelephone();
        var releve = await photos.ChercherAsync(new("Essai", Telephone), Cible, [Images], null, CancellationToken.None);
        return (releve, copier ? await photos.CopierAsync(releve.Nouvelles, Cible, null, CancellationToken.None) : null);
    }

    /// <summary>Par l'Explorateur de Windows, comme avec un vrai téléphone.</summary>
    [Fact]
    public async Task Les_photos_arrivent_rangees_par_mois_et_ne_reviennent_pas()
    {
        Poser(@"Mémoire interne\DCIM\Camera\IMG_1.jpg", 300_000, Decembre);
        Poser(@"Mémoire interne\DCIM\Camera\VID_1.mp4", 900_000, Mars);
        Poser(@"Mémoire interne\DCIM\Camera\notes.txt", 10, Mars);
        Poser(@"Mémoire interne\DCIM\.thumbnails\vignette.jpg", 10, Mars);
        Poser(@"Mémoire interne\Android\media\autre.jpg", 10, Mars);
        Poser(@"Carte SD\DCIM\IMG_2.JPG", 5_000, Decembre);

        var (releve, bilan) = await Passer();

        Assert.True(releve.Accessible);
        Assert.Equal((3, 0, 0, ""), (bilan!.Copiees, bilan.Refusees, bilan.Incompletes, bilan.Arret));
        Assert.Equal(File.ReadAllBytes(Path.Combine(Telephone, @"Mémoire interne\DCIM\Camera\IMG_1.jpg")), File.ReadAllBytes(Path.Combine(Cible, @"2026-12\IMG_1.jpg")));
        Assert.Equal(Mars, File.GetLastWriteTime(Path.Combine(Cible, @"2025-03\VID_1.mp4")));
        Assert.True(File.Exists(Path.Combine(Cible, @"2026-12\IMG_2.JPG")));
        Assert.Equal(3, Directory.GetFiles(Cible, "*", SearchOption.AllDirectories).Length);
        Assert.Equal(6, Directory.GetFiles(Telephone, "*", SearchOption.AllDirectories).Length);

        // Jetée sur le PC : elle ne revient pas.
        File.Delete(Path.Combine(Cible, @"2026-12\IMG_1.jpg"));
        Assert.Equal((0, 3), ((await Passer(copier: false)).Releve.Nouvelles.Count, (await Passer(copier: false)).Releve.DejaPrises));
    }

    [Fact]
    public async Task Une_photo_deja_rangee_ailleurs_dans_Images_n_est_pas_reprise()
    {
        Poser(@"Interne\DCIM\IMG_7.jpg", 4_000, Decembre);
        Directory.CreateDirectory(Path.Combine(Images, "Vacances"));
        File.Copy(Path.Combine(Telephone, @"Interne\DCIM\IMG_7.jpg"), Path.Combine(Images, @"Vacances\img_7.JPG"));

        var (releve, _) = await Passer(copier: false);

        Assert.Empty(releve.Nouvelles);
        Assert.Equal(1, releve.DejaPrises);
    }

    [Fact]
    public async Task Deux_photos_du_meme_nom_restent_toutes_les_deux()
    {
        Poser(@"Interne\DCIM\100\IMG_1.jpg", 4_000, Decembre);
        Poser(@"Interne\DCIM\101\IMG_1.jpg", 5_000, Decembre);

        Assert.Equal(2, (await Passer()).Bilan!.Copiees);
        Assert.Equal(["IMG_1 (2).jpg", "IMG_1.jpg"], Directory.GetFiles(Path.Combine(Cible, "2026-12")).Select(Path.GetFileName).Order());
    }

    [Fact]
    public async Task Un_iPhone_montre_un_dossier_par_mois()
    {
        Poser(@"Internal Storage\202612_a\IMG_0001.HEIC", 4_000, Decembre);
        Poser(@"Internal Storage\Autre\IMG_0002.HEIC", 4_100, Decembre);
        Assert.Equal("IMG_0001.HEIC", Assert.Single((await Passer(copier: false)).Releve.Nouvelles).Nom);
    }

    [Fact]
    public async Task Un_appareil_verrouille_se_dit()
    {
        Directory.CreateDirectory(Telephone);
        Assert.False((await Passer(copier: false)).Releve.Accessible);
        Directory.CreateDirectory(Path.Combine(Telephone, "Interne", "DCIM"));
        var (releve, _) = await Passer(copier: false);
        Assert.True(releve.Accessible);
        Assert.Empty(releve.Nouvelles);
    }

    private sealed class Faux(string nom, long annoncee, byte[] contenu, Exception? panne = null) : IElement
    {
        public string Nom => nom;
        public bool EstDossier => false;
        public long Taille => annoncee;
        public DateTime? Date => Decembre;
        public IEnumerable<IElement> Enfants() => [];

        public long Lire(Action<byte[], int> recevoir, CancellationToken jeton)
        {
            if (panne is not null)
                throw panne;
            recevoir(contenu, contenu.Length);
            return contenu.Length;
        }
    }

    private static PhotoAPrendre Photo(string nom, long annoncee = 3, Exception? panne = null) => new(new Faux(nom, annoncee, [1, 2, 3], panne), Decembre);

    /// <summary>Un iPhone qui convertit en route annonce une taille et en donne une autre ; un câble qui lâche aussi.</summary>
    [Fact]
    public void Une_photo_tronquee_est_ecartee_et_reproposee()
    {
        var bilan = PhotosDuTelephone.Copier([Photo("a.jpg", annoncee: 5), Photo("b.jpg")], Cible, null, CancellationToken.None);
        Assert.Equal((1, 1), (bilan.Copiees, bilan.Incompletes));
        Assert.Equal(["b.jpg"], Directory.GetFiles(Cible, "*", SearchOption.AllDirectories).Select(Path.GetFileName));
        Assert.StartsWith("B.JPG|3|", Assert.Single(File.ReadAllLines(PhotosDuTelephone.Fichier)));
    }

    [Fact]
    public void Un_telephone_debranche_arrete_tout_de_suite()
    {
        var panne = new System.Runtime.InteropServices.COMException("débranché", unchecked((int)0x80070015));
        var bilan = PhotosDuTelephone.Copier([Photo("a.jpg"), .. Enumerable.Range(0, 40).Select(i => Photo($"{i}.jpg", panne: panne))], Cible, null, CancellationToken.None);
        Assert.Equal((1, 40), (bilan.Copiees, bilan.Refusees));
        Assert.StartsWith("L'appareil ne répond plus.", bilan.Arret);
    }

    [Theory]
    [InlineData("IMG_1.jpg", "IMG_1.jpg")]
    [InlineData(@"..\..\Windows\a.jpg", "photo_.._.._Windows_a.jpg")]
    [InlineData("../a.jpg", "photo_.._a.jpg")]
    [InlineData("C:a.jpg", "C_a.jpg")]
    [InlineData("a:flux.jpg", "a_flux.jpg")]
    [InlineData("con.jpg", "photo_con.jpg")]
    [InlineData("LPT1.jpg", "photo_LPT1.jpg")]
    [InlineData("a.jpg. ", "a.jpg")]
    [InlineData("...", "photo_")]
    public void Le_nom_donne_par_l_appareil_ne_choisit_pas_le_dossier(string donne, string attendu) => Assert.Equal(attendu, PhotosDuTelephone.NomSur(donne));

    [Theory]
    [InlineData(@"::{20D04FE0-3AEA-1069-A2D8-08002B30309D}\\\?\usb#vid_18d1&pid_4ee1#1234#{6ac27878-a6fa-4155-ba85-f98f491d4f33}", true)]
    [InlineData(@"::{20D04FE0-3AEA-1069-A2D8-08002B30309D}\uuid:televiseur", false)]
    [InlineData(@"C:\", false)]
    public void Seul_ce_qui_est_branche_est_un_appareil(string chemin, bool oui) => Assert.Equal(oui, PhotosDuTelephone.EstUnAppareil(chemin));

    [Fact]
    public async Task Ce_PC_se_lit_sans_erreur()
    {
        using var photos = new PhotosDuTelephone();
        Assert.All(await photos.ListerAsync(), a => Assert.NotEqual("", a.Nom));
    }
}
