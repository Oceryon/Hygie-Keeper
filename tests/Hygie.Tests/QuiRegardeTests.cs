using Microsoft.Win32;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Securite;

namespace Hygie.Tests;

public sealed class QuiRegardeTests : IDisposable
{
    private static readonly DateTime Maintenant = new(2026, 12, 23, 15, 0, 0), Allumage = Maintenant.AddHours(-3);
    private readonly string _racine = $@"Software\HygieEssais-{Guid.NewGuid():N}";
    private readonly RegistryKey _moi, _tous;

    public QuiRegardeTests()
    {
        _moi = Registry.CurrentUser.CreateSubKey($@"{_racine}\moi");
        _tous = Registry.CurrentUser.CreateSubKey($@"{_racine}\tous");
    }

    public void Dispose()
    {
        _moi.Dispose();
        _tous.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_racine, false);
    }

    private void Noter(string cle, DateTime? debut = null, DateTime? fin = null, string? droit = null)
    {
        using var k = _moi.CreateSubKey(cle);
        if (debut is { } d)
        {
            k.SetValue("LastUsedTimeStart", d.ToFileTime(), RegistryValueKind.QWord);
            k.SetValue("LastUsedTimeStop", fin?.ToFileTime() ?? 0, RegistryValueKind.QWord);
        }
        if (droit is not null)
            k.SetValue("Value", droit);
    }

    private CapteurWindows Micro(bool tourne = true) =>
        QuiRegarde.Lire(_moi, _tous, Allumage, _ => tourne, f => f == "Appli_1" ? "Une application" : null).Single(c => c.Cle == "microphone");

    [Fact]
    public void Le_programme_qui_ecoute_en_ce_moment_passe_devant()
    {
        Noter(@"microphone\NonPackaged\C:#Outils#ancien.exe", Maintenant.AddMinutes(-5), Maintenant.AddMinutes(-4));
        Noter(@"microphone\NonPackaged\C:#Outils#appel.exe", Maintenant.AddMinutes(-30));
        var acces = Micro().Acces;
        Assert.Equal([@"C:\Outils\appel.exe", @"C:\Outils\ancien.exe"], acces.Select(a => a.Cle));
        Assert.True(acces[0].EnCours);
        Assert.Equal("En ce moment, depuis 30 min", QuiRegarde.Quand(acces[0], Maintenant));
        Assert.Equal("Aujourd'hui à 14:55, pendant 1 min", QuiRegarde.Quand(acces[1], Maintenant));
    }

    [Fact]
    public void Un_usage_coupe_avec_le_pc_ne_dure_plus()
    {
        Noter(@"microphone\NonPackaged\C:#Outils#appel.exe", Allumage.AddDays(-2));
        Assert.False(Micro().EnCours);
        Noter(@"microphone\NonPackaged\C:#Outils#appel.exe", Maintenant.AddMinutes(-30));
        Assert.False(Micro(tourne: false).EnCours);
        Assert.Equal("Aujourd'hui à 14:30", QuiRegarde.Quand(Micro(tourne: false).Acces.Single(), Maintenant));
    }

    [Fact]
    public void Deux_versions_d_un_programme_n_en_font_qu_un()
    {
        Noter(@"microphone\NonPackaged\C:#Outils#appel-1.2.3#appel.exe", Maintenant.AddDays(-40), Maintenant.AddDays(-40).AddMinutes(1));
        Noter(@"microphone\NonPackaged\C:#Outils#appel-1.3.0#appel.exe", Maintenant.AddDays(-1), Maintenant.AddDays(-1).AddMinutes(1));
        Assert.Contains("1.3.0", Micro().Acces.Single().Cle);
    }

    [Fact]
    public void Une_application_du_store_se_montre_si_elle_a_le_droit_ou_un_passe()
    {
        Noter(@"microphone\Appli_1", droit: "Allow");
        Noter(@"microphone\Autre.Muette_2", droit: "Prompt");
        Noter(@"microphone\Exemple.Dictaphone_3", Maintenant.AddDays(-9), Maintenant.AddDays(-9).AddSeconds(20), "Deny");
        var acces = Micro().Acces;
        Assert.Equal(2, acces.Count);
        Assert.Equal((false, true, "Dictaphone"), (acces[0].Permis, acces[0].Disparu, acces[0].Nom));
        Assert.Equal((true, "Une application", "En a le droit, ne s'en est jamais servi"), (acces[1].Permis, acces[1].Nom, QuiRegarde.Quand(acces[1], Maintenant)));
    }

    [Fact]
    public void Un_capteur_coupe_pour_le_pc_l_est_pour_tous()
    {
        Noter(@"microphone\Appli_1", Maintenant.AddDays(-1), Maintenant.AddDays(-1), "Allow");
        Assert.True(Micro() is { Ouvert: true, BureauOuvert: true } && Micro().Acces.Single().Permis);
        Noter(@"microphone\NonPackaged", droit: "Deny");
        Assert.True(Micro() is { Ouvert: true, BureauOuvert: false });
        using (var k = _tous.CreateSubKey("microphone"))
            k.SetValue("Value", "Deny");
        Assert.True(Micro() is { Ouvert: false, BureauOuvert: false });
        Assert.False(Micro().Acces.Single().Permis);
    }

    [Fact]
    public void Les_extensions_posees_par_un_autre_programme_passent_devant()
    {
        ExtensionNavigateur Une(string nom, OrigineExtension origine, bool active = true, bool tout = true) =>
            new("Navigateur", "Default", nom, nom, "1", active, Maintenant, origine, "", tout);
        var vues = QuiRegarde.ToutVoir([Une("choisie", OrigineExtension.Boutique), Une("glissee", OrigineExtension.AutreProgramme), Une("eteinte", OrigineExtension.Dossier, active: false),
            Une("discrete", OrigineExtension.AutreProgramme, tout: false), Une("fournie", OrigineExtension.Navigateur)]);
        Assert.Equal(["glissee", "choisie"], vues.Select(e => e.Nom));
    }

    [Fact]
    public void Chaque_capteur_suivi_a_un_titre() => Assert.Equal(Hygie.Coeur.Supervision.Releves.Capteurs.Length, QuiRegarde.Lire(null, null, Allumage, _ => false, _ => null).Count);
}
