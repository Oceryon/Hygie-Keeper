using Hygie.Coeur.Optimisation;

namespace Hygie.Coeur.Depannage;

/// <summary>Ce qui ne marche pas, avec les mots de celui qui le constate.</summary>
public enum Symptome { Son, Micro, Internet, Bluetooth, Imprimante, Camera, Usb }

public enum GenreGeste
{
    /// <summary>Ouvre une page de Windows : la cible est son adresse.</summary>
    Ouvrir,

    /// <summary>Remet le volume à un niveau audible et enlève la sourdine ; la cible est le son ou le micro.</summary>
    Son,

    /// <summary>Allume le Bluetooth.</summary>
    Bluetooth,

    /// <summary>Remet en marche un service de Windows : la cible est son nom, et il faut être administrateur.</summary>
    Service,

    /// <summary>Vide la file d'impression. Administrateur.</summary>
    Impression,
}

/// <param name="Nom">Ce qu'écrit le bouton.</param>
public sealed record Geste(GenreGeste Genre, string Nom, string Cible = "")
{
    public bool DemandeAdmin => Genre is GenreGeste.Service or GenreGeste.Impression;
}

/// <summary>Une chose regardée, et ce qu'on peut y faire.</summary>
public sealed record Controle(string Nom, Niveau Niveau, string Detail, Geste? Geste = null);

/// <summary>Ce que Hygie a regardé, dans l'ordre où il vaut mieux s'en occuper.</summary>
/// <param name="Essais">Ce qu'aucun programme ne voit : un câble, un bouton, une pile.</param>
public sealed record Verdict(Symptome Symptome, IReadOnlyList<Controle> Controles, IReadOnlyList<string> Essais)
{
    /// <summary>Le premier contrôle en défaut est le plus près de la cause : ils sont rangés de la source vers l'oreille.</summary>
    public Controle? Cause => Controles.FirstOrDefault(c => c.Niveau == Niveau.Alerte);

    public string Conclusion => Cause is { } c ? $"À voir d'abord : « {c.Nom} »."
        : "Hygie n'a rien trouvé d'anormal dans Windows. Le reste se vérifie à la main.";
}

/// <summary>Où en est un service de Windows.</summary>
public enum EtatService { Absent, EnMarche, Arrete, Desactive }

/// <summary>Un périphérique que Windows dit en défaut.</summary>
public sealed record EnDefaut(string Nom, string Probleme);
