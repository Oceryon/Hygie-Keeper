using Hygie.Coeur.Entretien;

namespace Hygie.Coeur.Depannage;

/// <summary>Des pannes inventées, jugées par le vrai code : pour la démonstration et ses images.</summary>
public static class Exemples
{
    private static readonly EtatCapteur Permis = new(true, true, []);

    public static Verdict De(Symptome symptome) => symptome switch
    {
        Symptome.Son => Jugement.Son(new(new("Haut-parleurs", 64, true), ["Écran du salon"], []), EtatService.EnMarche, []),
        Symptome.Micro => Jugement.Micro(new(new("Micro du casque", 80, false), [], []), Permis with { PourLeBureau = false }, EtatService.EnMarche, []),
        Symptome.Camera => Jugement.Camera(["Caméra intégrée"], Permis with { Occupants = ["Messagerie Claire"] }, []),
        Symptome.Internet => Jugement.Internet(new(true, true, true, true, true, false, false, false, "", ""), []),
        Symptome.Bluetooth => Jugement.Bluetooth(new(true, false, EtatService.EnMarche, [])),
        Symptome.Imprimante => Jugement.Imprimante([new("Imprimante du bureau", "", "", true, false, false, true, 3, 1, null)], EtatService.EnMarche, [], DateTime.Now),
        _ => Jugement.Usb([new("Clé 64 Go", false, true)], []),
    };
}
