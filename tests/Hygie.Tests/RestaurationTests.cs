using Microsoft.Win32;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

[Collection("Sauvegardes")]
public sealed class RestaurationTests : IDisposable
{
    private readonly string _cheminCle = @"Software\Hygie.Tests\" + Guid.NewGuid().ToString("N");
    private readonly string _bac = Path.Combine(Path.GetTempPath(), "Hygie.Tests", Guid.NewGuid().ToString("N"));
    private readonly string _ancienDossier = Sauvegardes.Dossier;

    public RestaurationTests()
    {
        Directory.CreateDirectory(_bac);
        Sauvegardes.Dossier = Path.Combine(_bac, "sauvegardes");
    }

    public void Dispose()
    {
        Sauvegardes.Dossier = _ancienDossier;
        Registry.CurrentUser.DeleteSubKeyTree(_cheminCle, throwOnMissingSubKey: false);
        Directory.Delete(_bac, recursive: true);
    }

    [Fact]
    public async Task Une_cle_supprimee_revient_a_l_identique()
    {
        using (var cle = Registry.CurrentUser.CreateSubKey(_cheminCle + @"\Logiciel"))
        {
            cle.SetValue("Texte", "accentué « é » et \\ et \"");
            cle.SetValue("Nombre", -1, RegistryValueKind.DWord);
            cle.SetValue("Chemin", @"%TEMP%\x", RegistryValueKind.ExpandString);
            cle.SetValue("Liste", new[] { "a", "b" }, RegistryValueKind.MultiString);
            cle.SetValue("Octets", new byte[] { 1, 2, 255 }, RegistryValueKind.Binary);
            using var sous = cle.CreateSubKey("Sous");
            sous.SetValue("", "défaut");
        }
        Sauvegardes.ExporterCle(Registry.CurrentUser, _cheminCle + @"\Logiciel", "restes-Logiciel");
        Registry.CurrentUser.DeleteSubKeyTree(_cheminCle + @"\Logiciel");

        var sauvegarde = Assert.Single(Restauration.Lister());
        Assert.Equal("restes-Logiciel", sauvegarde.Nom);
        Assert.Equal(TypeSauvegarde.Registre, sauvegarde.Type);
        Assert.False(sauvegarde.NecessiteAdmin);
        Assert.StartsWith(@"HKEY_CURRENT_USER\" + _cheminCle, sauvegarde.Contenu);
        Assert.True((DateTime.Now - sauvegarde.Date).TotalMinutes < 1);

        Assert.True(await Restauration.RestaurerAsync(sauvegarde));

        using var revenue = Registry.CurrentUser.OpenSubKey(_cheminCle + @"\Logiciel")!;
        Assert.Equal("accentué « é » et \\ et \"", revenue.GetValue("Texte"));
        Assert.Equal(-1, revenue.GetValue("Nombre"));
        Assert.Equal(@"%TEMP%\x", revenue.GetValue("Chemin", null, RegistryValueOptions.DoNotExpandEnvironmentNames));
        Assert.Equal(new[] { "a", "b" }, revenue.GetValue("Liste"));
        Assert.Equal(new byte[] { 1, 2, 255 }, revenue.GetValue("Octets"));
        using var revenueSous = revenue.OpenSubKey("Sous")!;
        Assert.Equal("défaut", revenueSous.GetValue(""));
    }

    [Fact]
    public void Une_cle_de_la_machine_demande_l_administrateur()
    {
        Directory.CreateDirectory(Sauvegardes.Dossier);
        File.WriteAllText(Path.Combine(Sauvegardes.Dossier, "x-20261214-101112-131.reg"),
            "Windows Registry Editor Version 5.00\r\n\r\n[HKEY_LOCAL_MACHINE\\Software\\X]\r\n", System.Text.Encoding.Unicode);
        File.WriteAllText(Path.Combine(Sauvegardes.Dossier, "note.txt"), "pas une sauvegarde");
        var s = Assert.Single(Restauration.Lister());
        Assert.True(s.NecessiteAdmin);
        Assert.Equal("x", s.Nom);
        Assert.Equal(new DateTime(2026, 12, 14, 10, 11, 12), s.Date);
    }

    [Theory]
    [InlineData("<Task><RegistrationInfo><URI>\\Editeur\\Maj</URI></RegistrationInfo></Task>", @"\Editeur\Maj")]
    [InlineData("<Task><RegistrationInfo /></Task>", @"\Ma tâche")]
    public void Retrouve_l_emplacement_d_une_tache(string xml, string attendu)
    {
        var fichier = Path.Combine(_bac, "t.xml");
        File.WriteAllText(fichier, xml, System.Text.Encoding.Unicode);
        Assert.Equal(attendu, Restauration.CheminTache(fichier, "tache-Ma tâche"));
    }

    [Fact]
    public void Relit_les_journaux_et_y_cherche_un_fichier()
    {
        using (var journal = JournalNettoyage.Ouvrir(_bac))
        {
            journal.Ecrire("# nettoyage planifié");
            journal.Ecrire("supprimé\t1000\tC:\\Temp\\Rapport annuel.tmp");
            journal.Ecrire("supprimé\t24\tC:\\Temp\\autre.tmp");
            journal.Ecrire("ignoré\t5\tC:\\Temp\\verrou.tmp");
            journal.Ecrire("# bilan : 1024 octets");
        }
        var resume = Assert.Single(LectureJournaux.Lister(_bac));
        Assert.Equal(("Nettoyage planifié", 2, 1, 1024L), (resume.Origine, resume.Supprimes, resume.Ignores, resume.Octets));
        Assert.Equal(3, LectureJournaux.Lire(resume).Count);
        Assert.Equal(@"C:\Temp\Rapport annuel.tmp", Assert.Single(LectureJournaux.Chercher("rapport", _bac)).Chemin);
        Assert.Empty(LectureJournaux.Chercher("introuvable", _bac));
    }
}
