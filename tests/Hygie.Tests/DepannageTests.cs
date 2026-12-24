using Hygie.Coeur.Depannage;
using Hygie.Coeur.Entretien;
using Hygie.Coeur.Optimisation;

namespace Hygie.Tests;

public sealed class DepannageTests
{
    private static readonly EtatCapteur Permis = new(true, true, []);
    private static readonly DateTime Midi = new(2026, 12, 24, 12, 0, 0);

    private static EtatSon Prise(int volume = 60, bool muette = false, params string[] autres) => new(new("Haut-parleurs", volume, muette), autres, []);

    [Fact]
    public void Un_son_qui_va_bien_n_accuse_rien()
    {
        var v = Jugement.Son(Prise(), EtatService.EnMarche, []);
        Assert.Null(v.Cause);
        Assert.StartsWith("Hygie n'a rien trouvé", v.Conclusion);
        Assert.NotEmpty(v.Essais);
    }

    [Fact]
    public void Le_son_dit_ce_qui_le_coupe()
    {
        Assert.Equal((GenreGeste.Son, "Sourdine"), Dit(Jugement.Son(Prise(muette: true), EtatService.EnMarche, [])));
        Assert.Equal((GenreGeste.Son, "Volume"), Dit(Jugement.Son(Prise(2), EtatService.EnMarche, [])));
        Assert.Equal((GenreGeste.Ouvrir, "Sortie choisie"), Dit(Jugement.Son(new(null, [], []), EtatService.EnMarche, [])));
        // Le service d'abord : sans lui, tout le reste est faux.
        Assert.Equal((GenreGeste.Service, "Service de son de Windows"), Dit(Jugement.Son(new(null, [], []), EtatService.Desactive, [])));
        var muet = Jugement.Son(Prise() with { Muets = [new("firefox")] }, EtatService.EnMarche, []);
        Assert.Contains("firefox", muet.Cause!.Detail);
        Assert.Null(Jugement.Son(Prise(autres: "Écran"), EtatService.EnMarche, []).Cause);
    }

    private static (GenreGeste, string) Dit(Verdict v) => (v.Cause!.Geste!.Genre, v.Cause.Nom);

    [Theory]
    [InlineData(0, false, 30)]
    [InlineData(4, false, 30)]
    [InlineData(5, false, null)]
    [InlineData(100, false, null)]
    [InlineData(0, true, 80)]
    public void Remettre_le_son_ne_fait_jamais_sursauter(int volume, bool micro, int? attendu) => Assert.Equal(attendu, SonWindows.Remis(volume, micro));

    [Fact]
    public void Un_micro_interdit_se_voit_avant_son_volume()
    {
        Assert.Contains("tout le PC", Jugement.Micro(Prise(0), new(false, false, []), EtatService.EnMarche, []).Cause!.Detail);
        Assert.Contains("navigateurs", Jugement.Micro(Prise(), new(true, false, []), EtatService.EnMarche, []).Cause!.Detail);
        Assert.Equal("micro", Jugement.Micro(Prise(muette: true), Permis, EtatService.EnMarche, []).Cause!.Geste!.Cible);
        Assert.Null(Jugement.Micro(Prise(), Permis, EtatService.EnMarche, []).Cause);
    }

    [Fact]
    public void La_camera_prise_par_un_autre_se_dit()
    {
        Assert.Contains("aucune", Jugement.Camera([], Permis, []).Cause!.Detail);
        var v = Jugement.Camera(["HD"], new(true, true, ["Messagerie"]), []);
        Assert.Null(v.Cause);
        Assert.Contains(v.Controles, c => c.Detail.StartsWith("Messagerie", StringComparison.Ordinal));
    }

    private static readonly EtatInternet Bon = new(true, true, true, true, true, true, false, true, "", "");

    [Fact]
    public void Internet_se_cherche_du_PC_vers_le_large()
    {
        string? Cause(EtatInternet e) => Jugement.Internet(e, []).Cause?.Detail;
        Assert.Null(Cause(Bon));
        Assert.Contains("aucune en service", Cause(Bon with { ACarte = false, Reliee = false, Internet = false, Noms = false }));
        Assert.StartsWith("Ni câble branché", Cause(Bon with { Reliee = false, Internet = false, Noms = false }));
        Assert.Contains("redémarrer", Cause(Bon with { Adresse = false, BoxRepond = null, Internet = false, Noms = false }));
        Assert.Contains("ligne", Cause(Bon with { Internet = false, Noms = false }));
        Assert.Contains("inscription", Cause(Bon with { Internet = false, Portail = true, Noms = false }));
        Assert.Contains("DNS", Cause(Bon with { Noms = false }));
        Assert.Contains("127.0.0.1:8080", Cause(Bon with { Mandataire = "127.0.0.1:8080" }));
        // Une box qui ne répond jamais n'est pas une panne.
        Assert.Null(Cause(Bon with { BoxRepond = false }));
    }

