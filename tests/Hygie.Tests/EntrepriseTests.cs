using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Securite;
using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

public sealed class EntrepriseTests
{
    private static bool Impose(string id, params (bool Machine, string Cle, string Nom, object Valeur)[] registre) =>
        Entreprise.Impose(id, CatalogueReglages.Tous.FirstOrDefault(r => r.Id == id)?.Valeurs ?? [],
            (machine, cle, nom) => registre.Where(r => r.Machine == machine && r.Cle.Equals(cle, StringComparison.OrdinalIgnoreCase) && r.Nom == nom).Select(r => r.Valeur).FirstOrDefault());

    private const string Contenus = @"SOFTWARE\Policies\Microsoft\Windows\CloudContent", Gestion = @"SOFTWARE\Microsoft\PolicyManager\current\device\";

    [Fact]
    public void Une_strategie_impose_les_reglages_qu_elle_couvre_et_eux_seuls()
    {
        var pose = (true, Contenus, "DisableWindowsConsumerFeatures", (object)1);
        Assert.True(Impose("pub-installations", pose));
        Assert.True(Impose("pub-conseils", pose));
        Assert.False(Impose("fx-transparence", pose));
        Assert.False(Impose("pub-installations"));
        Assert.True(Impose("pub-verrouillage", (false, Contenus, "DisableWindowsSpotlightFeatures", 1)));
    }

    /// <summary>Windows range là ses propres valeurs d'origine : seule la signature du gestionnaire dit qu'une organisation a choisi.</summary>
    [Fact]
    public void Une_gestion_a_distance_se_reconnait_a_sa_signature()
    {
        Assert.False(Impose("stockage", (true, Gestion + "Storage", "AllowStorageSenseGlobal", 1)));
        Assert.True(Impose("stockage", (true, Gestion + "Storage", "AllowStorageSenseGlobal_ProviderSet", 1)));
        Assert.True(Impose("pua", (true, Gestion + "Defender", "PUAProtection_ProviderSet", 1)));
    }

    [Fact]
    public void Un_reglage_qui_est_une_strategie_est_impose_des_qu_elle_est_posee()
    {
        Assert.True(Impose("tel-minimum", (true, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 1)));
        // Celles-là existent sur tous les PC : Windows les écrit lui-même.
        const string Autorisations = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";
        Assert.False(Impose("sec-autorisation", (true, Autorisations, "EnableLUA", 1), (true, Autorisations, "ConsentPromptBehaviorAdmin", 5), (true, Autorisations, "PromptOnSecureDesktop", 1)));
        Assert.True(Impose("sec-autorisation", (true, Autorisations, "EnableLUA", 1), (true, Autorisations, "ConsentPromptBehaviorAdmin", 0)));
    }

    /// <summary>Sur un PC personnel, une stratégie vient d'un outil de « débridage » : la défaire reste possible.</summary>
    [Fact]
    public void Sur_un_PC_personnel_rien_n_est_impose()
    {
        var avant = Entreprise.NomImpose;
        try
        {
            Entreprise.NomImpose = "";
            Assert.False(Entreprise.Gere);
            Assert.All(CatalogueReglages.Tous, r => Assert.False(Entreprise.Impose(r.Id, r.Valeurs)));
        }
        finally { Entreprise.NomImpose = avant; }
    }

    [Fact]
    public void Une_protection_reglee_par_l_entreprise_n_est_pas_une_alerte()
    {
        var manque = new PointSecurite("Identifiants en mémoire", Niveau.Alerte, "Lisibles.", Reglage: "sec-lsa");
        var reglee = Entreprise.Adapter(manque, id => id == "sec-lsa");
        Assert.Equal((Niveau.Information, "Réglé par ton entreprise. Lisibles.", ""), (reglee.Niveau, reglee.Detail, reglee.Reglage));
        var autre = Entreprise.Adapter(manque, _ => false);
        Assert.Equal((Niveau.Alerte, "Lisibles. Ton entreprise gère ce PC : signale-le-lui."), (autre.Niveau, autre.Detail));
        var bonne = manque with { Niveau = Niveau.Bon };
        Assert.Same(bonne, Entreprise.Adapter(bonne, _ => true));
    }

    [Fact]
    public void Des_points_de_restauration_interdits_par_une_regle_ne_sont_pas_une_alerte()
    {
        Assert.Equal(Niveau.Information, Entreprise.Adapter(ProtectionsWindows.PointsDeRestauration(1, null, 1)!, _ => false).Niveau);
        // Coupés sans règle : quelqu'un l'a fait, cela se signale.
        Assert.Equal(Niveau.Alerte, Entreprise.Adapter(ProtectionsWindows.PointsDeRestauration(0, 1, null)!, _ => false).Niveau);
    }

    [Theory]
    [InlineData("sauvegarde", true, true, true)]
    [InlineData("sauvegarde", false, false, false)]
    [InlineData("programmes", true, false, true)]
    [InlineData("programmes", true, true, false)]
    [InlineData("bureau", true, false, false)]
    public void Ce_qui_n_est_pas_du_ressort_de_l_utilisateur_se_tait(string suggestion, bool gere, bool admin, bool tue) =>
        Assert.Equal(tue, Entreprise.HorsDePortee(suggestion, gere, admin));

    [Fact]
    public void Un_lien_avec_une_organisation_passe_avant_le_domaine()
    {
        string nom = $@"Software\Hygie-essai-{Guid.NewGuid():N}";
        using var racine = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(nom);
        try
        {
            Assert.Equal("bureau.exemple", Entreprise.Lire(racine, () => "bureau.exemple"));
            using (var cle = racine.CreateSubKey(@"SYSTEM\CurrentControlSet\Control\CloudDomainJoin\JoinInfo\1"))
                cle.SetValue("UserEmail", "claire@ecole.exemple");
            Assert.Equal("ecole.exemple", Entreprise.Lire(racine, () => "bureau.exemple"));
        }
        finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(nom); }
    }
}
