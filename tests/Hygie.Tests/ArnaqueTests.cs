using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Securite;
using Hygie.Coeur.Supervision;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.Tests;

public sealed class ArnaqueTests
{
    private static readonly DateTime Hier = new(2026, 12, 23);

    private static List<string> Cles(CasArnaque cas, params string[] outils) => Arnaque.Gestes(cas, outils).Select(g => g.Cle).ToList();

    // --- L'ordre des gestes ---

    [Fact]
    public void Sans_rien_coche_aucun_geste() => Assert.Empty(Cles(CasArnaque.Aucun));

    [Fact]
    public void L_argent_passe_avant_tout()
    {
        Assert.Equal("banque", Cles(CasArnaque.Argent)[0]);
        Assert.Equal(["banque", "couper"], Cles(CasArnaque.Main | CasArnaque.Argent | CasArnaque.Fichier)[..2]);
        Assert.DoesNotContain("banque", Cles(CasArnaque.Main | CasArnaque.Secret));
    }

    [Fact]
    public void On_coupe_internet_avant_de_nettoyer_et_on_nettoie_avant_de_changer_les_mots_de_passe()
    {
        var cles = Cles(CasArnaque.Main | CasArnaque.Secret);
        Assert.Equal("couper", cles[0]);
        Assert.True(cles.IndexOf("outil") < cles.IndexOf("analyse") && cles.IndexOf("analyse") < cles.IndexOf("mots") && cles.IndexOf("mots") < cles.IndexOf("sessions"));
    }

    /// <summary>Une page qui fait peur n'a rien fait au PC : ni plainte, ni réinstallation, ni mots de passe à changer.</summary>
    [Fact]
    public void Une_simple_page_n_affole_personne() => Assert.Equal(["fermer", "repondre", "sites"], Cles(CasArnaque.Page));

    [Fact]
    public void Un_mot_de_passe_donne_ne_fait_pas_reinstaller_windows()
    {
        var cles = Cles(CasArnaque.Secret);
        Assert.Contains("mots", cles);
        Assert.DoesNotContain("reinstaller", cles);
        Assert.DoesNotContain("couper", cles);
    }

    [Fact]
    public void Chaque_geste_n_y_est_qu_une_fois()
    {
        for (int cas = 0; cas < 32; cas++)
            Assert.Equal(Cles((CasArnaque)cas).Distinct(), Cles((CasArnaque)cas));
    }

    [Fact]
    public void L_outil_trouve_est_nomme()
    {
        Assert.Contains("AnyDesk", Arnaque.Gestes(CasArnaque.Main, ["AnyDesk"]).Single(g => g.Cle == "outil").Detail);
        Assert.Contains("n'en trouve pas", Arnaque.Gestes(CasArnaque.Main, []).Single(g => g.Cle == "outil").Detail);
    }

    // --- Ce qui est arrivé sur le PC ---

    [Fact]
    public void Rien_de_neuf_ne_dit_rien() => Assert.Empty(Arnaque.Rediger(new()
    {
        Programmes = [("Vieux programme", Hier.AddDays(-40)), ("Sans date", null)],
        Extensions = [("Traduction", "Firefox", Hier.AddDays(-90))],
        Sites = [new("Edge", "Default", "agenda.exemple", Hier.AddDays(-200)), new("Edge", "Default", "sans-date.exemple", null)],
    }, Hier.AddHours(15)));

    /// <summary>Windows ne note que le jour : installé « le 23 à 0 h » vaut pour toute la journée du 23.</summary>
    [Fact]
    public void Une_installation_du_jour_meme_compte()
    {
        var trace = Assert.Single(Arnaque.Rediger(new() { Programmes = [("Aide à distance", Hier), ("Ancien", Hier.AddDays(-1))] }, Hier.AddHours(15)));
        Assert.Equal(["Aide à distance, le 23/12/2026"], trace.Lignes);
    }

    [Fact]
    public void Une_prise_en_main_recente_ou_ouverte_alerte_et_passe_devant()
    {
        Niveau Pour(DateTime? date, bool ouvert) => Arnaque.Rediger(new() { Outils = [new("AnyDesk", true, date, ouvert, false)] }, Hier).Single().Niveau;
        Assert.Equal(Niveau.Alerte, Pour(Hier, false));
        Assert.Equal(Niveau.Alerte, Pour(Hier.AddDays(-300), true));
        Assert.Equal(Niveau.Information, Pour(Hier.AddDays(-300), false));

        var traces = Arnaque.Rediger(new() { Programmes = [("Navigateur", Hier)], Sites = [new("Edge", "Default", "alerte.exemple", Hier)] }, Hier);
        Assert.Equal([Niveau.Alerte, Niveau.Information], traces.Select(t => t.Niveau));
    }

    [Fact]
    public void Une_longue_liste_est_coupee_et_le_dit()
    {
        var trace = Assert.Single(Arnaque.Rediger(new() { Programmes = Enumerable.Range(1, 12).Select(i => ($"P{i:00}", (DateTime?)Hier)).ToList() }, Hier));
        Assert.Equal(9, trace.Lignes.Count);
        Assert.Equal("et 4 autres", trace.Lignes[^1]);
    }

