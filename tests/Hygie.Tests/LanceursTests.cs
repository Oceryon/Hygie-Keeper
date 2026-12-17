using System.Security.AccessControl;
using System.Security.Principal;
using Hygie.Coeur.Demarrage;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Securite;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.Tests;

/// <summary>Services, pilotes et tâches : ceux que tout le monde peut détourner, et ceux que leur programme a laissés.</summary>
public sealed class LanceursTests : IDisposable
{
    private const string Services = @"SYSTEM\CurrentControlSet\Services\";

    private readonly string _bac = Directory.CreateTempSubdirectory("hygie-lanceurs-").FullName;
    private readonly string _cheminCle = @"Software\Hygie.Tests\" + Guid.NewGuid().ToString("N");
    private readonly RegistryKey _machine;

    public LanceursTests() => _machine = Registry.CurrentUser.CreateSubKey(_cheminCle);

    public void Dispose()
    {
        _machine.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_cheminCle, throwOnMissingSubKey: false);
        Directory.Delete(_bac, recursive: true);
    }

    private static string Systeme(string nom) => Path.Combine(Environment.SystemDirectory, nom);

    private string Fichier(string nom)
    {
        var chemin = Path.Combine(_bac, nom);
        File.WriteAllText(chemin, "");
        return chemin;
    }

    private void Service(string nom, string image, int type = 0x10, int debut = 2, string? valeur = null, string? charge = null)
    {
        using var cle = _machine.CreateSubKey(Services + nom);
        cle.SetValue("ImagePath", image);
        cle.SetValue("Type", type, RegistryValueKind.DWord);
        cle.SetValue("Start", debut, RegistryValueKind.DWord);
        if (valeur is null)
            return;
        using var parametres = cle.CreateSubKey("Parameters");
        parametres.SetValue(valeur, charge!);
    }

    // --- Points faibles ---

    [Fact]
    public void Le_script_d_une_tache_administrateur_est_regarde()
    {
        var script = Fichier("sauvegarde.ps1");
        var trouve = Assert.Single(PointsFaibles.DeTache("Sauvegarde", "powershell.exe", $"-NoProfile -File \"{script}\""));
        Assert.Equal("Script remplaçable, lancé par la tâche Sauvegarde", trouve.Titre);
        Assert.Equal(script, trouve.Chemin);
        // Un fichier donné à un programme ordinaire n'est pas exécuté par lui.
        Assert.Empty(PointsFaibles.DeTache("Lecture", "notepad.exe", $"\"{script}\""));
    }

    [Theory]
    [InlineData("ServiceDll")]
    [InlineData("Application")]
    public void Ce_que_charge_un_service_est_regarde(string valeur)
    {
        var charge = Fichier("charge.dll");
        Service("hote", $"{Systeme("svchost.exe")} -k groupe", valeur: valeur, charge: charge);
        var trouve = Assert.Single(PointsFaibles.Services(_machine));
        Assert.Equal(charge, trouve.Chemin);
    }

    [Fact]
    public void Le_script_d_un_service_est_regarde()
    {
        var script = Fichier("veille.bat");
        Service("veilleur", $"{Systeme("cmd.exe")} /c \"{script}\"");
        Assert.Equal("Script remplaçable, lancé par le service veilleur", Assert.Single(PointsFaibles.Services(_machine)).Titre);
    }

    [Fact]
    public void Un_programme_disparu_dont_on_peut_prendre_la_place_se_voit()
    {
        Service("parti", $"\"{Path.Combine(_bac, "ancien", "service.exe")}\" -auto");
        // Seul un administrateur écrit dans Program Files : ce reste-là n'est qu'un reste.
        Service("range", $"\"{Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), $"hygie-{Guid.NewGuid():N}", "x.exe")}\"");
        var trouve = Assert.Single(PointsFaibles.Services(_machine));
        Assert.Equal("Service sans programme : parti", trouve.Titre);
        Assert.True(trouve.Disparu);
        Assert.False(trouve.Reparable);
    }

    [Fact]
    public void Un_service_que_tous_peuvent_regler_se_voit_meme_desactive()
    {
        Service("regle", Systeme("svchost.exe"), debut: 4);
        Service("sain", Systeme("svchost.exe"));
        Assert.Empty(PointsFaibles.Services(_machine));
        Assert.Equal("Service que tout programme peut régler : regle", Assert.Single(PointsFaibles.Services(_machine, n => n == "regle")).Titre);

        using (var cle = _machine.OpenSubKey(Services + "regle", writable: true)!)
        {
            var droits = cle.GetAccessControl();
            droits.AddAccessRule(new RegistryAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), RegistryRights.SetValue, AccessControlType.Allow));
            cle.SetAccessControl(droits);
        }
        Assert.Single(PointsFaibles.Services(_machine));
    }

    [Theory]
    // Les droits ordinaires : lire et lancer pour les utilisateurs, tout pour les administrateurs et le système.
    [InlineData("D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWLOCRRC;;;IU)", false)]
    [InlineData("D:(A;;CCDCLCSWRPWPDTLOCRRC;;;WD)", true)]
    [InlineData("D:(A;;WD;;;AU)", true)]
    [InlineData("D:(D;;CCDCLCSWRPWPDTLOCRRC;;;WD)", false)]
    public void Les_droits_d_un_service_sont_compris(string droits, bool ouvert) => Assert.Equal(ouvert, ServicesTiers.OuvreATous(new RawSecurityDescriptor(droits)));

    [Fact]
    public void Aucun_service_de_Windows_n_est_accuse()
    {
        // Le 17/12/2026, le service d'impression l'était : son dossier appartient à un compte de service, pas aux programmes.
        var impression = Systeme(@"spool\drivers\x64\3\PrintConfig.dll");
        if (File.Exists(impression))
            Assert.False(Emplacement.EstRemplacable(impression));
        Assert.False(ServicesTiers.ReglableParTous("EventLog"));
    }

    // --- Restes ---

    [Fact]
    public void Services_et_pilotes_sans_programme_sont_listes()
    {
        Service("service", $"\"{Path.Combine(_bac, "a.exe")}\" -x");
        Service("pilote", @"\??\" + Path.Combine(_bac, "b.sys"), type: 1, debut: 3);
        Service("present", Fichier("c.exe"));
        // Les pilotes que Windows déclare sans les avoir installés sont son affaire.
        Service("windows", @"System32\drivers\n-existe-pas.sys", type: 1);
        Service("cle-usb", @"Q:\outil.exe");
        Assert.Equal([(GenreLanceur.Pilote, "pilote"), (GenreLanceur.Service, "service")], LanceursDisparus.DesServices(_machine).Select(l => (l.Genre, l.Cle)));
    }

    [Fact]
    public void Un_reste_qui_a_change_n_est_pas_retire() =>
        Assert.Throws<InvalidOperationException>(() => LanceursDisparus.Supprimer(new(GenreLanceur.Service, "EventLog", "Journal", @"C:\ancien\x.exe")));

    [Fact]
    public void Les_restes_d_un_programme_comptent_ses_lanceurs_et_le_dossier_vide_de_son_editeur()
    {
        var pf = Directory.CreateDirectory(Path.Combine(_bac, "pf")).FullName;
        var editeur = Directory.CreateDirectory(Path.Combine(pf, "Marque", "Autre", "vide")).Parent!.Parent!.FullName;
        var dossier = Path.Combine(editeur, "Outil");
        LanceurDisparu sien = new(GenreLanceur.Service, "outil", "Outil", Path.Combine(dossier, "service.exe")), autre = new(GenreLanceur.Tache, @"\x", "X", Path.Combine(_bac, "ailleurs.exe"));
        var recherche = new RechercheRestes(new InventaireProgrammes(new SourcesProgrammes(_machine, _machine)), [pf], () => [sien, autre]);
        var outil = new ProgrammeInstalle("Outil", "Marque SA", null, null, null, dossier, "", PorteeInstallation.Machine, "k");

        var restes = recherche.Chercher(outil);
        Assert.Equal([TypeReste.Dossier, TypeReste.Lanceur], restes.Select(r => r.Type));
        Assert.Equal(editeur, restes[0].Chemin);
        Assert.Same(sien, restes[1].Lanceur);

        // Un seul fichier suffit pour que le dossier de l'éditeur reste.
        File.WriteAllText(Path.Combine(editeur, "Autre", "a.txt"), "");
        Assert.DoesNotContain(recherche.Chercher(outil), r => r.Type == TypeReste.Dossier);
    }
}
