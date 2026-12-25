using System.Diagnostics;
using Hygie.Coeur.Confidentialite;
using Hygie.Coeur.Depannage;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Systeme;
using Windows.Graphics.Imaging;
using Xunit.Abstractions;

namespace Hygie.Tests;

/// <summary>Sur les vrais fichiers de ce PC, sans rien y écrire. Des nombres seulement : aucun nom, aucun texte lu.</summary>
public class MesuresDuTexteTests(ITestOutputHelper sortie)
{
    private static List<FileInfo> Prendre(IEnumerable<string> dossiers, int nombre, params string[] extensions) =>
        dossiers.Where(Directory.Exists).SelectMany(d => ExplorateurFichiers.Fichiers(new DirectoryInfo(d), "*", true, CancellationToken.None, FichierPerdu.Ecarte))
            .Where(f => extensions.Contains(f.Extension.ToLowerInvariant()) && !CopieSauvegarde.EstEnLigne(f)).OrderBy(f => f.FullName.GetHashCode()).Take(nombre).ToList();

    [EssaiReel("HYGIE_MESURES")]
    public async Task Texte_VitesseSurCePc()
    {
        foreach (var (genre, extensions) in new[] { ("images", new[] { ".jpg", ".jpeg", ".png" }), ("PDF", [".pdf"]), ("documents", [".docx", ".xlsx", ".pptx", ".odt", ".txt"]) })
        {
            var fichiers = Prendre(TexteEcrit.DossiersDOrigine(), 40, extensions).Where(TexteEcrit.SeLit).ToList();
            var (lus, vides, durees) = (0, 0, new List<double>());
            foreach (var f in fichiers)
            {
                long depart = Stopwatch.GetTimestamp();
                var texte = await TexteEcrit.LireAsync(f);
                durees.Add(Stopwatch.GetElapsedTime(depart).TotalMilliseconds);
                if (texte is not null) lus++;
                if (texte is { } t && string.IsNullOrWhiteSpace(t)) vides++;
            }
            durees.Sort();
            sortie.WriteLine($"{genre} : {lus} lus sur {fichiers.Count}, {vides} sans texte ; {(durees.Count == 0 ? 0 : durees[durees.Count / 2]):N0} ms au milieu, {(durees.Count == 0 ? 0 : durees[^1]):N0} ms au pire");
        }
        var tous = TexteEcrit.DossiersDOrigine().SelectMany(d => ExplorateurFichiers.Fichiers(new DirectoryInfo(d), "*", true, CancellationToken.None, FichierPerdu.Ecarte)).Where(TexteEcrit.SeLit).ToList();
        sortie.WriteLine($"À lire en tout : {tous.Count}, dont {string.Join(", ", tous.GroupBy(f => f.Extension.ToLowerInvariant()).OrderByDescending(g => g.Count()).Take(8).Select(g => $"{g.Key} {g.Count()}"))}");
    }

    /// <summary>La copie d'une vraie photo doit se peindre au point près comme l'original.</summary>
    [EssaiReel("HYGIE_MESURES")]
    public async Task Envoi_VraisFichiers()
    {
        var bac = Directory.CreateTempSubdirectory("hygie-mesure-").FullName;
        try
        {
            foreach (var extensions in new[] { new[] { ".jpg", ".jpeg" }, [".png"], [".heic"], [".mp4", ".mov"], [".docx", ".xlsx", ".pptx"], [".odt", ".ods"], [".pdf"] })
            {
                var fichiers = Prendre(FichierPerdu.DossiersPersonnels(), 40, extensions).Where(f => f.Length < 60 << 20).ToList();
                var (refuses, lieux, bavards, copies, pareilles, ratees) = (0, 0, 0, 0, 0, new List<string>());
                foreach (var f in fichiers)
                {
                    var lu = AvantDEnvoyer.Examiner(f.FullName);
                    if (lu.Refus.Length > 0) { refuses++; ratees.Add(lu.Refus); }
                    if (lu.Infos.Any(i => i.Genre == GenreCache.Lieu)) lieux++;
                    if (lu.Infos.Count > 0) bavards++;
                    if (!lu.Nettoyable) continue;
                    var ici = Path.Combine(bac, $"{Guid.NewGuid():N}{f.Extension}");
                    File.Copy(f.FullName, ici);
                    try
                    {
                        var copie = AvantDEnvoyer.FaireLaCopie(ici);
                        copies++;
                        if (extensions[0] is ".jpg" or ".png" or ".heic") { if (Enumerable.SequenceEqual(await Peindre(ici), await Peindre(copie))) pareilles++; else ratees.Add("peinture différente"); }
                        else if (FichiersAbimes.Examiner(new FileInfo(copie)) is { } degat) ratees.Add($"copie {degat}"); else pareilles++;
                    }
                    catch (IOException e) { ratees.Add(e.Message); }
                }
                sortie.WriteLine($"{extensions[0]} : {fichiers.Count} lus, {refuses} refusés, {bavards} bavards dont {lieux} avec un lieu ; {copies} copies, {pareilles} pareilles. {string.Join(" | ", ratees.GroupBy(r => r).Select(g => $"{g.Count()} x {g.Key}").Take(5))}");
            }
        }
        finally { Directory.Delete(bac, recursive: true); }
    }

    private static async Task<byte[]> Peindre(string fichier)
    {
        using var flux = File.OpenRead(fichier);
        try
        {
            var d = await BitmapDecoder.CreateAsync(flux.AsRandomAccessStream());
            return (await d.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, new(), ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage)).DetachPixelData();
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or ArgumentException) { return [1]; }
    }

    /// <summary>Un nom juste ne doit pas être mis en cause : chaque faux reproche se verrait ici.</summary>
    [EssaiReel("HYGIE_MESURES")]
    public void Resistance_VraisFichiers()
    {
        var fichiers = FichierPerdu.DossiersPersonnels().Where(Directory.Exists).SelectMany(d => ExplorateurFichiers.Fichiers(new DirectoryInfo(d), "*", true, CancellationToken.None, FichierPerdu.Ecarte)).Where(f => !CopieSauvegarde.EstEnLigne(f)).OrderBy(f => f.FullName.GetHashCode()).Take(3000).ToList();
        var vus = new Dictionary<string, int>();
        long depart = Stopwatch.GetTimestamp();
        foreach (var f in fichiers)
        {
            GenreContenu? c = null;
            try { c = Contenus.Lire(f.FullName); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            foreach (var o in FichierQuiResiste.Juger(new(f.FullName, f.Length, c, true, null, false, false, false), false))
                vus[$"{o.Genre} {f.Extension.ToLowerInvariant()} -> {c?.Genre}"] = vus.GetValueOrDefault($"{o.Genre} {f.Extension.ToLowerInvariant()} -> {c?.Genre}") + 1;
        }
        sortie.WriteLine($"{fichiers.Count} fichiers en {Stopwatch.GetElapsedTime(depart).TotalSeconds:N1} s : {string.Join(" | ", vus.OrderByDescending(v => v.Value).Take(15).Select(v => $"{v.Value} x {v.Key}"))}");
        sortie.WriteLine("Favoris : " + string.Join(", ", Favoris.Lister().Select(f => $"{f.Navigateur} {f.Sites}")));
    }
}
