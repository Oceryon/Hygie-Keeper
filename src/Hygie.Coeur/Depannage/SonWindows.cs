using System.Runtime.InteropServices;

namespace Hygie.Coeur.Depannage;

/// <summary>Une sortie ou une entrée de son, telle que Windows la règle.</summary>
/// <param name="Volume">De 0 à 100.</param>
public sealed record PriseSon(string Nom, int Volume, bool Muette);

/// <summary>Un programme que le mélangeur de Windows fait taire.</summary>
public sealed record ProgrammeMuet(string Nom);

/// <param name="ParDefaut">Celle qui sert quand on ne choisit rien ; nulle, il n'y en a aucune.</param>
/// <param name="Autres">Les autres, branchées aussi : le son part peut-être là.</param>
public sealed record EtatSon(PriseSon? ParDefaut, IReadOnlyList<string> Autres, IReadOnlyList<ProgrammeMuet> Muets);

/// <summary>Le volume, la sourdine et la prise choisie, lus et réglés par l'interface de son de Windows. Rien n'est écouté.</summary>
internal static class SonWindows
{
    private const uint Active = 1, ToutContexte = 0x17;
    private static readonly Guid Enumerateur = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly ClePropriete NomComplet = new(new("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 14);  // PKEY_Device_FriendlyName

    public static EtatSon Lire(bool micro)
    {
        var tous = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(Enumerateur)!)!;
        int sens = micro ? 1 : 0;
        tous.EnumAudioEndpoints(sens, Active, out var liste);
        liste.GetCount(out uint nombre);
        var prises = new List<(string Id, string Nom)>();
        for (uint i = 0; i < nombre; i++)
        {
            liste.Item(i, out var p);
            prises.Add((Identifiant(p), Nom(p)));
        }
        if (prises.Count == 0 || tous.GetDefaultAudioEndpoint(sens, 1, out var choisie) != 0 || choisie is null)
            return new(null, prises.Select(p => p.Nom).ToList(), []);
        var id = Identifiant(choisie);
        var volume = Volume(choisie);
        volume.GetMasterVolumeLevelScalar(out float v);
        volume.GetMute(out bool muette);
        return new(new(Nom(choisie), (int)Math.Round(v * 100), muette), prises.Where(p => p.Id != id).Select(p => p.Nom).ToList(), micro ? [] : Muets(choisie));
    }

    /// <summary>Enlève la sourdine et, si le volume est presque nul, le remet au milieu : jamais plus fort qu'il n'était sinon.</summary>
    public static void Remettre(bool micro)
    {
        var tous = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(Enumerateur)!)!;
        Marshal.ThrowExceptionForHR(tous.GetDefaultAudioEndpoint(micro ? 1 : 0, 1, out var choisie));
        var volume = Volume(choisie!);
        volume.GetMasterVolumeLevelScalar(out float v);
        if (Remis((int)Math.Round(v * 100), micro) is { } cible)
            volume.SetMasterVolumeLevelScalar(cible / 100f, IntPtr.Zero);
        volume.SetMute(false, IntPtr.Zero);
    }

    /// <summary>Un casque sur les oreilles ne doit pas recevoir le son d'un coup : trente pour cent s'entendent sans faire mal.</summary>
    internal static int? Remis(int volume, bool micro) => volume >= Jugement.Inaudible ? null : micro ? 80 : 30;

    /// <summary>Un programme muet dans le mélangeur le reste d'un redémarrage à l'autre, et rien ne le montre.</summary>
    private static IReadOnlyList<ProgrammeMuet> Muets(IMMDevice prise)
    {
        var muets = new List<ProgrammeMuet>();
        try
        {
            prise.Activate(typeof(IAudioSessionManager2).GUID, ToutContexte, IntPtr.Zero, out var brut);
            ((IAudioSessionManager2)brut).GetSessionEnumerator(out var sessions);
            sessions.GetCount(out int nombre);
            for (int i = 0; i < nombre; i++)
            {
                sessions.GetSession(i, out var session);
                ((ISimpleAudioVolume)session).GetMute(out bool muet);
                ((ISimpleAudioVolume)session).GetMasterVolume(out float v);
                if ((muet || v < Jugement.Inaudible / 100f) && ((IAudioSessionControl2)session).GetProcessId(out uint id) == 0 && Programme(id) is { } nom)
                    muets.Add(new(nom));
            }
        }
        catch (Exception e) when (Systeme.ErreurWindows.Est(e) || e is InvalidCastException) { }
        return muets.Distinct().ToList();
    }

