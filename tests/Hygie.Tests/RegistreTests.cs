using Hygie.Coeur.Optimisation;
using Microsoft.Win32;
using Hygie.Coeur.Registre;
using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

[Collection("Sauvegardes")]
public sealed class RegistreTests : IDisposable
{
    private const string AppPaths = @"Software\Microsoft\Windows\CurrentVersion\App Paths\";
    private const string Classes = @"Software\Classes\";
    private const string MuiCache = Classes + @"Local Settings\Software\Microsoft\Windows\Shell\MuiCache";

    private readonly string _cheminCle = @"Software\Hygie.Tests\" + Guid.NewGuid().ToString("N");
    private readonly string _bac = Path.Combine(Path.GetTempPath(), "Hygie.Tests", Guid.NewGuid().ToString("N"));
    private readonly string _ancienDossier = Sauvegardes.Dossier;
    private readonly RegistryKey _utilisateur;
    private readonly RegistryKey _machine;
    private readonly string _present;
    private readonly string _absent;

    public RegistreTests()
    {
        Directory.CreateDirectory(_bac);
        Sauvegardes.Dossier = Path.Combine(_bac, "sauvegardes");
        _utilisateur = Registry.CurrentUser.CreateSubKey(_cheminCle + @"\U");
        _machine = Registry.CurrentUser.CreateSubKey(_cheminCle + @"\M");
        _present = Path.Combine(_bac, "présent.exe");
        File.WriteAllText(_present, "");
        _absent = Path.Combine(_bac, "parti", "absent.exe");
    }

