using System.Diagnostics.Eventing.Reader;
using System.Runtime.InteropServices;
using Hygie.Coeur.Supervision;
using Hygie.Coeur.Systeme;
using Xunit.Abstractions;

namespace Hygie.Tests;

/// <summary>76 refus en une semaine sur un PC où personne ne s'était trompé : Edge essayait un mot de passe vide en s'ouvrant.</summary>
public sealed class MotDePasseRefuseTests(ITestOutputHelper sortie)
{
    private const string Faux = "-1073741718"; // 0xC000006A
    private static readonly string Edge = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe");

    [Fact]
    public void Un_navigateur_qui_s_ouvre_n_alerte_pas()
    {
        var vu = CatalogueSupervision.Refus("-", Faux, "2", "-", Edge, aLOuverture: true);

        Assert.Equal(Gravite.Information, vu.Gravite);
        Assert.StartsWith("Edge a vérifié", vu.Titre);
    }

    /// <summary>Le journal nomme parfois le programme par son volume, sans lettre de lecteur.</summary>
    [Fact]
    public void Il_se_reconnait_aussi_sous_le_nom_que_lui_donne_le_noyau()
    {
        var c = CheminDuNoyau.Volumes().First(v => v.Value.Equals(Edge[..2], StringComparison.OrdinalIgnoreCase)).Key;

        var vu = CatalogueSupervision.Refus("-", Faux, "2", "-", c + Edge[2..], aLOuverture: true);

        Assert.Equal((Gravite.Information, Edge), (vu.Gravite, vu.Chemin));
        Assert.Equal(Gravite.Attention, CatalogueSupervision.Refus("-", Faux, "2", "-", @"\Device\HarddiskVolume999" + Edge[2..], aLOuverture: true).Gravite);
        var svchost = c + Path.Combine(Environment.SystemDirectory, "svchost.exe")[2..];
        Assert.StartsWith("Au clavier de ce PC", CatalogueSupervision.Refus("-", Faux, "7", "127.0.0.1", svchost).Detail);
    }

    [Theory]
    [InlineData(false, "2", null)] // Ouvert depuis longtemps : il a pu demander le mot de passe.
    [InlineData(true, "10", null)] // Le Bureau à distance n'est pas le navigateur.
    [InlineData(true, "2", @"C:\Users\moi\AppData\Local\Temp\msedge.exe")] // N'importe quel programme peut prendre ce nom là.
    [InlineData(true, "2", @"C:\Program Files\..\Users\moi\msedge.exe")]
    [InlineData(true, "2", @"C:\Program Files\Outil\essai.exe")]
    public void Le_reste_alerte_toujours_et_nomme_le_programme(bool ouverture, string genre, string? programme)
    {
        var vu = CatalogueSupervision.Refus("-", Faux, genre, "-", programme ?? Edge, ouverture);

        Assert.Equal(Gravite.Attention, vu.Gravite);
        Assert.Contains($"Demandé par {Path.GetFileName(programme ?? Edge)}.", vu.Detail);
    }

    [Fact]
    public void Au_clavier_l_ecran_de_verrouillage_se_dit_comme_avant()
    {
        var vu = CatalogueSupervision.Refus("-", Faux, "7", "127.0.0.1", Path.Combine(Environment.SystemDirectory, "svchost.exe"), aLOuverture: false);

        Assert.Equal(Gravite.Attention, vu.Gravite);
        Assert.StartsWith("Au clavier de ce PC", vu.Detail);
        Assert.Null(vu.Chemin);
    }

    [Fact]
    public void L_ouverture_se_lit_au_numero_du_programme()
    {
        using var moi = System.Diagnostics.Process.GetCurrentProcess();
        var numero = $"0x{moi.Id:x}";

        Assert.True(CatalogueSupervision.VientDOuvrir(numero, moi.StartTime.AddSeconds(5)));
        Assert.False(CatalogueSupervision.VientDOuvrir($"{moi.Id}", moi.StartTime.AddMinutes(10)));
        Assert.True(CatalogueSupervision.VientDOuvrir("0x7ffffff1", DateTime.Now)); // Refermé depuis.
        Assert.False(CatalogueSupervision.VientDOuvrir("-", DateTime.Now));
    }

    /// <summary>Un vrai refus, sur un compte qui n'existe pas : Windows range bien le programme et son numéro là où Hygie les lit.</summary>
    [EssaiReel("HYGIE_ESSAI_ADMIN")]
    public void Windows_note_le_programme_qui_a_demande()
    {
        var compte = $"hygie{Random.Shared.Next(100_000, 999_999)}";
        Assert.False(LogonUser(compte, ".", "", 2, 0, out _));
        for (int i = 0; i < 20; i++, Thread.Sleep(250))
        {
            using var lecteur = new EventLogReader(new EventLogQuery("Security", PathType.LogName, "*[System[EventID=4625]]") { ReverseDirection = true });
            for (int n = 0; n < 20 && lecteur.ReadEvent() is { } e; n++)
                using (e)
                    if (SondeJournal.Propriete(e, 5) == compte)
                    {
                        Assert.Equal(Environment.ProcessPath, CheminDuNoyau.Traduire(SondeJournal.Propriete(e, 18)), ignoreCase: true);
                        Assert.True(CatalogueSupervision.VientDOuvrir(SondeJournal.Propriete(e, 17), System.Diagnostics.Process.GetCurrentProcess().StartTime));
                        return;
                    }
        }
        sortie.WriteLine("Ce Windows ne note pas les refus : rien à vérifier.");
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LogonUser(string compte, string domaine, string motDePasse, int genre, int fournisseur, out IntPtr jeton);
}