    [Fact]
    public void Le_Bluetooth_eteint_s_allume_d_un_geste()
    {
        Assert.Equal(GenreGeste.Bluetooth, Jugement.Bluetooth(new(true, false, EtatService.EnMarche, [])).Cause!.Geste!.Genre);
        Assert.Contains("n'en voit pas", Jugement.Bluetooth(new(false, null, EtatService.EnMarche, [])).Cause!.Detail);
        Assert.Null(Jugement.Bluetooth(new(true, null, EtatService.EnMarche, [])).Cause);
    }

    private static Imprimante Imprimante(bool defaut = true, bool horsLigne = false, bool virtuelle = false, int documents = 0, DateTime? depuis = null) =>
        new(virtuelle ? "Microsoft Print to PDF" : "Encre", "", "", defaut, horsLigne, virtuelle, false, documents, 0, depuis);

    [Fact]
    public void L_imprimante_dit_pourquoi_rien_ne_sort()
    {
        Verdict Juger(params Imprimante[] i) => Jugement.Imprimante(i, EtatService.EnMarche, [], Midi);
        Assert.Null(Juger(Imprimante()).Cause);
        Assert.Equal(GenreGeste.Impression, Juger(Imprimante(documents: 2, depuis: Midi.AddHours(-3))).Cause!.Geste!.Genre);
        Assert.Contains("hors ligne", Juger(Imprimante(horsLigne: true)).Cause!.Detail);
        Assert.Contains("un fichier et non du papier", Juger(Imprimante(virtuelle: true), Imprimante(defaut: false)).Cause!.Detail);
        Assert.Contains("aucune", Juger(Imprimante(virtuelle: true)).Cause!.Detail);
    }

    [Fact]
    public void Une_cle_illisible_ne_se_formate_pas_d_abord()
    {
        Assert.Contains("n'accepte pas de le formater", Jugement.Usb([new("Clé", false, true)], []).Cause!.Detail);
        Assert.Contains("lettre", Jugement.Usb([new("Clé", true, false)], []).Cause!.Detail);
        Assert.Null(Jugement.Usb([new("Clé", false, false)], []).Cause);
        // Vue en défaut : c'est elle la cause, pas l'absence de clé.
        Assert.Equal("Matériel en défaut", Jugement.Usb([], [new("Périphérique inconnu", "Il ne peut pas démarrer")]).Cause!.Nom);
    }

    [Theory]
    [InlineData("Intel(R) Wi-Fi 6 AX200", false)]
    [InlineData("Hyper-V Virtual Ethernet Adapter", true)]
    [InlineData("TAP-Windows Adapter V9", true)]
    [InlineData("Bluetooth Device (Personal Area Network)", true)]
    public void Une_carte_virtuelle_ne_mene_a_aucune_box(string nom, bool oui) => Assert.Equal(oui, Constats.EstVirtuelle(nom));

    /// <summary>Sur ce PC, quel qu'il soit : chaque problème se regarde sans erreur, et sans rien changer.</summary>
    [Theory]
    [InlineData(Symptome.Son)]
    [InlineData(Symptome.Micro)]
    [InlineData(Symptome.Internet)]
    [InlineData(Symptome.Bluetooth)]
    [InlineData(Symptome.Imprimante)]
    [InlineData(Symptome.Camera)]
    [InlineData(Symptome.Usb)]
    public async Task Ce_PC_se_regarde(Symptome symptome)
    {
        var v = await Constats.RegarderAsync(symptome);
        Assert.NotEmpty(v.Controles);
        Assert.All(v.Controles, c => Assert.NotEqual("", c.Detail));
    }

    [Fact]
    public async Task Un_service_hors_de_la_liste_ne_se_touche_pas() =>
        await Assert.ThrowsAsync<ArgumentException>(() => Constats.FaireAsync(new(GenreGeste.Service, "", "WinDefend")));
}
