using System.Runtime.InteropServices;

namespace Hygie.Coeur.Entretien;

/// <summary>
/// De quoi essayer les haut-parleurs et le micro. Rien ne passe par le disque : les sons se fabriquent en mémoire, et ce que
/// le micro entend n'y reste que le temps d'être réécouté.
/// </summary>
public static class SonsEssai
{
    private const int Cadence = 44_100, CadenceVoix = 16_000;

    public enum Cote { Gauche, Droite }

    /// <summary>Une note douce d'une seconde, d'un seul côté.</summary>
    public static byte[] Note(Cote cote)
    {
        var echantillons = new short[Cadence * 2];
        for (int i = 0; i < Cadence; i++)
        {
            // Monte et descend en douceur : coupé net, un son claque.
            double t = (double)i / Cadence, force = Math.Min(1, Math.Min(t, 1 - t) * 20) * 0.25;
            echantillons[i * 2 + (cote == Cote.Gauche ? 0 : 1)] = (short)(Math.Sin(2 * Math.PI * (cote == Cote.Gauche ? 440 : 554.37) * t) * force * short.MaxValue);
        }
        return Wav(MemoryMarshal.AsBytes(echantillons.AsSpan()), 2, Cadence);
    }

    /// <summary>Ce que le micro a entendu, prêt à être réécouté.</summary>
    public static byte[] Voix(byte[] brut) => Wav(brut, 1, CadenceVoix);

    internal static byte[] Wav(ReadOnlySpan<byte> donnees, short voies, int cadence)
    {
        using var flux = new MemoryStream(44 + donnees.Length);
        using var e = new BinaryWriter(flux);
        e.Write("RIFF"u8);
        e.Write(36 + donnees.Length);
        e.Write("WAVEfmt "u8);
        e.Write(16);
        e.Write((short)1);
        e.Write(voies);
        e.Write(cadence);
        e.Write(cadence * voies * 2);
        e.Write((short)(voies * 2));
        e.Write((short)16);
        e.Write("data"u8);
        e.Write(donnees.Length);
        e.Write(donnees);
        return flux.ToArray();
    }

    /// <summary>Le son le plus fort, de 0 à 100. Un micro coupé, ou que Windows refuse aux applications, rend 0 ou presque.</summary>
    public static int Force(ReadOnlySpan<byte> brut)
    {
        int plus = 0;
        foreach (short e in MemoryMarshal.Cast<byte, short>(brut))
            plus = Math.Max(plus, Math.Abs((int)e));
        return plus * 100 / short.MaxValue;
    }

    /// <summary>En dessous, personne n'a parlé dans ce micro : ce n'est que son souffle.</summary>
    public const int Silence = 3;

    /// <summary>Écoute le micro que Windows emploie d'habitude. À appeler hors de la fenêtre : l'appel dure autant que l'écoute.</summary>
    /// <exception cref="InvalidOperationException">Aucun micro, ou Windows le refuse.</exception>
    public static byte[] Ecouter(TimeSpan duree, CancellationToken jeton)
    {
        var format = new FormatOnde { Genre = 1, Voies = 1, Cadence = CadenceVoix, Debit = CadenceVoix * 2, Bloc = 2, Bits = 16 };
        if (waveInOpen(out var micro, -1, ref format, IntPtr.Zero, IntPtr.Zero, 0) != 0)
            throw new InvalidOperationException("Windows ne trouve aucun micro, ou ne le laisse pas écouter.");
        int taille = (int)(CadenceVoix * 2 * duree.TotalSeconds) & ~1, entete = Marshal.SizeOf<EnteteOnde>();
        var donnees = Marshal.AllocHGlobal(taille);
        var place = Marshal.AllocHGlobal(entete);
        bool pret = false;
        try
        {
            Marshal.StructureToPtr(new EnteteOnde { Donnees = donnees, Taille = taille }, place, false);
            pret = waveInPrepareHeader(micro, place, entete) == 0;
            if (!pret || waveInAddBuffer(micro, place, entete) != 0 || waveInStart(micro) != 0)
                throw new InvalidOperationException("Le micro ne répond pas.");
            // Il remplit la place prévue, puis s'arrête ; débranché entre-temps, il ne la remplirait jamais.
            jeton.WaitHandle.WaitOne(duree + TimeSpan.FromMilliseconds(400));
            _ = waveInReset(micro);
            var recu = Marshal.PtrToStructure<EnteteOnde>(place).Recu;
            var brut = new byte[Math.Clamp(recu, 0, taille)];
            Marshal.Copy(donnees, brut, 0, brut.Length);
            return brut;
        }
        finally
        {
            _ = waveInReset(micro);
            if (pret)
                _ = waveInUnprepareHeader(micro, place, entete);
            _ = waveInClose(micro);
            Marshal.FreeHGlobal(place);
            Marshal.FreeHGlobal(donnees);
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct FormatOnde
    {
        public short Genre, Voies;
        public int Cadence, Debit;
        public short Bloc, Bits, Suite;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EnteteOnde
    {
        public IntPtr Donnees;
        public int Taille, Recu;
        public IntPtr Marque;
        public int Etat, Boucles;
        public IntPtr Suivant, Reserve;
    }

    [DllImport("winmm.dll")]
    private static extern int waveInOpen(out IntPtr micro, int numero, ref FormatOnde format, IntPtr rappel, IntPtr marque, int options);

    [DllImport("winmm.dll")]
    private static extern int waveInPrepareHeader(IntPtr micro, IntPtr entete, int taille);

    [DllImport("winmm.dll")]
    private static extern int waveInUnprepareHeader(IntPtr micro, IntPtr entete, int taille);

    [DllImport("winmm.dll")]
    private static extern int waveInAddBuffer(IntPtr micro, IntPtr entete, int taille);

    [DllImport("winmm.dll")]
    private static extern int waveInStart(IntPtr micro);

    [DllImport("winmm.dll")]
    private static extern int waveInReset(IntPtr micro);

    [DllImport("winmm.dll")]
    private static extern int waveInClose(IntPtr micro);
}
