using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Securite;

namespace Hygie.Tests;

/// <summary>La fiche sera lue un mauvais jour, par quelqu'un d'inquiet, sans Hygie pour l'expliquer.</summary>
public sealed class SecoursTests : IDisposable
{
    private const string Identifiant = "4F2A91C7-0D3B-4E6F-8A11-22B3C4D5E6F7";
    private static readonly DateTime Jour = new(2026, 12, 25, 10, 0, 0);
    private readonly string _bac = Directory.CreateTempSubdirectory("hygie-secours-").FullName;

    public void Dispose() => Directory.Delete(_bac, recursive: true);

    private static EtatDuPc Pc(EtatChiffrement chiffre = EtatChiffrement.Protege, EtatReparation reparation = EtatReparation.EnPlace, CleNotee? notee = null, DateTime? cle = null, params ReglageSauvegarde[] sauvegardes) =>
        new("SALON", "Dell XPS", ("Dell", "https://www.dell.com/support/home"), reparation, cle, [new("C:", "c", chiffre, chiffre == EtatChiffrement.Protege ? [Identifiant] : [], true)],
            notee is null ? new Dictionary<string, CleNotee>() : new() { ["c"] = notee }, sauvegardes);

    [Theory]
    [InlineData("""<?xml version="1.0" encoding="utf-8"?><WindowsRE version="2.0"><InstallState state="1" /></WindowsRE>""", EtatReparation.EnPlace)]
    [InlineData("""<WindowsRE version="2.0"><InstallState state="0" /></WindowsRE>""", EtatReparation.Eteinte)]
    [InlineData("""<WindowsRE version="2.0" />""", EtatReparation.Inconnue)]
    [InlineData("""<!DOCTYPE a [<!ENTITY b "1">]><WindowsRE><InstallState state="&b;" /></WindowsRE>""", EtatReparation.Inconnue)]
    [InlineData("rien de lisible", EtatReparation.Inconnue)]
    public void L_etat_se_lit_dans_le_fichier_de_Windows(string contenu, EtatReparation attendu)
    {
        var fichier = Path.Combine(_bac, "ReAgent.xml");
        File.WriteAllText(fichier, contenu);

        Assert.Equal(attendu, Secours.LireReparation(fichier));
        Assert.Equal(EtatReparation.Inconnue, Secours.LireReparation(fichier + ".absent"));
        Assert.Equal(attendu == EtatReparation.Eteinte ? 1 : 0, Secours.Points(attendu).Count);
    }

    [Fact]
    public void Une_cle_se_reconnait_a_ce_qu_elle_demarre()
    {
        void Poser(string relatif)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(_bac, relatif))!);
            File.WriteAllText(Path.Combine(_bac, relatif), "x");
        }
        Poser(@"sources\boot.wim");
        Assert.Null(Secours.LireCle(_bac, () => "ESD-USB"));
        Poser(@"EFI\Boot\bootx64.efi");
        File.SetLastWriteTime(Path.Combine(_bac, @"sources\boot.wim"), Jour);

        Assert.Equal(Jour, Secours.LireCle(_bac, () => "ESD-USB")!.Faite);
        Assert.Null(Secours.LireCle(Path.Combine(_bac, "absent"), () => ""));
    }

    [Fact]
    public void La_fiche_dit_ou_est_la_cle_et_jamais_ses_chiffres()
    {
        var texte = Secours.Texte(Pc(notee: new() { Identifiant = Identifiant, Date = Jour.AddDays(-30) }, cle: Jour.AddDays(-10),
            sauvegardes: new ReglageSauvegarde { Volume = "e", Description = "le disque E: Sauvegarde", Derniere = Jour.AddDays(-1) }), Jour);

        Assert.Contains("du disque C: (identifiant 4F2A91C7)", texte);
        Assert.DoesNotContain("4F2A91C7-", texte);
        Assert.Contains("Mise à l'abri le 25/11/2026", texte);
        Assert.Contains("tapotant F12", texte);
        Assert.Contains("Hygie en a vu une le 15/12/2026", texte);
        Assert.Contains("Copiés sur le disque E: Sauvegarde, la dernière fois le 24/12/2026.", texte);
        Assert.DoesNotContain("éteinte", texte);
    }

    [Fact]
    public void Un_pc_nu_a_une_fiche_utile_quand_meme()
    {
        var texte = Secours.Texte(Pc(EtatChiffrement.PasChiffre, EtatReparation.Eteinte) with { Fabricant = null, Modele = "" }, Jour);

        Assert.Contains("C: n'est pas chiffré", texte);
        Assert.DoesNotContain("48 chiffres", texte);
        Assert.Contains("Elle était éteinte", texte);
        Assert.Contains("Aucune sauvegarde réglée", texte);
        Assert.Contains("selon la marque", texte);
        Assert.DoesNotContain(", ,", texte);
    }

    [Theory]
    [InlineData("Dell Inc.", "XPS 8960", "Dell Inc.", "0H3K", "Dell XPS 8960")]
    [InlineData("Gigabyte Technology Co., Ltd.", "B550", "Gigabyte Technology Co., Ltd.", "B550", "Gigabyte B550")]
    [InlineData("To be filled by O.E.M.", "To be filled by O.E.M.", "ASRock", "X570", "ASRock X570")]
    [InlineData("HP", "HP Pavilion", "HP", "8A", "HP Pavilion")]
    public void Le_modele_porte_sa_marque_une_fois(string pc, string modele, string carte, string modeleCarte, string attendu) =>
        Assert.Equal(attendu, Bios.Modele(new(pc, modele, carte, modeleCarte, "F1", null)));
}
