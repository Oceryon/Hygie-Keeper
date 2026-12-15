using System.Runtime.InteropServices;

namespace Hygie.Coeur.Nettoyage;

/// <summary>
/// La corbeille passe par l'API du shell plutôt que par les dossiers $Recycle.Bin : elle couvre
/// tous les lecteurs et met à jour l'icône du bureau.
/// </summary>
public sealed class CategorieCorbeille : ICategorieNettoyage
{
    public string Id => "corbeille";
    public string Nom => "Corbeille";
    public string Description => "Vide la corbeille de tous les lecteurs. Suppression définitive.";
    public string Groupe => "Windows";
    public bool CocheeParDefaut => true;
    public bool NecessiteAdmin => false;
    public IReadOnlyList<string> ProcessusBloquants => [];
    public bool EstPresente => true;

    public ResultatAnalyse Analyser(CancellationToken jeton)
    {
        var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
        return SHQueryRecycleBin(null, ref info) == 0
            ? new ResultatAnalyse(info.i64Size, (int)Math.Min(info.i64NumItems, int.MaxValue), [])
            : ResultatAnalyse.Vide;
    }

    /// <summary>Octets déjà dans la Corbeille de ce lecteur ; zéro si Windows ne le dit pas.</summary>
    internal static long Occupation(string racine)
    {
        var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
        return SHQueryRecycleBin(racine, ref info) == 0 ? info.i64Size : 0;
    }

    public ResultatNettoyage Nettoyer(ResultatAnalyse analyse, JournalNettoyage? journal, CancellationToken jeton)
    {
        if (analyse.Nombre == 0)
            return new ResultatNettoyage(0, 0, 0);

        int hr = SHEmptyRecycleBin(IntPtr.Zero, null, SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND);
        if (hr != 0)
        {
            journal?.Ecrire($"échec\tcorbeille\tHRESULT 0x{hr:X8}");
            return new ResultatNettoyage(0, analyse.Nombre, 0);
        }
        journal?.Ecrire($"vidée\t{analyse.Taille}\tcorbeille ({analyse.Nombre} éléments)");
        return new ResultatNettoyage(analyse.Nombre, 0, analyse.Taille);
    }

    private const uint SHERB_NOCONFIRMATION = 0x1;
    private const uint SHERB_NOPROGRESSUI = 0x2;
    private const uint SHERB_NOSOUND = 0x4;

    // En 64 bits la structure suit l'alignement naturel (24 octets) : shellapi.h ne la compacte qu'en 32 bits.
    [StructLayout(LayoutKind.Sequential)]
    private struct SHQUERYRBINFO
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? pszRootPath, uint dwFlags);
}