    public void Dispose()
    {
        Sauvegardes.Dossier = _ancienDossier;
        _utilisateur.Dispose();
        _machine.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_cheminCle, throwOnMissingSubKey: false);
        Directory.Delete(_bac, recursive: true);
    }

    private static void Ecrire(RegistryKey racine, string cle, string nom, object valeur)
    {
        using var k = racine.CreateSubKey(cle);
        k.SetValue(nom, valeur);
    }

    private IReadOnlyList<EntreeRegistre> Analyser() => new NettoyageRegistre(new SourcesRegistre(_utilisateur, _machine)).Analyser();

    private void Remplir()
    {
        Ecrire(_utilisateur, AppPaths + "present.exe", "", $"\"{_present}\"");
        Ecrire(_utilisateur, AppPaths + "absent.exe", "", $"\"{_absent}\"");
        Ecrire(_machine, AppPaths + "machine.exe", "", _absent);
        Ecrire(_utilisateur, Classes + @"Applications\absent.exe\shell\open\command", "", $"\"{_absent}\" \"%1\"");
        Ecrire(_utilisateur, Classes + @"Applications\mixte.exe\shell\open\command", "", $"\"{_absent}\" \"%1\"");
        Ecrire(_utilisateur, Classes + @"Applications\mixte.exe\shell\edit\command", "", $"\"{_present}\" \"%1\"");
        Ecrire(_utilisateur, Classes + ".orphelin", "", "Type.Disparu");
        Ecrire(_utilisateur, Classes + ".riche", "", "Type.Disparu");
        Ecrire(_utilisateur, Classes + ".riche", "Content Type", "text/plain");
        Ecrire(_utilisateur, Classes + ".bon", "", "Type.Present");
        Ecrire(_machine, Classes + "Type.Present", "", "Type présent");
        Ecrire(_utilisateur, MuiCache, _absent + ".FriendlyAppName", "Parti");
        Ecrire(_utilisateur, MuiCache, _present + ".FriendlyAppName", "Présent");
        Ecrire(_utilisateur, MuiCache, "LangID", new byte[] { 1 });
    }

    [Fact]
    public void Oublie_les_traces_d_un_dossier_et_rien_d_autre()
    {
        foreach (var nom in new[] { @"C:\Depot\a.exe.FriendlyAppName", @"c:\depot\A.exe.ApplicationCompany", @"C:\Depot2\b.exe.FriendlyAppName", "LangID" })
            Ecrire(_utilisateur, MuiCache, nom, "x");

        Assert.Equal(2, NettoyageRegistre.Oublier(@"C:\Depot", _utilisateur));

        using var apres = _utilisateur.OpenSubKey(MuiCache)!;
        Assert.Equal([@"C:\Depot2\b.exe.FriendlyAppName", "LangID"], apres.GetValueNames().Order());
    }

    [Theory]
    [InlineData(0, Niveau.Bon)]
    [InlineData(4, Niveau.Bon)]
    [InlineData(50, Niveau.Information)]
    public void L_accueil_ne_signale_pas_une_poignee_d_entrees(int nombre, Niveau attendu) => Assert.Equal(attendu, VerificationGenerale.EntreesRegistre(nombre).Niveau);

    [Fact]
    public void Ne_trouve_que_ce_qui_pointe_vers_rien()
    {
        Remplir();
        var entrees = Analyser();
        Assert.Equal(
            new[]
            {
                (NettoyageRegistre.CheminsApplications.Id, AppPaths + "absent.exe", null),
                (NettoyageRegistre.CheminsApplications.Id, AppPaths + "machine.exe", null),
                (NettoyageRegistre.Extensions.Id, Classes + ".orphelin", null),
                (NettoyageRegistre.Extensions.Id, Classes + ".riche", ""),
                (NettoyageRegistre.NomsMemorises.Id, MuiCache, _absent + ".FriendlyAppName"),
                (NettoyageRegistre.OuvrirAvec.Id, Classes + @"Applications\absent.exe", null),
            }.Order(),
            entrees.Select(e => (e.Famille.Id, e.SousCle, e.Valeur)).Order());
        Assert.Equal([AppPaths + "machine.exe"], entrees.Where(e => e.NecessiteAdmin).Select(e => e.SousCle));
    }

    [Fact]
    public async Task Retire_apres_sauvegarde_puis_restaure_tout()
    {
        Remplir();
        var entrees = Analyser();
        var bilan = NettoyageRegistre.Retirer(entrees);

        Assert.Equal((entrees.Count, 0, 2), (bilan.Retirees, bilan.Laissees, bilan.Sauvegardes.Count));
        Assert.Empty(Analyser());
        using (var riche = _utilisateur.OpenSubKey(Classes + ".riche"))
            Assert.Equal("text/plain", riche!.GetValue("Content Type"));
        using (var mui = _utilisateur.OpenSubKey(MuiCache))
            Assert.Equal(2, mui!.ValueCount);

        foreach (var s in Restauration.Lister())
            Assert.True(await Restauration.RestaurerAsync(s));
        Assert.Equal(entrees.Select(e => e.Emplacement).Order(), Analyser().Select(e => e.Emplacement).Order());
    }

    [Theory]
    [InlineData(@"programme.exe")]                    // relatif : rien à affirmer
    [InlineData(@"\\serveur\partage\x.exe")]          // réseau
    [InlineData(@"%VARIABLE_INCONNUE%\x.exe")]        // variable non résolue
    [InlineData(@"C:\Program Files\WindowsApps\Editeur.Appli_1.0_x64__abc\x.exe")] // dossier illisible
    [InlineData(@"C:\Windows\System32\notepad.exe")]  // présent
    [InlineData(@"C:\Windows\SystemApps\Absent\x.exe")] // dossier de Windows
    [InlineData("")]
    public void N_affirme_pas_une_absence_qu_il_ne_peut_pas_verifier(string chemin)
    {
        // En administrateur sur un Windows Server, comme chez GitHub, ce dossier se lit : l'absence y est certaine.
        if (chemin.Contains("WindowsApps") && Lisible(@"C:\Program Files\WindowsApps"))
            return;
        Assert.False(NettoyageRegistre.CibleAbsente(chemin));

        static bool Lisible(string dossier)
        {
            try { return Directory.EnumerateFileSystemEntries(dossier).Any() || true; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        }
    }

    [Fact]
    public void Un_lecteur_debranche_ne_vaut_pas_absence()
    {
        var libre = Enumerable.Range('D', 'Z' - 'D' + 1).Select(c => (char)c).First(c => !Directory.Exists(c + @":\"));
        Assert.False(NettoyageRegistre.CibleAbsente($@"{libre}:\Jeux\x.exe"));
    }
}
