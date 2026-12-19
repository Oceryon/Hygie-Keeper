using System.Management;
using System.Runtime.InteropServices;

namespace Hygie.Coeur.Optimisation;

/// <summary>Un écran branché : son mode actuel, et le meilleur que Windows lui connaît.</summary>
/// <param name="FrequenceMax">Fréquence la plus haute proposée à la définition actuelle.</param>
public sealed record EcranBranche(int Numero, int Largeur, int Hauteur, int Frequence, int FrequenceMax, int LargeurMax, int HauteurMax);

/// <summary>Une carte réseau filaire branchée, et la vitesse négociée avec la box ou le commutateur.</summary>
public sealed record LienFilaire(string Carte, long Debit);

public static partial class Diagnostic
{
    // --- Écrans ---

    /// <summary>
    /// Un écran rapide laissé à 60 Hz, ou une définition plus basse que la sienne : réglages oubliés après un
    /// changement d'écran ou de pilote. Les écrans sont numérotés, jamais nommés.
    /// </summary>
    internal static Constat Ecran(EcranBranche e)
    {
        var sujet = $"Écran {e.Numero}";
        var mode = $"{e.Largeur} × {e.Hauteur} à {e.Frequence} Hz";
        // 59 et 60 Hz sont le même réglage, arrondi autrement.
        if (e.FrequenceMax > e.Frequence + 1)
            return new Constat(sujet, $"{mode}, alors qu'il peut aller jusqu'à {e.FrequenceMax} Hz.", Niveau.Alerte,
                "Paramètres, Système, Affichage, Affichage avancé : choisis la fréquence d'actualisation la plus haute. Si elle n'apparaît pas, le câble (HDMI ancien) ou le port la limite ; un câble DisplayPort la débloque souvent.");
        if ((long)e.LargeurMax * e.HauteurMax > (long)e.Largeur * e.Hauteur)
            return new Constat(sujet, $"{mode} ; l'écran affiche jusqu'à {e.LargeurMax} × {e.HauteurMax}.", Niveau.Information,
                "Une définition plus basse que celle de l'écran rend l'image floue. Pour agrandir le texte, mieux vaut garder sa définition et régler la mise à l'échelle (Paramètres, Affichage).");
        return new Constat(sujet, $"{mode}, le meilleur réglage de l'écran.", Niveau.Bon);
    }

    internal static IReadOnlyList<EcranBranche> Ecrans()
    {
        var liste = new List<EcranBranche>();
        var peripherique = new PeripheriqueAffichage { Taille = Marshal.SizeOf<PeripheriqueAffichage>() };
        for (uint i = 0; EnumDisplayDevicesW(null, i, ref peripherique, 0); i++, peripherique = new PeripheriqueAffichage { Taille = Marshal.SizeOf<PeripheriqueAffichage>() })
        {
            if ((peripherique.Etat & RattacheAuBureau) == 0)
                continue;
            var actuel = new ModeAffichage { Taille = (short)Marshal.SizeOf<ModeAffichage>() };
            if (!EnumDisplaySettingsW(peripherique.Nom, ReglagesActuels, ref actuel) || actuel.Largeur == 0)
                continue;
            int frequenceMax = actuel.Frequence, largeurMax = actuel.Largeur, hauteurMax = actuel.Hauteur;
            var mode = new ModeAffichage { Taille = (short)Marshal.SizeOf<ModeAffichage>() };
            for (int m = 0; EnumDisplaySettingsW(peripherique.Nom, m, ref mode); m++)
            {
                if (mode.Largeur == actuel.Largeur && mode.Hauteur == actuel.Hauteur && mode.Frequence > frequenceMax)
                    frequenceMax = mode.Frequence;
                if ((long)mode.Largeur * mode.Hauteur > (long)largeurMax * hauteurMax)
                    (largeurMax, hauteurMax) = (mode.Largeur, mode.Hauteur);
            }
            liste.Add(new EcranBranche(liste.Count + 1, actuel.Largeur, actuel.Hauteur, actuel.Frequence, frequenceMax, largeurMax, hauteurMax));
        }
        return liste;
    }

    private const int RattacheAuBureau = 0x1, ReglagesActuels = -1;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PeripheriqueAffichage
    {
        public int Taille;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Nom;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Texte;
        public int Etat;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Identifiant;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Cle;
    }

    /// <summary>DEVMODEW, réduit à ce qui sert ; la mise en page suit celle de Windows champ par champ.</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ModeAffichage
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Peripherique;
        public short VersionSpec, VersionPilote, Taille, Supplement;
        public int Champs, PositionX, PositionY, Orientation, SortieFixe;
        public short Couleur, RectoVerso, ResolutionY, PoliceTT, Assemblage;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Formulaire;
        public short PixelsLogiques;
        public int BitsParPixel, Largeur, Hauteur, Drapeaux, Frequence;
        public int Icm, IntentionIcm, Support, Tramage, Reserve1, Reserve2, LargeurPanoramique, HauteurPanoramique;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevicesW(string? peripherique, uint numero, ref PeripheriqueAffichage resultat, uint drapeaux);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettingsW(string peripherique, int mode, ref ModeAffichage resultat);

    // --- Réseau filaire ---

    /// <summary>
    /// Un câble qui ne passe qu'à 100 Mb/s bride une connexion plus rapide sans rien dire : quatre fils sur huit
    /// abîmés, câble trop ancien ou port fatigué. Rien à dire au-delà de 1 Gb/s, ni sans câble branché.
    /// </summary>
    internal static Constat? Filaire(IReadOnlyList<LienFilaire> liens)
    {
        if (liens.Count == 0)
            return null;
        var lent = liens.MinBy(l => l.Debit)!;
        if (lent.Debit < 1_000_000_000)
            return new Constat("Câble réseau", $"Branché à {Debit(lent.Debit)} seulement.", Niveau.Alerte,
                "Ta connexion peut dépasser ce débit. Essaie un autre câble (catégorie 5e ou mieux, les huit fils) et un autre port de la box ; si rien ne change, la carte réseau ou la box s'est réglée trop bas.");
        return new Constat("Câble réseau", $"Branché à {Debit(lent.Debit)}.", Niveau.Bon);
    }

    internal static string Debit(long bits) => bits >= 1_000_000_000
        ? $"{bits / 1_000_000_000.0:0.#} Gb/s"
        : $"{bits / 1_000_000} Mb/s";

    /// <summary>Cartes physiques reliées par câble (802.3) et connectées.</summary>
    internal static IReadOnlyList<LienFilaire> LiensFilaires()
    {
        using var recherche = new ManagementObjectSearcher(@"root\StandardCimv2",
            "SELECT InterfaceDescription, Speed, MediaConnectState, NdisPhysicalMedium, ConnectorPresent FROM MSFT_NetAdapter");
        var liste = new List<LienFilaire>();
        foreach (ManagementObject carte in recherche.Get())
            using (carte)
                if (carte["ConnectorPresent"] is true && Convert.ToUInt32(carte["NdisPhysicalMedium"] ?? 0) == Ethernet
                    && Convert.ToUInt32(carte["MediaConnectState"] ?? 0) == Connecte && Convert.ToUInt64(carte["Speed"] ?? 0UL) is var debit and > 0)
                    liste.Add(new LienFilaire(carte["InterfaceDescription"] as string ?? "", (long)Math.Min(debit, long.MaxValue)));
        return liste;
    }

    private const uint Ethernet = 14, Connecte = 1;
}
