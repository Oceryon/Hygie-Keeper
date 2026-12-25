using System.Globalization;
using Hygie.Coeur.Optimisation;
using Microsoft.Win32;

namespace Hygie.Coeur.Securite;

/// <summary>Ce que le BIOS dit de lui-même et du PC, tel que Windows le recopie au démarrage.</summary>
/// <param name="FabricantPc">Marque du PC ; pour un PC monté soi-même, souvent celle de la carte, ou une mention vide.</param>
public sealed record CarteMere(string FabricantPc, string ModelePc, string Fabricant, string Modele, string Version, DateTime? Date);

/// <summary>
/// L'âge du BIOS. Hygie ne sait pas quelle version le fabricant publie : il faudrait lui envoyer le modèle du PC, et rien de
/// ce qu'Hygie voit ne sort d'ici. Elle donne le modèle et la version, et ouvre la page d'assistance générale du fabricant.
/// </summary>
public static class Bios
{
    /// <summary>Au-delà, le fabricant a très probablement publié des corrections : AMD et Intel en livrent plusieurs par an.</summary>
    internal const int JoursAvantDeRegarder = 548;

    private static readonly (string Motif, string Nom, string Lien)[] Fabricants =
    [
        ("Dell", "Dell", "https://www.dell.com/support/home"),
        ("Hewlett", "HP", "https://support.hp.com/drivers"),
        ("HP", "HP", "https://support.hp.com/drivers"),
        ("Lenovo", "Lenovo", "https://pcsupport.lenovo.com"),
        ("Acer", "Acer", "https://www.acer.com/support"),
        ("Micro-Star", "MSI", "https://www.msi.com/support/download"),
        ("MSI", "MSI", "https://www.msi.com/support/download"),
        ("ASUSTeK", "Asus", "https://www.asus.com/support/download-center/"),
        ("Gigabyte", "Gigabyte", "https://www.gigabyte.com/Support"),
        ("ASRock", "ASRock", "https://www.asrock.com/support/index.asp"),
    ];

    private static readonly string[] Virtuels = ["VMware", "VirtualBox", "innotek", "QEMU", "Virtual Machine", "Xen", "Parallels", "KVM", "Bochs"];

    /// <summary>Mentions que les fabricants laissent quand ils n'ont rien rempli.</summary>
    private static readonly string[] Vides = ["To be filled", "Default string", "System Product Name", "System manufacturer", "Not Applicable", "O.E.M."];

    public static CarteMere? Lire(RegistryKey machine)
    {
        using var cle = machine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
        if (cle is null)
            return null;
        string Texte(string nom) => (cle.GetValue(nom) as string ?? "").Trim();
        DateTime? date = DateTime.TryParseExact(Texte("BIOSReleaseDate"), "MM/dd/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        return new(Texte("SystemManufacturer"), Texte("SystemProductName"), Texte("BaseBoardManufacturer"), Texte("BaseBoardProduct"), Texte("BIOSVersion"), date);
    }

    /// <summary>Rien pour une machine virtuelle, dont le BIOS est celui de l'hyperviseur, ni pour un BIOS qui ne dit pas sa date.</summary>
    public static PointSecurite? Juger(CarteMere? carte, DateTime maintenant)
    {
        if (carte is not { Date: { } date } || Virtuels.Any(v => carte.FabricantPc.Contains(v, StringComparison.OrdinalIgnoreCase) || carte.ModelePc.Contains(v, StringComparison.OrdinalIgnoreCase)))
            return null;
        // Un PC de marque se cherche sous son propre nom ; un PC monté soi-même, sous celui de sa carte.
        var pc = Connu(carte.FabricantPc);
        bool parLePc = pc is not null && Rempli(carte.ModelePc) && !carte.ModelePc.Equals(carte.Modele, StringComparison.OrdinalIgnoreCase);
        var fabricant = parLePc ? pc : Connu(carte.Fabricant) ?? pc;
        var modele = parLePc ? carte.ModelePc : Rempli(carte.Modele) ? carte.Modele : carte.ModelePc;
        var nom = fabricant?.Nom ?? (Rempli(carte.Fabricant) ? carte.Fabricant : "le fabricant");

        var francais = CultureInfo.GetCultureInfo("fr-FR");
        var version = $"{(carte.Version.Length > 0 ? $"Version {carte.Version}, d" : "D")}u {date.ToString("d MMMM yyyy", francais)}";
        if ((maintenant - date).TotalDays < JoursAvantDeRegarder)
            return new("BIOS", Niveau.Bon, $"{version}.");
        var pour = Rempli(modele) ? $" pour {modele}" : "";
        return new("BIOS", Niveau.Information, $"{version}. Les fabricants y corrigent des failles du processeur et de sa puce de sécurité : regarde si {nom} en propose un plus récent{pour}. "
            + "La mise à jour se fait souvent depuis une clé USB ; le PC ne doit pas s'éteindre pendant l'écriture.", fabricant?.Lien ?? "", fabricant is null ? "" : $"Site de {fabricant.Value.Nom}");
    }

    /// <summary>
    /// Le fabricant chez qui chercher les pilotes du matériel soudé à la carte (son, réseau) : celui du PC pour un PC de
    /// marque, celui de la carte mère pour un PC monté soi-même. Null s'il n'est pas connu.
    /// </summary>
    public static (string Nom, string Lien)? Assistance(CarteMere? carte)
    {
        if (carte is null)
            return null;
        var pc = Connu(carte.FabricantPc);
        bool parLePc = pc is not null && Rempli(carte.ModelePc) && !carte.ModelePc.Equals(carte.Modele, StringComparison.OrdinalIgnoreCase);
        return parLePc ? pc : Connu(carte.Fabricant) ?? pc;
    }

    /// <summary>« Dell XPS 13 », ou la carte mère d'un PC monté soi-même ; vide si le fabricant n'a rien rempli.</summary>
    public static string Modele(CarteMere? carte)
    {
        if (carte is null)
            return "";
        var modele = Rempli(carte.ModelePc) ? carte.ModelePc : Rempli(carte.Modele) ? carte.Modele : "";
        return Assistance(carte) is { } marque && !modele.Contains(marque.Nom, StringComparison.OrdinalIgnoreCase) ? $"{marque.Nom} {modele}".TrimEnd() : modele;
    }

    private static (string Nom, string Lien)? Connu(string marque) =>
        Fabricants.FirstOrDefault(f => marque.Split([' ', ',', '.'], StringSplitOptions.RemoveEmptyEntries).Any(m => m.Equals(f.Motif, StringComparison.OrdinalIgnoreCase))
            || (f.Motif.Length > 3 && marque.Contains(f.Motif, StringComparison.OrdinalIgnoreCase))) is { Nom: not null } trouve ? (trouve.Nom, trouve.Lien) : null;

    private static bool Rempli(string texte) => texte.Length > 0 && !Vides.Any(v => texte.Contains(v, StringComparison.OrdinalIgnoreCase));
}