    private static string? Programme(uint id)
    {
        if (id == 0)
            return null;
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById((int)id);
            return p.ProcessName;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return null; }
    }

    private static string Identifiant(IMMDevice p)
    {
        p.GetId(out var brut);
        try { return Marshal.PtrToStringUni(brut) ?? ""; }
        finally { Marshal.FreeCoTaskMem(brut); }
    }

    private static string Nom(IMMDevice p)
    {
        p.OpenPropertyStore(0, out var proprietes);
        proprietes.GetValue(NomComplet, out var valeur);
        try { return valeur.Type == 31 ? Marshal.PtrToStringUni(valeur.Texte) ?? "" : ""; }  // VT_LPWSTR
        finally { PropVariantClear(ref valeur); }
    }

    private static IAudioEndpointVolume Volume(IMMDevice p)
    {
        p.Activate(typeof(IAudioEndpointVolume).GUID, ToutContexte, IntPtr.Zero, out var brut);
        return (IAudioEndpointVolume)brut;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct ClePropriete(Guid famille, int numero)
    {
        public readonly Guid Famille = famille;
        public readonly int Numero = numero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Valeur
    {
        public ushort Type, Reserve1, Reserve2, Reserve3;
        public IntPtr Texte, Suite;
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref Valeur valeur);

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(int sens, uint etats, out IMMDeviceCollection liste);
        [PreserveSig] int GetDefaultAudioEndpoint(int sens, int role, out IMMDevice? prise);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        void GetCount(out uint nombre);
        void Item(uint rang, out IMMDevice prise);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        void Activate(in Guid iid, uint contexte, IntPtr parametres, [MarshalAs(UnmanagedType.IUnknown)] out object objet);
        void OpenPropertyStore(uint acces, out IPropertyStore proprietes);
        void GetId(out IntPtr identifiant);
        void GetState(out uint etat);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint nombre);
        void GetAt(uint rang, out ClePropriete cle);
        void GetValue(in ClePropriete cle, out Valeur valeur);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        void RegisterControlChangeNotify(IntPtr suivi);
        void UnregisterControlChangeNotify(IntPtr suivi);
        void GetChannelCount(out uint nombre);
        void SetMasterVolumeLevel(float decibels, IntPtr contexte);
        void SetMasterVolumeLevelScalar(float niveau, IntPtr contexte);
        void GetMasterVolumeLevel(out float decibels);
        void GetMasterVolumeLevelScalar(out float niveau);
        void SetChannelVolumeLevel(uint voie, float decibels, IntPtr contexte);
        void SetChannelVolumeLevelScalar(uint voie, float niveau, IntPtr contexte);
        void GetChannelVolumeLevel(uint voie, out float decibels);
        void GetChannelVolumeLevelScalar(uint voie, out float niveau);
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool muet, IntPtr contexte);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool muet);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        void GetAudioSessionControl(IntPtr session, uint options, out IntPtr controle);
        void GetSimpleAudioVolume(IntPtr session, uint options, out IntPtr volume);
        void GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        void GetCount(out int nombre);
        void GetSession(int rang, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        void GetState(out int etat);
        void GetDisplayName(out IntPtr nom);
        void SetDisplayName(IntPtr nom, IntPtr contexte);
        void GetIconPath(out IntPtr chemin);
        void SetIconPath(IntPtr chemin, IntPtr contexte);
        void GetGroupingParam(out Guid groupe);
        void SetGroupingParam(in Guid groupe, IntPtr contexte);
        void RegisterAudioSessionNotification(IntPtr suivi);
        void UnregisterAudioSessionNotification(IntPtr suivi);
        void GetSessionIdentifier(out IntPtr identifiant);
        void GetSessionInstanceIdentifier(out IntPtr identifiant);
        [PreserveSig] int GetProcessId(out uint processus);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISimpleAudioVolume
    {
        void SetMasterVolume(float niveau, IntPtr contexte);
        void GetMasterVolume(out float niveau);
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool muet, IntPtr contexte);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool muet);
    }
}
