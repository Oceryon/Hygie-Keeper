using Hygie.Coeur.Entretien;
using Hygie.Coeur.Optimisation;

namespace Hygie.Coeur.Depannage;

/// <param name="Reliee">Une carte réseau est branchée ou reliée à un Wi-Fi.</param>
/// <param name="Adresse">La box lui a donné une adresse.</param>
/// <param name="BoxRepond">Nul : certaines ne répondent jamais à cette question.</param>
/// <param name="Portail">Un hôtel, une gare : une page attend une inscription.</param>
/// <param name="Noms">Les adresses des sites se trouvent (DNS).</param>
/// <param name="Mandataire">L'adresse d'un serveur mandataire réglé dans Windows ; vide sans.</param>
/// <param name="Vpn">Le VPN en marche ; vide sans.</param>
public sealed record EtatInternet(bool ACarte, bool Reliee, bool SansFil, bool Adresse, bool? BoxRepond, bool Internet, bool Portail, bool Noms, string Mandataire, string Vpn);

/// <param name="Allume">Nul si Windows ne le dit pas.</param>
public sealed record EtatBluetooth(bool Present, bool? Allume, EtatService Service, IReadOnlyList<EnDefaut> Defauts);

/// <param name="PourTous">Le droit général de Windows ; <paramref name="PourLeBureau"/>, celui des programmes ordinaires.</param>
/// <param name="Occupants">Qui s'en sert en ce moment.</param>
public sealed record EtatCapteur(bool PourTous, bool PourLeBureau, IReadOnlyList<string> Occupants);

/// <param name="Nom">Ce que Windows en dit, « SanDisk Ultra ».</param>
/// <param name="SansLettre">Il a au moins une partition, mais aucune n'a de lettre.</param>
/// <param name="Illisible">Aucune partition, ou un format que Windows ne lit pas.</param>
public sealed record DisqueUsb(string Nom, bool SansLettre, bool Illisible);

/// <summary>
/// De ce que dit Windows à ce qu'il faut faire. Aucune de ces fonctions n'interroge quoi que ce soit : elles s'essaient
/// donc avec les pannes que ce PC n'a pas.
/// </summary>
internal static class Jugement
{
    /// <summary>En dessous, on croit que le son est coupé.</summary>
    public const int Inaudible = 5;

    private static Controle Bon(string nom, string detail) => new(nom, Niveau.Bon, detail);
    private static Controle Alerte(string nom, string detail, Geste? geste = null) => new(nom, Niveau.Alerte, detail, geste);

    private static Controle Service(string nom, string service, EtatService etat) => etat switch
    {
        EtatService.EnMarche => Bon(nom, "En marche."),
        EtatService.Absent => Alerte(nom, "Windows n'a plus ce service. « Réparer les fichiers de Windows », dans Mises à jour, le remet en général."),
        _ => Alerte(nom, etat == EtatService.Desactive ? "Désactivé : un programme ou un réglage l'a empêché de démarrer." : "Arrêté.", new(GenreGeste.Service, "Le remettre en marche", service)),
    };

    private static IEnumerable<Controle> Defauts(IReadOnlyList<EnDefaut> defauts) =>
        defauts.Select(d => Alerte("Matériel en défaut", $"{d.Nom} : {d.Probleme}", new(GenreGeste.Ouvrir, "Gestionnaire de périphériques", Constats.Gestionnaire)));

