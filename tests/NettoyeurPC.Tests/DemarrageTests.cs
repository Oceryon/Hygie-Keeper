using Microsoft.Win32;
using NettoyeurPC.Coeur.Demarrage;

namespace NettoyeurPC.Tests;

/// <summary>
/// Tout se passe dans HKCU\Software\NettoyeurPC.Tests\{guid} et dans un dossier temporaire :
/// les deux jouent le rôle de HKCU, de HKLM et des dossiers Démarrage, sans rien toucher au vrai PC.
/// </summary>
public sealed class DemarrageTests : IDisposable
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Approuve = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved";

    private readonly string _cheminCle = @"Software\NettoyeurPC.Tests\" + Guid.NewGuid().ToString("N");
    private readonly RegistryKey _utilisateur;
    private readonly RegistryKey _machine;
    private readonly string _bac = Path.Combine(Path.GetTempPath(), "NettoyeurPC.Tests", Guid.NewGuid().ToString("N"));
    private readonly GestionnaireDemarrage _gestionnaire;

    public DemarrageTests()
    {
        _utilisateur = Registry.CurrentUser.CreateSubKey(_cheminCle + @"\utilisateur");
        _machine = Registry.CurrentUser.CreateSubKey(_cheminCle + @"\machine");
        Directory.CreateDirectory(Path.Combine(_bac, "demarrage-utilisateur"));
        Directory.CreateDirectory(Path.Combine(_bac, "demarrage-commun"));
        _gestionnaire = new GestionnaireDemarrage(new SourcesDemarrage(
            _utilisateur, _machine, Path.Combine(_bac, "demarrage-utilisateur"), Path.Combine(_bac, "demarrage-commun")));
    }

    public void Dispose()
    {
        _utilisateur.Dispose();
        _machine.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_cheminCle, throwOnMissingSubKey: false);
        Directory.Delete(_bac, recursive: true);
    }

    private static string Notepad => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "notepad.exe");

    [Fact]
    public void Lit_les_cles_Run_et_leur_etat()
    {
        using (var run = _utilisateur.CreateSubKey(Run))
        {
            run.SetValue("Actif", $"\"{Notepad}\" /min");
            run.SetValue("Desactive", Notepad);
        }
        using (var approuve = _utilisateur.CreateSubKey(Approuve + @"\Run"))
            approuve.SetValue("Desactive", Approbation.Valeur(false, DateTime.UtcNow), RegistryValueKind.Binary);

        var elements = _gestionnaire.Lister();

        var actif = Assert.Single(elements, e => e.Nom == "Actif");
        Assert.True(actif.EstActif);
        Assert.Equal(OrigineDemarrage.RegistreUtilisateur, actif.Origine);
        Assert.Equal(Notepad, actif.Executable, ignoreCase: true);
        Assert.False(actif.CibleIntrouvable);
        Assert.False(Assert.Single(elements, e => e.Nom == "Desactive").EstActif);
    }

    [Fact]
    public void Desactiver_puis_reactiver_ne_supprime_jamais_l_entree()
    {
        using (var run = _machine.CreateSubKey(Run))
            run.SetValue("Outil", Notepad);
        var element = Assert.Single(_gestionnaire.Lister());
        Assert.True(element.NecessiteAdmin);

        _gestionnaire.ChangerEtat(element, actif: false);
        Assert.False(Assert.Single(_gestionnaire.Lister()).EstActif);

        _gestionnaire.ChangerEtat(element, actif: true);
        Assert.True(Assert.Single(_gestionnaire.Lister()).EstActif);

        using var runApres = _machine.OpenSubKey(Run);
        Assert.Equal(Notepad, runApres!.GetValue("Outil"));
    }

    [Fact]
    public void Signale_une_entree_orpheline()
    {
        using (var run = _utilisateur.CreateSubKey(Run))
            run.SetValue("Disparu", @"C:\Programme qui n'existe plus\absent.exe --tray");

        var element = Assert.Single(_gestionnaire.Lister());

        Assert.True(element.CibleIntrouvable);
        Assert.Null(element.Editeur);
    }

    [Fact]
    public void Lit_le_dossier_Demarrage_et_ignore_desktop_ini()
    {
        var dossier = Path.Combine(_bac, "demarrage-utilisateur");
        File.WriteAllText(Path.Combine(dossier, "desktop.ini"), "");
        File.WriteAllText(Path.Combine(dossier, "script.cmd"), "@echo off");
        using (var approuve = _utilisateur.CreateSubKey(Approuve + @"\StartupFolder"))
            approuve.SetValue("script.cmd", Approbation.Valeur(false, DateTime.UtcNow), RegistryValueKind.Binary);

        var element = Assert.Single(_gestionnaire.Lister());

        Assert.Equal("script", element.Nom);
        Assert.Equal("script.cmd", element.Cle);
        Assert.Equal(OrigineDemarrage.DossierUtilisateur, element.Origine);
        Assert.False(element.EstActif);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(new byte[] { 0x02, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, true)]
    [InlineData(new byte[] { 0x06, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, true)]
    [InlineData(new byte[] { 0x03, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 }, false)]
    [InlineData(new byte[] { 0x01, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, false)]
    public void Lit_le_format_StartupApproved(byte[]? valeur, bool actif) =>
        Assert.Equal(actif, Approbation.EstActif(valeur));

    [Fact]
    public void Ecrit_le_format_StartupApproved_du_Gestionnaire_des_taches()
    {
        var date = new DateTime(2026, 12, 14, 20, 0, 0, DateTimeKind.Utc);
        var desactive = Approbation.Valeur(false, date);

        Assert.Equal(12, desactive.Length);
        Assert.Equal(0x03, desactive[0]);
        Assert.Equal(date.ToFileTimeUtc(), BitConverter.ToInt64(desactive, 4));
        Assert.Equal(new byte[] { 0x02, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, Approbation.Valeur(true, date));
    }

    [Theory]
    [InlineData("\"C:\\Program Files\\Outil\\outil.exe\" --min", "C:\\Program Files\\Outil\\outil.exe")]
    [InlineData("\"\"C:\\Program Files\\AMD\\cncmd.exe\"\" startwithdelay", "C:\\Program Files\\AMD\\cncmd.exe")]
    [InlineData("C:\\Program Files\\Outil\\outil.exe -x", "C:\\Program Files\\Outil\\outil.exe")]
    [InlineData("rundll32.exe shell32.dll,Control_RunDLL", "rundll32.exe")]
    [InlineData("", null)]
    public void Extrait_l_executable_d_une_commande(string commande, string? attendu) =>
        Assert.Equal(attendu, LigneCommande.Executable(commande));

    [Fact]
    public void Developpe_les_variables_d_environnement() =>
        Assert.Equal(Notepad, LigneCommande.Executable("%windir%\\notepad.exe /a"), ignoreCase: true);

    [Fact]
    public void Retrouve_un_executable_non_qualifie_dans_System32() =>
        Assert.Equal(Path.Combine(Environment.SystemDirectory, "rundll32.exe"), LigneCommande.Resoudre("rundll32.exe"), ignoreCase: true);
}
