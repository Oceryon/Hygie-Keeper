using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace Hygie.Coeur.Telephone;

/// <summary>Un dossier ou un fichier, sur un téléphone comme sur un disque.</summary>
internal interface IElement
{
    string Nom { get; }
    bool EstDossier { get; }
    long Taille { get; }
    DateTime? Date { get; }
    IEnumerable<IElement> Enfants();

    /// <summary>Lit le contenu du début à la fin, par morceaux ; rend le nombre d'octets lus.</summary>
    long Lire(Action<byte[], int> recevoir, CancellationToken jeton);
}

/// <summary>
/// L'Explorateur de Windows sait ouvrir un iPhone, un Android ou un appareil photo comme un dossier. Passer par lui évite de
/// parler le protocole de chacun, et le même code lit un dossier ordinaire : c'est ainsi qu'il s'essaie sans téléphone.
/// </summary>
internal sealed class ElementShell : IElement
{
    private const uint Dossier = 0x20000000, Fichier = 0x40000000;  // SFGAO_FOLDER, SFGAO_FILESYSTEM
    private const int Morceau = 256 * 1024;

    private static readonly Guid CePc = new("0AC0837C-BBF8-452A-850D-79D08E667CA7");       // FOLDERID_ComputerFolder
    private static readonly Guid VersEnfants = new("94F60519-2850-4924-AA5A-D15E84868039"); // BHID_EnumItems
    private static readonly Guid VersContenu = new("1CEBB3AB-7C10-499A-A417-92CA16C4CB83"); // BHID_Stream

    private static readonly Guid Stockage = new("B725F130-47EF-101A-A5F1-02608C9EEBAC");
    private static readonly ClePropriete CleTaille = new(Stockage, 12), CleModifie = new(Stockage, 14), CleCree = new(Stockage, 15);
    private static readonly ClePropriete ClePrise = new(new("F7DB74B4-4287-4103-AFBA-F1B13DCD75CF"), 100);        // System.ItemDate
    private static readonly ClePropriete CleNomOrigine = new(new("EF6B490D-5CD8-437A-AFFC-DA8B60EE4A3C"), 12);    // WPD_OBJECT_ORIGINAL_FILE_NAME
    private static readonly ClePropriete CleNomFichier = new(new("41CF5AE0-F75A-4806-BD87-59C7D9248EB9"), 100);   // System.FileName
    private static readonly ClePropriete CleExtension = new(new("E4F10A3C-49E6-405D-8288-A23BD4EEAA6C"), 100);    // System.FileExtension

    private readonly IShellItem2 _element;

    private ElementShell(IShellItem2 element)
    {
        _element = element;
        _element.GetAttributes(Dossier | Fichier, out uint a);
        (EstDossier, SurUnDisque) = ((a & Dossier) != 0, (a & Fichier) != 0);
        Nom = LireLeNom();
    }

    public string Nom { get; }
    public bool EstDossier { get; }

    /// <summary>Faux pour un téléphone, qui n'a pas de chemin de fichier.</summary>
    public bool SurUnDisque { get; }

    /// <summary>« ::{…}\\\?\usb#vid_… » : ce qui permet de le retrouver tant qu'il reste branché.</summary>
    public string Chemin => Affiche(0x80028000) ?? "";  // SIGDN_DESKTOPABSOLUTEPARSING

    public long Taille => _element.GetUInt64(CleTaille, out ulong t) == 0 && t <= long.MaxValue ? (long)t : 0;

    /// <summary>Le jour de la prise de vue si l'appareil le dit, sinon la plus ancienne des dates du fichier.</summary>
    public DateTime? Date => LireDate(ClePrise) ?? new[] { LireDate(CleModifie), LireDate(CleCree) }.Min();

    public static ElementShell Ouvrir(string chemin)
    {
        SHCreateItemFromParsingName(chemin, IntPtr.Zero, typeof(IShellItem2).GUID, out var e);
        return new(e);
    }

    /// <summary>Le nom d'un dossier comme l'Explorateur l'écrit : « Images » pour Pictures.</summary>
    public static string NomAffiche(string dossier)
    {
        try { return Ouvrir(dossier).Affiche(0) is { Length: > 0 } nom ? nom : dossier; }
        catch (Exception e) when (Systeme.ErreurWindows.Est(e)) { return Path.GetFileName(dossier) is { Length: > 0 } nom ? nom : dossier; }
    }

    /// <summary>Ce que montre « Ce PC », téléphones compris.</summary>
    public static IEnumerable<ElementShell> DeCePc()
    {
        SHGetKnownFolderItem(CePc, 0, IntPtr.Zero, typeof(IShellItem2).GUID, out var racine);
        return new ElementShell(racine).Lister();
    }

    public IEnumerable<IElement> Enfants() => Lister();

    private IEnumerable<ElementShell> Lister()
    {
        if (_element.BindToHandler(IntPtr.Zero, VersEnfants, typeof(IEnumShellItems).GUID, out var brut) != 0 || brut is not IEnumShellItems liste)
            yield break;
        while (liste.Next(1, out var suivant, out uint lus) == 0 && lus == 1)
            if (suivant is IShellItem2 e)
                yield return new(e);
    }

