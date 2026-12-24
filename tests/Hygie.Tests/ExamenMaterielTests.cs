using System.Text;
using Hygie.Coeur.Entretien;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Pilotes;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.Tests;

public sealed class ExamenMaterielTests
{
    private static readonly DateTime Maintenant = new(2026, 12, 24, 10, 0, 0);
    private static readonly ReleveExamen Bon = new([], [new("SSD Exemple", "SSD", 512_000_000_000, "Bon", false, null, 7, 4210, null)], true, "", [], [], Maintenant.AddYears(-1));

    private static Constat Sujet(ReleveExamen r, string debut) => ExamenMateriel.Juger(r, Maintenant).Single(c => c.Sujet.StartsWith(debut, StringComparison.Ordinal));

    [Fact]
    public void Un_bon_pc_n_alerte_de_rien() => Assert.All(ExamenMateriel.Juger(Bon, Maintenant), c => Assert.Equal(Niveau.Bon, c.Niveau));

    /// <summary>Le seul défaut qui ne se répare pas : il passe devant tous les autres.</summary>
    [Fact]
    public void Un_pc_d_entreprise_se_dit_en_premier()
    {
        var constats = ExamenMateriel.Juger(Bon with { Organisation = "ecole.exemple", Active = false }, Maintenant);
        Assert.Contains("ecole.exemple", constats[0].Detail);
        Assert.Equal([Niveau.Alerte, Niveau.Alerte], constats.Take(2).Select(c => c.Niveau));
    }

    [Fact]
    public void Ce_que_windows_ne_dit_pas_ne_s_invente_pas()
    {
        var constats = ExamenMateriel.Juger(Bon with { Active = null, Batteries = null, Disques = [] }, Maintenant);
        Assert.Equal(["Appareils", "Écrans bleus et coupures"], constats.Select(c => c.Sujet));
    }

    [Theory]
    [InlineData(80, Niveau.Bon)]
    [InlineData(79, Niveau.Information)]
    [InlineData(60, Niveau.Information)]
    [InlineData(59, Niveau.Alerte)]
    public void La_batterie_se_juge_sur_ce_qu_il_en_reste(int reste, Niveau attendu) =>
        Assert.Equal(attendu, Sujet(Bon with { Batteries = [new("Batterie", 100, reste, null)] }, "Batterie").Niveau);

    [Theory]
    [InlineData(false, 59, Niveau.Bon)]
    [InlineData(false, 60, Niveau.Information)]
    [InlineData(false, 90, Niveau.Alerte)]
    [InlineData(true, null, Niveau.Alerte)]
    [InlineData(false, null, Niveau.Bon)]
    public void Le_disque_se_juge_sur_son_etat_et_son_usure(bool alerte, int? usure, Niveau attendu) =>
        Assert.Equal(attendu, Sujet(Bon with { Disques = [new("Disque", "SSD", 1, "Bon", alerte, null, usure, null, null)] }, "Disque").Niveau);

    [Fact]
    public void Un_windows_tout_neuf_ne_prouve_rien()
    {
        Assert.Equal(Niveau.Information, Sujet(Bon with { Installe = Maintenant.AddDays(-3) }, "Écrans bleus").Niveau);
        Assert.Equal(Niveau.Bon, Sujet(Bon with { Installe = Maintenant.AddDays(-15) }, "Écrans bleus").Niveau);
        Assert.Equal(Niveau.Bon, Sujet(Bon with { Installe = null }, "Écrans bleus").Niveau);
    }

    [Fact]
    public void Seuls_les_ecrans_bleus_alertent_pas_une_coupure_ni_un_programme()
    {
        Constat Avec(NaturePlantage n) => Sujet(Bon with { Plantages = [new(Maintenant, n, "X")] }, "Écrans bleus");
        Assert.Equal(Niveau.Alerte, Avec(NaturePlantage.EcranBleu).Niveau);
        Assert.Equal(Niveau.Information, Avec(NaturePlantage.CoupureBrutale).Niveau);
        Assert.Equal(Niveau.Bon, Avec(NaturePlantage.Plantage).Niveau);
    }

