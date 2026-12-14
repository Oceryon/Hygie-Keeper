using System.Diagnostics;
using NettoyeurPC.Coeur.Nettoyage;
using NettoyeurPC.Coeur.Surveillance;

namespace NettoyeurPC.Tests;

[Collection("Historique")]
public sealed class SurveillanceTests : IDisposable
{
    private readonly string _bac = Path.Combine(Path.GetTempPath(), "NettoyeurPC.Tests", Guid.NewGuid().ToString("N"));
    private readonly string _ancienHistorique = Historique.Fichier;

    public SurveillanceTests()
    {
        Directory.CreateDirectory(_bac);
        Historique.Fichier = Path.Combine(_bac, "historique.tsv");
    }

    public void Dispose()
    {
        Historique.Fichier = _ancienHistorique;
        Directory.Delete(_bac, recursive: true);
    }

    private CategorieDossiers Categorie(string nom, bool cochee = true, bool admin = false, string[]? bloquants = null)
    {
        var dossier = Directory.CreateDirectory(Path.Combine(_bac, nom)).FullName;
        File.WriteAllBytes(Path.Combine(dossier, "f.tmp"), new byte[10]);
        return new CategorieDossiers(nom, nom, "", "g", () => [new CibleDossier(dossier)], cochee, admin, bloquants);
    }

    [Fact]
    public void Le_nettoyage_automatique_ne_prend_aucun_risque()
    {
        var moi = Process.GetCurrentProcess().ProcessName;
        var categories = new[]
        {
            Categorie("ordinaire"),
            Categorie("decochee", cochee: false),
            Categorie("admin", admin: true),
            Categorie("ouverte", bloquants: [moi]),
        };

        var bilan = NettoyageAutomatique.Executer(categories, estAdmin: false, null, CancellationToken.None);

        Assert.Equal(10, bilan.Octets);
        Assert.Equal(1, bilan.Elements);
        Assert.False(File.Exists(Path.Combine(_bac, "ordinaire", "f.tmp")));
        foreach (var garde in new[] { "decochee", "admin", "ouverte" })
            Assert.True(File.Exists(Path.Combine(_bac, garde, "f.tmp")), garde);
        Assert.Single(bilan.Sautees);
    }

    [Fact]
    public void L_historique_se_relit_et_ignore_les_lignes_abimees()
    {
        Historique.Ajouter("Nettoyage", 1234, 5);
        File.AppendAllText(Historique.Fichier, "ligne cassée\n");
        Historique.Ajouter("Nettoyage\tplanifié", 10, 1);

        var entrees = Historique.Lire();

        Assert.Equal(2, entrees.Count);
        Assert.Equal(1234, entrees[0].Octets);
        Assert.Equal("Nettoyage planifié", entrees[1].Origine);
    }

    [Theory]
    [InlineData("2026-12-14T10:00:00", DayOfWeek.Sunday, 12, "2026-12-20T12:00:00")]
    [InlineData("2026-12-20T11:00:00", DayOfWeek.Sunday, 12, "2026-12-20T12:00:00")]
    [InlineData("2026-12-20T12:00:00", DayOfWeek.Sunday, 12, "2026-12-27T12:00:00")]
    [InlineData("2026-12-14T10:00:00", DayOfWeek.Monday, 9, "2026-12-21T09:00:00")]
    public void Calcule_le_prochain_creneau(string maintenant, DayOfWeek jour, int heure, string attendu) =>
        Assert.Equal(DateTime.Parse(attendu), NettoyagePlanifie.ProchainDebut(DateTime.Parse(maintenant), jour, heure));

    [Fact]
    public void Mesure_processeur_et_memoire()
    {
        var moniteur = new Moniteur();
        moniteur.Mesurer();
        Thread.Sleep(300);
        var etat = moniteur.Mesurer();

        Assert.InRange(etat.Cpu, 0, 100);
        Assert.True(etat.MemoireTotale > etat.MemoireUtilisee && etat.MemoireUtilisee > 0);
        Assert.Contains(etat.Programmes, p => p.Nom == Process.GetCurrentProcess().ProcessName);
    }

    [Theory]
    [InlineData(4, 17, "SSD NVMe")]
    [InlineData(3, 11, "Disque dur SATA")]
    [InlineData(0, 99, "Disque")]
    public void Nomme_le_type_de_disque(int media, int bus, string attendu) =>
        Assert.Equal(attendu, SanteDisques.Type(media, bus));
}
