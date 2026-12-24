using System.Net;
using Hygie.Coeur.Reseau;

namespace Hygie.Tests;

public sealed class AppareilsTests : IDisposable
{
    private readonly string _racine = Directory.CreateTempSubdirectory("hygie-appareils-").FullName;
    private readonly string _carnet = Appareils.Carnet;
    private static readonly DateTime Jour = new(2026, 12, 24, 10, 0, 0);

    public AppareilsTests() => Appareils.Carnet = Path.Combine(_racine, "appareils.json");

    public void Dispose()
    {
        Appareils.Carnet = _carnet;
        Directory.Delete(_racine, recursive: true);
    }

    private static ReseauLocal Reseau(string cle = "BOX") => new("Maison", cle, IPAddress.Parse("192.168.1.20"), IPAddress.Parse("255.255.255.0"), IPAddress.Parse("192.168.1.1"), "PC", false);

    private static AppareilReseau A(int n, string annonce = "", bool pc = false) => new($"192.168.1.{n}", $"00:11:22:00:00:{n:X2}", annonce, EstCePc: pc);

    [Theory]
    [InlineData("192.168.1.20", "255.255.255.0", 254, "192.168.1.1", "192.168.1.254")]
    [InlineData("10.3.7.9", "255.255.252.0", 1022, "10.3.4.1", "10.3.7.254")]
    [InlineData("192.168.1.130", "255.255.255.252", 2, "192.168.1.129", "192.168.1.130")]
    public void Les_adresses_d_un_reseau_de_maison(string ip, string masque, int nombre, string premiere, string derniere)
    {
        var a = Appareils.Adresses(IPAddress.Parse(ip), IPAddress.Parse(masque))!;
        Assert.Equal((nombre, premiere, derniere), (a.Count, a[0].ToString(), a[^1].ToString()));
    }

    [Theory]
    [InlineData("255.255.0.0")]
    [InlineData("255.255.248.0")]
    [InlineData("255.255.255.255")]
    [InlineData("255.255.255.254")]
    [InlineData("0.0.0.0")]
    [InlineData("255.0.255.0")]
    public void Un_grand_reseau_ne_se_parcourt_pas(string masque) => Assert.Null(Appareils.Adresses(IPAddress.Parse("10.0.0.5"), IPAddress.Parse(masque)));

    [Theory]
    [InlineData("10.1.2.3", true)]
    [InlineData("172.16.0.1", true)]
    [InlineData("172.31.9.9", true)]
    [InlineData("192.168.0.1", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("172.15.0.1", false)]
    [InlineData("192.169.0.1", false)]
    [InlineData("8.8.8.8", false)]
    [InlineData("100.64.0.1", false)]
    public void Seules_les_adresses_privees_sont_celles_d_une_maison(string ip, bool prive) => Assert.Equal(prive, Appareils.EstPrive(IPAddress.Parse(ip)));

    [Theory]
    [InlineData(true, "192.168.1.1")]
    [InlineData(true, "192.168.1.1", "fd0f:ee:b0::1", "fe80::1")]
    [InlineData(false, "1.1.1.1")]
    [InlineData(false, "192.168.1.1", "8.8.8.8")]
    [InlineData(false, "192.168.1.1", "2606:4700:4700::1111")]
    [InlineData(false)]
    public void Les_noms_ne_se_demandent_jamais_a_un_serveur_d_Internet(bool permis, params string[] serveurs) => Assert.Equal(permis, Appareils.DIci(serveurs.Select(IPAddress.Parse).ToList()));

    [Fact]
    public void Une_adresse_tiree_au_hasard_se_reconnait()
    {
        Assert.True(new AppareilReseau("", "A6:11:22:00:00:2A", "").Changeante);
        Assert.False(new AppareilReseau("", "00:11:22:00:00:2A", "").Changeante);
        Assert.False(new AppareilReseau("", "", "").Changeante);
    }

    [Theory]
    [InlineData("tele-salon.home", "tele-salon")]
    [InlineData("192.168.1.4", "")]
    [InlineData("a\u202Eb\nc", "abc")]
    [InlineData("", "")]
    public void Le_nom_annonce_est_nettoye(string nom, string attendu) => Assert.Equal(attendu, Appareils.Propre(nom, "192.168.1.4"));

    [Fact]
    public void Un_nouvel_appareil_se_signale_une_seule_fois_et_jamais_la_premiere()
    {
        Assert.Empty(Appareils.Noter(Reseau(), [A(1), A(20, pc: true)], Jour));
        Assert.Equal([A(30).Adresse], Appareils.Noter(Reseau(), [A(1), A(30, "tele")], Jour.AddDays(1)));
        Assert.Empty(Appareils.Noter(Reseau(), [A(1), A(30)], Jour.AddDays(2)));
        var tele = Appareils.Connus("BOX").Single(c => c.Adresse == A(30).Adresse);
        Assert.Equal((Jour.AddDays(1), Jour.AddDays(2), "tele"), (tele.Premier, tele.Dernier, tele.Annonce));
        // Chez quelqu'un d'autre, c'est une autre liste.
        Assert.Empty(Appareils.Noter(Reseau("AUTRE"), [A(1), A(40)], Jour));
        Assert.Equal(3, Appareils.Connus("BOX").Count);
    }

    [Fact]
    public void Un_reseau_accepte_une_fois_ne_se_redemande_pas()
    {
        Assert.False(Appareils.ADemander(Reseau()));
        var public_ = Reseau() with { Public = true };
        Assert.True(Appareils.ADemander(public_));
        Appareils.Noter(public_, [A(1)], Jour);
        Assert.False(Appareils.ADemander(public_));
        Assert.True(Appareils.ADemander(public_ with { Cle = "HOTEL" }));
        Assert.True(Appareils.ADemander(public_ with { Cle = "" }));
    }

    [Fact]
    public void Le_nom_donne_reste_et_les_adresses_de_passage_s_oublient()
    {
        Appareils.Noter(Reseau(), [A(1), A(2), A(3)], Jour);
        Appareils.Nommer("BOX", A(2).Adresse.ToLowerInvariant(), "  Télé\ndu salon  ");
        Appareils.Nommer("BOX", "inconnue", "x");
        Appareils.Noter(Reseau(), [A(1)], Jour.AddDays(181));
        Assert.Equal([("", 1), ("Télédu salon", 2)], Appareils.Connus("BOX").Select(c => (c.Nom, Convert.ToInt32(c.Adresse[^2..], 16))));
    }

    [Theory]
    [InlineData("abîmé")]
    [InlineData("""[null,{"Reseau":null},{"Reseau":"BOX","Adresse":"","Nom":"","Annonce":""},{"Reseau":"BOX","Adresse":"AA","Nom":null,"Annonce":""}]""")]
    public void Un_carnet_abime_vaut_un_carnet_vide(string contenu)
    {
        File.WriteAllText(Appareils.Carnet, contenu);
        Assert.Empty(Appareils.Connus("BOX"));
    }

    [Fact]
    public void Les_adresses_se_rangent_par_nombre() =>
        Assert.Equal(["192.168.1.2", "192.168.1.10", "192.168.1.100"], new[] { "192.168.1.100", "192.168.1.2", "192.168.1.10" }.Order(Comparer<string>.Create(Appareils.ComparerIp)));
}
