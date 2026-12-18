using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Hygie.Coeur.Pilotes;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Optimisation;

public enum Niveau { Bon, Information, Alerte }

public sealed record Constat(string Sujet, string Detail, Niveau Niveau, string Conseil = "");

public sealed record Barrette(string Reference, int VitesseEnService, int VitesseAnnoncee)
{
    /// <summary>
    /// Vitesse de vente, lue dans la référence. Celle que la barrette annonce à Windows n'est que la
    /// vitesse standard : sans référence parlante, mieux vaut se taire que d'accuser le BIOS à tort.
    /// </summary>
    public int? VitessePrevue => Diagnostic.VitesseDeReference(Reference);
}

/// <summary>État du matériel qui bride un PC sans prévenir. Lecture seule ; aucune « note » globale.</summary>
public static partial class Diagnostic
{
    public static IReadOnlyList<Constat> Examiner(DateTime maintenant)
    {
        var constats = new List<Constat>();
        Essayer("Mémoire", () => constats.Add(Memoire(Barrettes())));
        Essayer("Carte graphique", () =>
        {
            foreach (var g in PilotesGraphiques.Lire())
                constats.Add(g.EstDate(maintenant)
                    ? new Constat("Pilote graphique", $"{g.Carte} : pilote du {g.Date:dd/MM/yyyy}, plus de trois mois.", Niveau.Alerte,
                        "Prends le dernier sur la page officielle du fabricant (page Mises à jour, volet Pilotes).")
                    : new Constat("Pilote graphique", $"{g.Carte} : {g.Logiciel ?? "pilote " + g.Version}, du {g.Date:dd/MM/yyyy}.", Niveau.Bon));
        });
        Essayer("TRIM des SSD", () => constats.AddRange(Trim(maintenant)));
        Essayer("Écrans", () => constats.AddRange(Ecrans().Select(Ecran)));
        Essayer("Câble réseau", () =>
        {
            if (Filaire(LiensFilaires()) is { } lien)
                constats.Add(lien);
        });
        return constats;

        void Essayer(string sujet, Action examen)
        {
            try { examen(); }
            catch (Exception e) when (e is ManagementException or COMException or UnauthorizedAccessException or IOException)
            {
                constats.Add(new Constat(sujet, $"Illisible : {e.Message.Trim()}", Niveau.Information));
            }
        }
    }

    private static List<Barrette> Barrettes()
    {
        var liste = new List<Barrette>();
        using var recherche = new ManagementObjectSearcher("SELECT PartNumber, Speed, ConfiguredClockSpeed FROM Win32_PhysicalMemory");
        foreach (ManagementObject b in recherche.Get())
            using (b)
                liste.Add(new Barrette((b["PartNumber"] as string ?? "").Trim(), Convert.ToInt32(b["ConfiguredClockSpeed"] ?? 0), Convert.ToInt32(b["Speed"] ?? 0)));
        return liste;
    }

    internal static Constat Memoire(IReadOnlyList<Barrette> barrettes)
    {
        if (barrettes.Count == 0 || barrettes.All(b => b.VitesseEnService == 0))
            return new Constat("Mémoire", "Windows ne donne pas la vitesse des barrettes.", Niveau.Information);
        int enService = barrettes.Where(b => b.VitesseEnService > 0).Min(b => b.VitesseEnService);
        // Un jeu dépareillé tourne à la vitesse de la plus lente : c'est elle qui fixe l'attente.
        var prevues = barrettes.Select(b => b.VitessePrevue).OfType<int>().ToList();
        int? prevue = prevues.Count == barrettes.Count ? prevues.Min() : null;
        var texte = $"{Mots.Nombre(barrettes.Count, "barrette")} {barrettes[0].Reference}, {enService} MT/s en service";
        if (prevue is { } p && enService < p * 0.97)
            return new Constat("Mémoire", $"{texte}, {p} prévus.", Niveau.Alerte,
                "Le profil du fabricant n'est pas actif. Redémarre, entre dans le BIOS (touche Suppr ou F2 au démarrage), active « XMP » (Intel), « EXPO » ou « DOCP » (AMD), "
                + "enregistre et redémarre. Si le PC ne repart pas, la plupart des cartes mères reviennent d'elles-mêmes aux réglages d'origine après quelques essais ; "
                + "sinon, la notice indique comment les remettre à zéro (« Clear CMOS »).");
        return new Constat("Mémoire", prevue is null ? texte + " ; vitesse de vente non reconnue dans la référence." : $"{texte}, la vitesse prévue.", Niveau.Bon);
    }

