using System.Runtime.InteropServices;

namespace Hygie.Coeur.Systeme;

/// <summary>Prévient les fenêtres ouvertes qu'une variable d'environnement a changé, comme le fait la fenêtre de Windows.</summary>
public static class Environnements
{
    private const int Diffusion = 0xFFFF, ChangementDeReglage = 0x001A, SiBloquee = 0x0002;

    /// <summary>Une fenêtre qui ne répond pas est sautée au bout d'une seconde : rien n'attend plus longtemps.</summary>
    public static void Annoncer() => SendMessageTimeout(Diffusion, ChangementDeReglage, 0, "Environment", SiBloquee, 1000, out _);

    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", CharSet = CharSet.Unicode)]
    private static extern nint SendMessageTimeout(nint fenetre, int message, nint parametre, string texte, int options, int delai, out nint resultat);
}