    public long Lire(Action<byte[], int> recevoir, CancellationToken jeton)
    {
        Marshal.ThrowExceptionForHR(_element.BindToHandler(IntPtr.Zero, VersContenu, typeof(IStream).GUID, out var brut));
        var flux = (IStream)brut!;
        var compte = Marshal.AllocCoTaskMem(sizeof(int));
        try
        {
            var tampon = new byte[Morceau];
            long total = 0;
            while (true)
            {
                jeton.ThrowIfCancellationRequested();
                flux.Read(tampon, tampon.Length, compte);
                int lus = Marshal.ReadInt32(compte);
                if (lus <= 0)
                    return total;
                recevoir(tampon, lus);
                total += lus;
            }
        }
        finally
        {
            Marshal.FreeCoTaskMem(compte);
            Marshal.FinalReleaseComObject(flux);
        }
    }

    /// <summary>Le nom affiché cache parfois l'extension, selon un réglage de l'Explorateur : on demande d'abord le vrai.</summary>
    private string LireLeNom()
    {
        var nom = Texte(CleNomOrigine) ?? Texte(CleNomFichier) ?? Affiche(0) ?? "";
        return EstDossier || Path.HasExtension(nom) || Texte(CleExtension) is not { } extension ? nom : nom + extension;
    }

    private string? Texte(ClePropriete cle)
    {
        if (_element.GetString(cle, out var p) != 0 || p == IntPtr.Zero)
            return null;
        try { return Marshal.PtrToStringUni(p) is { Length: > 0 } t ? t : null; }
        finally { Marshal.FreeCoTaskMem(p); }
    }

    private string? Affiche(uint forme)
    {
        if (_element.GetDisplayName(forme, out var p) != 0 || p == IntPtr.Zero)
            return null;
        try { return Marshal.PtrToStringUni(p); }
        finally { Marshal.FreeCoTaskMem(p); }
    }

    private DateTime? LireDate(ClePropriete cle)
    {
        if (_element.GetFileTime(cle, out var t) != 0)
            return null;
        long brut = ((long)t.dwHighDateTime << 32) | (uint)t.dwLowDateTime;
        // Un téléphone qui ne sait pas répond parfois 1601 ou 1970.
        return brut <= 0 || brut > DateTime.MaxValue.ToFileTimeUtc() || DateTime.FromFileTime(brut) is not { Year: > 1980 } d ? null : d;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct ClePropriete(Guid famille, int numero)
    {
        public readonly Guid Famille = famille;
        public readonly int Numero = numero;
    }

    [ComImport, Guid("7E9FB0D3-919F-4307-AB2E-9B1860310C93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem2
    {
        [PreserveSig] int BindToHandler(IntPtr contexte, in Guid nature, in Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object? objet);
        [PreserveSig] int GetParent(out IntPtr parent);
        [PreserveSig] int GetDisplayName(uint forme, out IntPtr nom);
        [PreserveSig] int GetAttributes(uint masque, out uint attributs);
        [PreserveSig] int Compare(IntPtr autre, uint comment, out int ordre);
        [PreserveSig] int GetPropertyStore(int options, in Guid iid, out IntPtr magasin);
        [PreserveSig] int GetPropertyStoreWithCreateObject(int options, IntPtr createur, in Guid iid, out IntPtr magasin);
        [PreserveSig] int GetPropertyStoreForKeys(IntPtr cles, uint nombre, int options, in Guid iid, out IntPtr magasin);
        [PreserveSig] int GetPropertyDescriptionList(in ClePropriete type, in Guid iid, out IntPtr liste);
        [PreserveSig] int Update(IntPtr contexte);
        [PreserveSig] int GetProperty(in ClePropriete cle, IntPtr valeur);
        [PreserveSig] int GetCLSID(in ClePropriete cle, out Guid valeur);
        [PreserveSig] int GetFileTime(in ClePropriete cle, out System.Runtime.InteropServices.ComTypes.FILETIME valeur);
        [PreserveSig] int GetInt32(in ClePropriete cle, out int valeur);
        [PreserveSig] int GetString(in ClePropriete cle, out IntPtr valeur);
        [PreserveSig] int GetUInt32(in ClePropriete cle, out uint valeur);
        [PreserveSig] int GetUInt64(in ClePropriete cle, out ulong valeur);
        [PreserveSig] int GetBool(in ClePropriete cle, out int valeur);
    }

    [ComImport, Guid("70629033-E363-4A28-A567-0DB78006E6D7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumShellItems
    {
        [PreserveSig] int Next(uint demandes, [MarshalAs(UnmanagedType.IUnknown)] out object? element, out uint lus);
        [PreserveSig] int Skip(uint nombre);
        [PreserveSig] int Reset();
        [PreserveSig] int Clone(out IntPtr copie);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string chemin, IntPtr contexte, in Guid iid, out IShellItem2 element);

    [DllImport("shell32.dll", PreserveSig = false)]
    private static extern void SHGetKnownFolderItem(in Guid dossier, uint options, IntPtr compte, in Guid iid, out IShellItem2 element);
}

/// <summary>
/// Un fil à part pour l'Explorateur de Windows : ses objets n'aiment être touchés que par celui qui les a créés, et un
/// téléphone qui réfléchit ne doit pas figer la fenêtre.
/// </summary>
internal sealed class FilExplorateur : IDisposable
{
    private readonly BlockingCollection<Action> _travaux = [];

    public FilExplorateur()
    {
        var fil = new Thread(() =>
        {
            foreach (var travail in _travaux.GetConsumingEnumerable())
                travail();
        }) { IsBackground = true, Name = "téléphone" };
        fil.SetApartmentState(ApartmentState.STA);
        fil.Start();
    }

    public Task<T> Faire<T>(Func<T> geste)
    {
        var fin = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _travaux.Add(() =>
        {
            try { fin.SetResult(geste()); }
            catch (Exception e) { fin.SetException(e); }
        });
        return fin.Task;
    }

    public void Dispose() => _travaux.CompleteAdding();
}
