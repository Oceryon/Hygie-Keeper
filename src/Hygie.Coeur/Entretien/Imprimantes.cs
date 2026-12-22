using System.Management;

namespace Hygie.Coeur.Entretien;

/// <summary>Une imprimante installée et sa file d'attente.</summary>
/// <param name="Virtuelle">Une imprimante qui n'imprime pas sur papier (PDF, XPS, OneNote, fax).</param>
/// <param name="Documents">Documents en attente.</param>
/// <param name="EnErreur">Documents bloqués en erreur.</param>
/// <param name="PlusAncien">Date du plus vieux document en attente.</param>
public sealed record Imprimante(string Nom, string Pilote, string Port, bool ParDefaut, bool HorsLigne, bool Virtuelle, bool Reseau,
    int Documents, int EnErreur, DateTime? PlusAncien)
{
    /// <summary>Un document attend depuis plus d'une heure, ou est en erreur : la file est sans doute bloquée.</summary>
    public bool Bloquee(DateTime maintenant) => EnErreur > 0 || PlusAncien is { } d && maintenant - d > TimeSpan.FromHours(1);
}

/// <summary>
/// Les imprimantes, leurs files d'attente, et le remède classique à une impression bloquée : arrêter le spouleur,
/// vider sa file, le relancer. Lu par WMI.
/// </summary>
public static class Imprimantes
{
    private static readonly string[] Virtuelles = ["Microsoft Print to PDF", "Microsoft XPS Document Writer", "OneNote", "Fax", "Send To OneNote", "Adobe PDF"];

    public static IReadOnlyList<Imprimante> Lire()
    {
        var travaux = new List<(string Imprimante, bool Erreur, DateTime? Depuis)>();
        using (var recherche = new ManagementObjectSearcher("SELECT Name, Status, JobStatus, TimeSubmitted FROM Win32_PrintJob"))
            foreach (ManagementObject t in recherche.Get())
                using (t)
                {
                    DateTime? depuis = null;
                    try { depuis = t["TimeSubmitted"] is string brut ? ManagementDateTimeConverter.ToDateTime(brut) : null; }
                    catch (ArgumentOutOfRangeException) { }
                    travaux.Add((NomDeLImprimante(t["Name"] as string ?? ""), EnErreur(t["Status"] as string, t["JobStatus"] as string), depuis));
                }

        var liste = new List<Imprimante>();
        using (var recherche = new ManagementObjectSearcher("SELECT Name, DriverName, PortName, Default, WorkOffline, Network FROM Win32_Printer"))
            foreach (ManagementObject p in recherche.Get())
                using (p)
                {
                    var nom = p["Name"] as string ?? "";
                    var siens = travaux.Where(t => t.Imprimante.Equals(nom, StringComparison.OrdinalIgnoreCase)).ToList();
                    liste.Add(new(nom, p["DriverName"] as string ?? "", p["PortName"] as string ?? "", p["Default"] is true, p["WorkOffline"] is true,
                        EstVirtuelle(nom, p["PortName"] as string ?? ""), p["Network"] is true, siens.Count, siens.Count(t => t.Erreur), siens.Min(t => t.Depuis)));
                }
        return liste.OrderBy(i => i.Virtuelle).ThenByDescending(i => i.ParDefaut).ThenBy(i => i.Nom, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>« Imprimante, 12 » : WMI nomme un document par son imprimante et son numéro.</summary>
    internal static string NomDeLImprimante(string travail) => travail.LastIndexOf(',') is var i and > 0 ? travail[..i].Trim() : travail.Trim();

    internal static bool EnErreur(string? statut, string? etat) =>
        statut?.Equals("Error", StringComparison.OrdinalIgnoreCase) == true || statut?.Equals("Degraded", StringComparison.OrdinalIgnoreCase) == true
        || (etat ?? "").Contains("Error", StringComparison.OrdinalIgnoreCase) || (etat ?? "").Contains("Blocked", StringComparison.OrdinalIgnoreCase);

    internal static bool EstVirtuelle(string nom, string port) =>
        Virtuelles.Any(v => nom.StartsWith(v, StringComparison.OrdinalIgnoreCase))
        || port.Equals("PORTPROMPT:", StringComparison.OrdinalIgnoreCase) || port.Equals("SHRFAX:", StringComparison.OrdinalIgnoreCase)
        || port.StartsWith("nul", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Arrête le spouleur, efface les documents en attente de toutes les imprimantes, le relance. Droits
    /// d'administrateur requis. Rend le nombre de documents effacés, ou la raison d'un échec.
    /// </summary>
    public static async Task<(int Effaces, string? Erreur)> DebloquerAsync(CancellationToken jeton = default)
    {
        var file = Path.Combine(Environment.SystemDirectory, "spool", "PRINTERS");
        int effaces = 0;
        string? erreur = null, immobile;
        try
        {
            // « net stop » attend l'arrêt complet ; 2 veut dire qu'il était déjà arrêté.
            var (arret, sortie) = await Systeme.OutilsWindows.ExecuterAsync("net.exe", "stop Spooler", TimeSpan.FromMinutes(1), jeton);
            if (arret is 0 or 2)
                effaces = Vider(file);
            else
                erreur = $"Le spouleur ne s'est pas arrêté. {sortie.Trim()}".Trim();
        }
        catch (Exception e) when (Systeme.ErreurWindows.Est(e)) { erreur = e.Message.Trim(); }
        // Quoi qu'il soit arrivé, et même si l'on renonce en route : sans spouleur, plus rien ne s'imprime.
        finally { immobile = await RelancerAsync(); }
        return (effaces, immobile ?? erreur);
    }

    private static async Task<string?> RelancerAsync()
    {
        const string Consigne = "Le spouleur ne s'est pas relancé : redémarre Windows.";
        try
        {
            var (depart, sortie) = await Systeme.OutilsWindows.ExecuterAsync("net.exe", "start Spooler", TimeSpan.FromMinutes(1), CancellationToken.None);
            return depart is 0 or 2 ? null : $"{Consigne} {sortie.Trim()}".Trim();
        }
        catch (Exception e) when (Systeme.ErreurWindows.Est(e)) { return $"{Consigne} {e.Message.Trim()}"; }
    }

    /// <summary>Un document tient en deux fichiers, le contenu (.SPL) et sa fiche (.SHD) : il ne compte qu'une fois. Un fichier refusé n'arrête pas les autres.</summary>
    internal static int Vider(string file)
    {
        int documents = 0;
        foreach (var fichier in Directory.Exists(file) ? Directory.GetFiles(file) : [])
            try
            {
                File.Delete(fichier);
                if (Path.GetExtension(fichier).Equals(".SPL", StringComparison.OrdinalIgnoreCase))
                    documents++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return documents;
    }

    /// <summary>Retire l'imprimante de Windows. Null si c'est fait, sinon la raison.</summary>
    public static string? Retirer(Imprimante imprimante)
    {
        try
        {
            using var objet = new ManagementObject($"Win32_Printer.DeviceID='{imprimante.Nom.Replace("\\", "\\\\").Replace("'", "\\'")}'");
            objet.Delete();
            return null;
        }
        catch (Exception e) when (e is ManagementException or UnauthorizedAccessException)
        {
            return e.Message.Trim();
        }
    }
}