    /// <summary>
    /// Vitesse inscrite dans la référence commerciale : CMK32GX4M2E3200C16 (Corsair), F4-3600C16D (G.Skill),
    /// KF560C36 (Kingston FURY, 6000 abrégé en 60), CT16G4DFRA32A (Crucial, 32), BL2K16G36C16U4B (Ballistix, 36).
    /// </summary>
    public static int? VitesseDeReference(string reference)
    {
        var r = reference.Trim().ToUpperInvariant();
        foreach (var (motif, facteur) in new[] { (Pleine(), 1), (Kingston(), 100), (Crucial(), 100), (Ballistix(), 100) })
            if (motif.Match(r) is { Success: true } m && int.Parse(m.Groups[1].Value) * facteur is >= 1600 and <= 12000 and var vitesse)
                return vitesse;
        return null;
    }

    [GeneratedRegex(@"(?<!\d)(\d{4,5})(?=C\d{2}|J\d{2})")]
    private static partial Regex Pleine();

    [GeneratedRegex(@"^(?:KF|HX)[345](\d{2})C\d{2}")]
    private static partial Regex Kingston();

    [GeneratedRegex(@"^CT\d+G\d\w*?(\d{2})\w?$")]
    private static partial Regex Crucial();

    [GeneratedRegex(@"^(?:BL|CT)\w*?G(\d{2})C\d{2}")]
    private static partial Regex Ballistix();

    // --- TRIM ---

    private static IEnumerable<Constat> Trim(DateTime maintenant)
    {
        using (var systeme = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\FileSystem"))
            if (systeme?.GetValue("DisableDeleteNotification") is 1 || systeme?.GetValue("NtfsDisableDeleteNotification") is 1)
            {
                yield return new Constat("TRIM des SSD", "Désactivé dans Windows : les SSD ralentissent avec le temps.", Niveau.Alerte,
                    "Dans un terminal administrateur : fsutil behavior set DisableDeleteNotify 0");
                yield break;
            }
        foreach (var lecteur in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => d.Name[..2]).Where(EstSsd))
        {
            var dernier = DerniereOptimisation(lecteur);
            yield return dernier is null
                ? new Constat("TRIM des SSD", $"{lecteur} actif ; date du dernier passage complet inconnue.", Niveau.Information)
                : maintenant - dernier > TimeSpan.FromDays(35)
                    ? new Constat("TRIM des SSD", $"{lecteur} actif, mais dernier passage complet le {dernier:dd/MM/yyyy}.", Niveau.Alerte,
                        "Windows le fait d'ordinaire chaque semaine ; « Relancer le TRIM » le fait maintenant.")
                    : new Constat("TRIM des SSD", $"{lecteur} actif, dernier passage complet le {dernier:dd/MM/yyyy}.", Niveau.Bon);
        }
    }

    public static IReadOnlyList<string> LecteursSsd() =>
        DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => d.Name[..2]).Where(EstSsd).ToList();

    private static bool EstSsd(string lecteur) => Confidentialite.Disques.EstSsd(lecteur + @"\") == true;

    /// <summary>Windows note la date de chaque optimisation par volume, au format SYSTEMTIME.</summary>
    private static DateTime? DerniereOptimisation(string lecteur)
    {
        var volume = new StringBuilder(64);
        if (!GetVolumeNameForVolumeMountPoint(lecteur + @"\", volume, volume.Capacity))
            return null;
        var id = volume.ToString().Replace(@"\\?\", "").TrimEnd('\\');
        using var cle = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Microsoft\Dfrg\Statistics\{id}");
        return Date(cle?.GetValue("LastRunTime") as byte[]);
    }

    internal static DateTime? Date(byte[]? systemtime)
    {
        if (systemtime is not { Length: >= 14 } || BitConverter.ToUInt16(systemtime, 0) < 2000)
            return null;
        int Mot(int rang) => BitConverter.ToUInt16(systemtime, rang * 2);
        try { return new DateTime(Mot(0), Mot(1), Mot(3), Mot(4), Mot(5), Mot(6)); }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetVolumeNameForVolumeMountPointW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeNameForVolumeMountPoint(string point, StringBuilder volume, int taille);
}