    [Fact]
    public void Un_appareil_en_erreur_est_nomme()
    {
        var c = Sujet(Bon with { EnPanne = [new PeripheriqueEnPanne("Lecteur de cartes", "", 28, null)] }, "Appareils");
        Assert.Equal(Niveau.Alerte, c.Niveau);
        Assert.StartsWith("Lecteur de cartes : ", c.Detail);
    }

    // --- Le lien avec une organisation ---

    private static string DansUnRegistre(Action<RegistryKey> remplir)
    {
        string nom = $@"Software\Hygie-essai-{Guid.NewGuid():N}";
        using var racine = Registry.CurrentUser.CreateSubKey(nom);
        try
        {
            remplir(racine);
            return Hygie.Coeur.Systeme.Entreprise.Organisation(racine);
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(nom); }
    }

    private static void Poser(RegistryKey racine, string cle, params (string Nom, object Valeur)[] valeurs)
    {
        using var k = racine.CreateSubKey(cle);
        foreach (var (nom, valeur) in valeurs)
            k.SetValue(nom, valeur);
    }

    [Fact]
    public void Un_pc_personnel_n_est_lie_a_personne()
    {
        Assert.Equal("", DansUnRegistre(_ => { }));
        // Windows s'inscrit lui-même sous plusieurs noms sur tous les PC, et un compte personnel passe par là aussi.
        Assert.Equal("", DansUnRegistre(r =>
        {
            Poser(r, @"SOFTWARE\Microsoft\Enrollments\A", ("ProviderID", "Local_Management"), ("EnrollmentState", 1));
            Poser(r, @"SOFTWARE\Microsoft\Enrollments\B", ("ProviderID", "MS DM Server"), ("EnrollmentState", 0), ("UPN", "x@ancien.exemple"));
            Poser(r, @"SOFTWARE\Microsoft\Provisioning\Diagnostics\Autopilot", ("CloudAssignedTenantDomain", ""));
        }));
    }

    /// <summary>Le nom de l'organisation suffit : celui de l'employé ne regarde pas l'acheteur.</summary>
    [Fact]
    public void Chaque_trace_d_une_organisation_est_vue_sans_nommer_l_employe()
    {
        Assert.Equal("a.exemple", DansUnRegistre(r => Poser(r, @"SOFTWARE\Microsoft\Provisioning\Diagnostics\Autopilot", ("CloudAssignedTenantDomain", "a.exemple"))));
        Assert.Equal("b.exemple", DansUnRegistre(r => Poser(r, @"SOFTWARE\Microsoft\Enrollments\X", ("ProviderID", "MS DM Server"), ("EnrollmentState", 1), ("UPN", "jeanne@b.exemple"))));
        Assert.Equal("une organisation", DansUnRegistre(r => Poser(r, @"SOFTWARE\Microsoft\Enrollments\X", ("ProviderID", "MS DM Server"), ("EnrollmentState", 1))));
        Assert.Equal("c.exemple", DansUnRegistre(r => Poser(r, @"SYSTEM\CurrentControlSet\Control\CloudDomainJoin\JoinInfo\X", ("UserEmail", "jeanne@c.exemple"))));
    }

    // --- La fiche ---

    [Fact]
    public void La_fiche_dit_ce_qui_n_a_pas_ete_essaye()
    {
        var texte = ExamenMateriel.EnTexte(Maintenant, [], [new("Batterie", "74 %.", Niveau.Information)], [("Écran", ResultatEssai.Marche), ("Micro", ResultatEssai.Defaut), ("Caméra", ResultatEssai.PasEssaye)], "  ");
        Assert.Contains("- Batterie : 74 %.\r\n", texte);
        Assert.Contains("- Écran : marche\r\n- Micro : défaut\r\n- Caméra : pas essayé\r\n", texte);
        Assert.DoesNotContain("Remarques", texte);
        Assert.EndsWith("Remarques\r\nRayure\r\n", ExamenMateriel.EnTexte(Maintenant, [], [], [], " Rayure\n"));
    }