    public static Verdict Son(EtatSon son, EtatService service, IReadOnlyList<EnDefaut> defauts)
    {
        var c = new List<Controle> { Service("Service de son de Windows", Constats.ServiceSon, service) };
        c.AddRange(Defauts(defauts));
        if (son.ParDefaut is not { } p)
            c.Add(Alerte("Sortie choisie", "Windows ne voit ni haut-parleur ni casque.", new(GenreGeste.Ouvrir, "Réglages du son", Constats.PageSon)));
        else
        {
            c.Add(p.Muette ? Alerte("Sourdine", $"« {p.Nom} » est en sourdine.", new(GenreGeste.Son, "Remettre le son"))
                : p.Volume < Inaudible ? Alerte("Volume", $"« {p.Nom} » est à {p.Volume} %.", new(GenreGeste.Son, "Remettre le son"))
                : Bon("Volume", $"« {p.Nom} » est à {p.Volume} %."));
            // Une seule sortie : rien à choisir. Plusieurs : le son part peut-être vers un écran sans haut-parleur.
            if (son.Autres.Count > 0)
                c.Add(new("Sortie choisie", Niveau.Information, $"Le son part vers « {p.Nom} ». Aussi branché : {string.Join(", ", son.Autres)}. Si tu attends le son ailleurs, change de sortie.",
                    new(GenreGeste.Ouvrir, "Changer de sortie", Constats.PageSon)));
            if (son.Muets.Count > 0)
                c.Add(Alerte("Mélangeur de Windows", $"Coupé pour : {string.Join(", ", son.Muets.Select(m => m.Nom))}. Ce réglage tient d'un redémarrage à l'autre.", new(GenreGeste.Ouvrir, "Mélangeur", "ms-settings:apps-volume")));
        }
        return new(Symptome.Son, c, ["Le bouton de volume du casque, de l'enceinte ou de l'écran.", "La prise : le casque se branche souvent sur le trou vert, ou marqué d'un casque.",
            "Un autre programme : si une vidéo a du son et pas une autre, le lecteur de la seconde est peut-être en sourdine."]);
    }

    public static Verdict Micro(EtatSon micro, EtatCapteur droit, EtatService service, IReadOnlyList<EnDefaut> defauts)
    {
        var c = new List<Controle> { Service("Service de son de Windows", Constats.ServiceSon, service) };
        c.AddRange(Defauts(defauts));
        c.Add(Droit("micro", droit, "ms-settings:privacy-microphone"));
        if (micro.ParDefaut is not { } p)
            c.Add(Alerte("Micro choisi", "Windows ne voit aucun micro.", new(GenreGeste.Ouvrir, "Réglages du son", Constats.PageSon)));
        else
        {
            c.Add(p.Muette ? Alerte("Sourdine", $"« {p.Nom} » est coupé.", new(GenreGeste.Son, "Remettre le micro", Constats.Micro))
                : p.Volume < Inaudible ? Alerte("Volume", $"« {p.Nom} » est à {p.Volume} %.", new(GenreGeste.Son, "Remettre le micro", Constats.Micro))
                : Bon("Volume", $"« {p.Nom} » est à {p.Volume} %."));
            if (micro.Autres.Count > 0)
                c.Add(new("Micro choisi", Niveau.Information, $"Windows écoute « {p.Nom} ». Aussi branché : {string.Join(", ", micro.Autres)}. Beaucoup de logiciels d'appel ont leur propre choix, à vérifier aussi.",
                    new(GenreGeste.Ouvrir, "Changer de micro", Constats.PageSon)));
        }
        return new(Symptome.Micro, c, ["Le bouton muet du casque, ou sa perche relevée : beaucoup coupent le micro ainsi.", "La touche du clavier qui coupe le micro, souvent avec un voyant.",
            "Le logiciel d'appel lui-même : son bouton muet et le micro choisi dans ses réglages."]);
    }

    private static Controle Droit(string capteur, EtatCapteur e, string page) =>
        !e.PourTous ? Alerte("Permission de Windows", $"L'accès au {capteur} est coupé pour tout le PC.", new(GenreGeste.Ouvrir, "Permissions", page))
        : !e.PourLeBureau ? Alerte("Permission de Windows", $"L'accès au {capteur} est coupé pour les programmes de bureau, dont les navigateurs et la plupart des logiciels d'appel.", new(GenreGeste.Ouvrir, "Permissions", page))
        : Bon("Permission de Windows", "Accordée.");