    [Fact]
    public void Le_journal_ne_garde_que_ce_qui_ressemble_a_un_intrus()
    {
        var trace = Assert.Single(Arnaque.Rediger(new()
        {
            Journal = [new(Hier, "comptes", Gravite.Alerte, "Nouveau compte : invité"), new(Hier, "versions", Gravite.Attention, "Windows mis à jour"), new(Hier, "demarrage", Gravite.Information, "Retiré du démarrage")],
        }, Hier));
        Assert.StartsWith("Nouveau compte", Assert.Single(trace.Lignes));
        Assert.Equal(Niveau.Alerte, trace.Niveau);
    }

    /// <summary>L'adresse entière d'un téléchargement porte parfois un jeton qui ouvre un compte : seul le site se montre.</summary>
    [Fact]
    public void L_origine_d_un_fichier_se_limite_au_site()
    {
        Assert.Equal("aide.exemple", Arnaque.DeLaZone("[ZoneTransfer]\r\nZoneId=3\r\nReferrerUrl=https://www.aide.exemple/?jeton=secret\r\nHostUrl=https://autre.exemple/f.exe"));
        Assert.Equal("autre.exemple", Arnaque.DeLaZone("[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=https://autre.exemple/f.exe"));
        Assert.Equal("", Arnaque.DeLaZone("[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=about:internet"));
        Assert.Equal("", Arnaque.DeLaZone(""));
    }

    [Fact]
    public void Seuls_les_fichiers_capables_d_agir_et_recents_sont_montres()
    {
        var bac = Directory.CreateTempSubdirectory("hygie-arnaque-").FullName;
        try
        {
            foreach (var (nom, date) in new[] { ("aide.exe", Hier.AddHours(20)), ("photo.jpg", Hier.AddHours(20)), ("vieux.exe", Hier.AddDays(-9)), (@"Dossier\facture.pdf.LNK", Hier.AddHours(10)) })
            {
                var f = Path.Combine(bac, nom);
                Directory.CreateDirectory(Path.GetDirectoryName(f)!);
                File.WriteAllText(f, "");
                File.SetCreationTime(f, date);
            }
            File.WriteAllText(Path.Combine(bac, "aide.exe") + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=https://aide.exemple/x");
            var lus = Arnaque.FichiersArrives([bac, Path.Combine(bac, "absent")], Hier);
            Assert.Equal([("aide.exe", "aide.exemple"), ("facture.pdf.LNK", "")], lus.Select(f => (Path.GetFileName(f.Chemin), f.Origine)));
        }
        finally { Directory.Delete(bac, true); }
    }

    // --- Prise en main ---

    [Fact]
    public void Un_outil_se_reconnait_installe_ouvert_ou_pose_dans_les_telechargements()
    {
        var outils = PriseEnMain.Reunir([("AnyDesk", Hier), ("TeamViewer 15", null), ("Notepad++", Hier)], ["AnyDesk", "RustDesk", "explorer"], ["TeamViewer_Service"],
            [(@"C:\Users\moi\Downloads\UltraViewer_setup.exe", Hier), (@"C:\Users\moi\Downloads\jeu.exe", Hier)]);
        Assert.Equal(["AnyDesk", "TeamViewer", "RustDesk", "UltraViewer"], outils.Select(o => o.Nom));
        Assert.Equal((true, true, false), (outils[0].Installe, outils[0].Ouvert, outils[0].LanceSeul));
        Assert.True(outils[1].LanceSeul);
        Assert.False(outils[2].Installe);
        Assert.EndsWith("UltraViewer_setup.exe", outils[3].Chemin);
    }

    [Fact]
    public void L_assistance_de_windows_ne_compte_qu_ouverte()
    {
        Assert.Empty(PriseEnMain.Reunir([("Assistance rapide", null)], ["explorer"], [], []));
        Assert.True(Assert.Single(PriseEnMain.Reunir([], ["QuickAssist"], [], [])).Ouvert);
    }

    [Fact]
    public void Le_bureau_a_distance_se_lit_dans_le_registre()
    {
        var chemin = $@"Software\HygieEssais\{Guid.NewGuid():N}";
        using var racine = Registry.CurrentUser.CreateSubKey(chemin);
        try
        {
            Assert.False(PriseEnMain.BureauOuvert(racine));
            using var cle = racine.CreateSubKey(@"SYSTEM\CurrentControlSet\Control\Terminal Server");
            cle.SetValue("fDenyTSConnections", 1);
            Assert.False(PriseEnMain.BureauOuvert(racine));
            cle.SetValue("fDenyTSConnections", 0);
            Assert.True(PriseEnMain.BureauOuvert(racine));
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(chemin); }
    }

    /// <summary>Sur ce PC, sans rien en écrire : seulement que chaque lecture aboutit.</summary>
    [EssaiReel]
    public void Ce_pc_se_lit_en_entier()
    {
        var bilan = Arnaque.Examiner(DateTime.Today.AddDays(-30));
        Assert.Empty(bilan.NonLus);
        Assert.All(bilan.Traces, t => Assert.False(t.Titre.Length == 0 || t.Bouton.Length > 0 && t.Lien.Length == 0 && t.Chemin is null));
    }
}