    [EssaiReel]
    public async Task Ce_pc_se_lit()
    {
        var (releve, nonLus) = await ExamenMateriel.LireAsync(CancellationToken.None);
        Assert.Empty(nonLus);
        Assert.NotEmpty(releve.Disques);
        Assert.NotNull(releve.Active);
        Assert.NotNull(releve.Installe);
    }

    // --- Le clavier ---

    [Fact]
    public void Chaque_touche_a_sa_place_et_son_code()
    {
        var t = ClavierEssai.Touches;
        Assert.Equal(105, t.Count);
        Assert.Equal(105, t.Select(x => x.Code).Distinct().Count());
        Assert.All(t, x => Assert.True(x.X >= 0 && x.Y >= 0 && x.X + x.Largeur <= ClavierEssai.Largeur && x.Y + x.Hauteur <= ClavierEssai.Hauteur, x.ToString()));
        for (int i = 0; i < t.Count; i++)
            for (int j = i + 1; j < t.Count; j++)
            {
                var (a, b) = (t[i], t[j]);
                // L'Entrée d'un clavier français est coudée : dessinée droite, elle mord un peu sur sa voisine.
                double large = Math.Min(a.X + a.Largeur, b.X + b.Largeur) - Math.Max(a.X, b.X), haut = Math.Min(a.Y + a.Hauteur, b.Y + b.Hauteur) - Math.Max(a.Y, b.Y);
                Assert.False(large > 0.001 && haut > 0.001, $"{a} et {b} se chevauchent");
            }
    }

    [Fact]
    public void Le_message_de_windows_donne_la_touche_physique()
    {
        Assert.Equal(0x1C, ClavierEssai.DuMessage(0x001C0001));
        Assert.Equal(0x11C, ClavierEssai.DuMessage(0x011C0001));
        // Le bit 31 (touche relâchée) arrive étendu en 64 bits : il ne doit rien changer.
        Assert.Equal(0x1C, ClavierEssai.DuMessage(unchecked((int)0xC01C0001)));
        Assert.True(ClavierEssai.EstRepetee(0x401C0001));
        Assert.False(ClavierEssai.EstRepetee(0x001C0001));
    }

    [Fact]
    public void Chaque_touche_porte_un_nom() => Assert.All(ClavierEssai.Touches, t => Assert.True(ClavierEssai.Libelle(t) is { Length: > 0 and <= 9 } nom && nom != "?", ClavierEssai.Libelle(t)));

    // --- Les sons ---

    [Theory]
    [InlineData(SonsEssai.Cote.Gauche, 0)]
    [InlineData(SonsEssai.Cote.Droite, 1)]
    public void La_note_ne_sort_que_de_son_cote(SonsEssai.Cote cote, int voie)
    {
        var son = SonsEssai.Note(cote);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(son, 0, 4));
        Assert.Equal(son.Length - 8, BitConverter.ToInt32(son, 4));
        Assert.Equal(son.Length - 44, BitConverter.ToInt32(son, 40));
        int Fort(int v) => Enumerable.Range(0, (son.Length - 44) / 4).Max(i => Math.Abs((int)BitConverter.ToInt16(son, 44 + i * 4 + v * 2)));
        Assert.InRange(Fort(voie), 7000, 9000);
        Assert.Equal(0, Fort(1 - voie));
    }

    [Fact]
    public void Un_micro_muet_se_reconnait()
    {
        Assert.Equal(0, SonsEssai.Force(new byte[3200]));
        Assert.Equal(0, SonsEssai.Force([]));
        // La valeur la plus basse n'a pas d'opposée sur seize bits.
        Assert.Equal(100, SonsEssai.Force(BitConverter.GetBytes(short.MinValue)));
        Assert.True(SonsEssai.Force(BitConverter.GetBytes((short)300)) < SonsEssai.Silence);
        Assert.True(SonsEssai.Force(BitConverter.GetBytes((short)3000)) > SonsEssai.Silence);
    }
}