    public static Verdict Camera(IReadOnlyList<string> cameras, EtatCapteur droit, IReadOnlyList<EnDefaut> defauts)
    {
        var c = Defauts(defauts).ToList();
        c.Add(cameras.Count > 0 ? Bon("Caméra", $"{string.Join(", ", cameras)}.")
            : Alerte("Caméra", "Windows n'en voit aucune. Sur un portable, une touche ou un cache peut la couper entièrement.", new(GenreGeste.Ouvrir, "Réglages des caméras", "ms-settings:camera")));
        // « L'accès au caméra » n'existe pas : la phrase est écrite pour elle.
        c.Add(!droit.PourTous ? Alerte("Permission de Windows", "L'accès à la caméra est coupé pour tout le PC.", new(GenreGeste.Ouvrir, "Permissions", "ms-settings:privacy-webcam"))
            : !droit.PourLeBureau ? Alerte("Permission de Windows", "L'accès à la caméra est coupé pour les programmes de bureau, dont les navigateurs.", new(GenreGeste.Ouvrir, "Permissions", "ms-settings:privacy-webcam"))
            : Bon("Permission de Windows", "Accordée."));
        if (droit.Occupants.Count > 0)
            c.Add(new("Déjà prise", Niveau.Information, $"{string.Join(", ", droit.Occupants)} s'en sert en ce moment. Un second programme n'obtient alors souvent qu'une image noire."));
        return new(Symptome.Camera, c, ["Le cache coulissant devant l'objectif.", "La touche du clavier marquée d'une caméra.", "Le navigateur : une icône de caméra barrée, à gauche de l'adresse, dit que le site n'y a pas droit."]);
    }

    public static Verdict Internet(EtatInternet e, IReadOnlyList<EnDefaut> defauts)
    {
        var c = Defauts(defauts).ToList();
        const string Page = "ms-settings:network-status";
        if (!e.ACarte)
            c.Add(Alerte("Carte réseau", "Windows n'en voit aucune en service.", new(GenreGeste.Ouvrir, "Réseau et Internet", Page)));
        else if (!e.Reliee)
            c.Add(Alerte("Liaison avec la box", "Ni câble branché, ni Wi-Fi relié. Vérifie que le mode avion est éteint.", new(GenreGeste.Ouvrir, "Réseaux Wi-Fi", "ms-settings:network-wifi")));
        else
        {
            c.Add(Bon("Liaison avec la box", e.SansFil ? "Relié en Wi-Fi." : "Câble branché."));
            c.Add(!e.Adresse ? Alerte("Adresse donnée par la box", "Aucune : la box n'a pas répondu à ce PC. La redémarrer règle presque toujours ce cas.")
                : e.BoxRepond == false ? new("Réponse de la box", Niveau.Information, "Elle ne répond pas à Hygie. Certaines ne le font jamais.")
                : Bon("Réponse de la box", e.BoxRepond == true ? "Elle répond." : "Elle a donné une adresse à ce PC."));
            c.Add(e.Portail ? Alerte("Internet", "Ce réseau attend une inscription ou un code : ouvre ton navigateur, sa page devrait s'afficher.")
                : e.Internet ? Bon("Internet", "Windows y a accès.")
                : Alerte("Internet", e.BoxRepond == true ? "La box répond, mais rien au-delà : la panne est sur la ligne ou chez l'opérateur." : "Windows n'y a pas accès."));
            if (e.Internet)
                c.Add(e.Noms ? Bon("Nom des sites", "Les adresses se trouvent.")
                    : Alerte("Nom des sites", "Internet marche, mais les noms des sites ne se trouvent pas (DNS). Remets « Automatique » dans les propriétés de ta connexion.", new(GenreGeste.Ouvrir, "Réseau et Internet", Page)));
        }
        if (e.Mandataire.Length > 0)
            c.Add(new("Serveur mandataire", e.Internet ? Niveau.Alerte : Niveau.Information, $"Les navigateurs passent par {e.Mandataire}. Si tu ne sais pas pourquoi, éteins-le : un programme retiré en laisse parfois un derrière lui.",
                new(GenreGeste.Ouvrir, "Serveur mandataire", "ms-settings:network-proxy")));
        if (e.Vpn.Length > 0)
            c.Add(new("VPN", Niveau.Information, $"« {e.Vpn} » est en marche : coupe-le un instant pour voir s'il est en cause."));
        return new(Symptome.Internet, c, ["Un autre appareil sur la même box : s'il n'a rien non plus, ce n'est pas le PC.", "Les voyants de la box, puis la débrancher trente secondes.",
            "La date et l'heure du PC : fausses, elles font refuser presque tous les sites."]);
    }

    public static Verdict Bluetooth(EtatBluetooth e)
    {
        var c = Defauts(e.Defauts).ToList();
        if (!e.Present)
            c.Add(Alerte("Puce Bluetooth", "Windows n'en voit pas. Ce PC n'en a peut-être pas ; sinon, elle est coupée par une touche ou par le BIOS."));
        else
        {
            c.Add(Bon("Puce Bluetooth", "Présente."));
            c.Add(Service("Service Bluetooth", Constats.ServiceBluetooth, e.Service));
            c.Add(e.Allume switch
            {
                false => Alerte("Bluetooth", "Éteint.", new(GenreGeste.Bluetooth, "L'allumer")),
                true => Bon("Bluetooth", "Allumé."),
                null => new("Bluetooth", Niveau.Information, "Windows ne dit pas s'il est allumé.", new(GenreGeste.Ouvrir, "Réglages Bluetooth", Constats.PageBluetooth)),
            });
        }
        return new(Symptome.Bluetooth, c, ["L'appareil est-il chargé, et en mode d'association ? En général, un bouton à tenir jusqu'à ce qu'un voyant clignote.",
            "Est-il déjà relié à un téléphone ou à un autre PC ? Coupe le Bluetooth de celui-là.", "Retire-le de la liste de Windows, puis ajoute-le de nouveau : c'est ce qui règle le plus souvent une association perdue."]);
    }

    public static Verdict Imprimante(IReadOnlyList<Entretien.Imprimante> toutes, EtatService service, IReadOnlyList<EnDefaut> defauts, DateTime maintenant)
    {
        var c = new List<Controle> { Service("Service d'impression", Constats.ServiceImpression, service) };
        c.AddRange(Defauts(defauts));
        var papier = toutes.Where(i => !i.Virtuelle).ToList();
        if (papier.Count == 0)
            c.Add(Alerte("Imprimante", "Windows n'en connaît aucune qui imprime sur papier.", new(GenreGeste.Ouvrir, "Ajouter une imprimante", Constats.PageImprimantes)));
        else if (toutes.FirstOrDefault(i => i.ParDefaut) is { Virtuelle: true } d)
            c.Add(Alerte("Imprimante choisie", $"Par défaut, Windows imprime vers « {d.Nom} », qui fait un fichier et non du papier.", new(GenreGeste.Ouvrir, "Choisir l'imprimante", Constats.PageImprimantes)));
        foreach (var i in papier)
            c.Add(i.Bloquee(maintenant) ? Alerte("File d'attente", $"« {i.Nom} » : {Systeme.Mots.Nombre(i.Documents, "document")} en attente, et rien n'avance.", new(GenreGeste.Impression, "Débloquer l'impression"))
                : i.HorsLigne ? Alerte("Liaison", $"« {i.Nom} » est hors ligne : éteinte, en veille, ou plus sur le même réseau que ce PC.", new(GenreGeste.Ouvrir, "Imprimantes", Constats.PageImprimantes))
                : Bon("Imprimante", $"« {i.Nom} » est prête."));
        return new(Symptome.Imprimante, c, ["L'écran ou les voyants de l'imprimante : papier, encre, capot.", "En Wi-Fi, elle doit être sur la même box que le PC. L'éteindre puis la rallumer suffit souvent.",
            "Le câble USB, sur une autre prise du PC."]);
    }

    public static Verdict Usb(IReadOnlyList<DisqueUsb> disques, IReadOnlyList<EnDefaut> defauts)
    {
        var c = Defauts(defauts).ToList();
        if (disques.Count == 0)
            c.Add(new("Clés et disques USB", defauts.Count > 0 ? Niveau.Information : Niveau.Alerte, "Windows n'en voit aucun de branché. Essaie une autre prise, de préférence à l'arrière du PC, puis un autre appareil : une clé vue nulle part est morte."));
        var gestion = new Geste(GenreGeste.Ouvrir, "Gestion des disques", Constats.GestionDisques);
        foreach (var d in disques)
            c.Add(d.Illisible ? Alerte("Contenu illisible", $"« {d.Nom} » est vu, mais Windows n'y lit rien. S'il contient des fichiers que tu veux, n'accepte pas de le formater : essaie d'abord un logiciel de récupération.", gestion)
                : d.SansLettre ? Alerte("Sans lettre", $"« {d.Nom} » est vu, mais il n'a pas de lettre : l'Explorateur ne le montre donc pas. Donne-lui-en une.", gestion)
                : Bon("Clés et disques USB", $"« {d.Nom} » est lu."));
        return new(Symptome.Usb, c, ["Une autre prise, directement sur le PC, sans rallonge ni boîtier.", "Un autre câble : beaucoup ne servent qu'à charger.", "Un autre PC : si elle n'y marche pas non plus, elle est en cause."]);
    }
}
