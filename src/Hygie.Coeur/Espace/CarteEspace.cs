namespace Hygie.Coeur.Espace;

/// <summary>Une case de la carte : sa place dans l'image, et le rang de l'élément qu'elle montre.</summary>
public readonly record struct Case(int Rang, double X, double Y, double Largeur, double Hauteur);

/// <summary>
/// Carte en rectangles (« treemap ») : chaque élément occupe une surface proportionnelle à son poids.
/// Méthode « squarified » de Bruls, Huizing et van Wijk (2000), qui garde des cases proches du carré,
/// donc faciles à comparer et à viser à la souris.
/// </summary>
public static class CarteEspace
{
    /// <param name="poids">Du plus lourd au plus léger ; les poids nuls ou négatifs n'ont pas de case.</param>
    public static IReadOnlyList<Case> Disposer(IReadOnlyList<double> poids, double largeur, double hauteur)
    {
        var cases = new List<Case>();
        double total = poids.Where(p => p > 0).Sum();
        if (total <= 0 || largeur <= 0 || hauteur <= 0)
            return cases;
        double echelle = largeur * hauteur / total;
        var reste = Enumerable.Range(0, poids.Count).Where(i => poids[i] > 0).OrderByDescending(i => poids[i])
            .Select(i => (Rang: i, Aire: poids[i] * echelle)).ToList();

        double x = 0, y = 0;
        int debut = 0;
        while (debut < reste.Count)
        {
            double cote = Math.Min(largeur, hauteur);
            if (cote <= 0)
                break;
            // On remplit la rangée tant que les cases y gagnent en rondeur.
            int fin = debut + 1;
            double somme = reste[debut].Aire, pire = Allongement(reste[debut].Aire, reste[debut].Aire, somme, cote);
            while (fin < reste.Count)
            {
                double essai = Allongement(reste[debut].Aire, reste[fin].Aire, somme + reste[fin].Aire, cote);
                if (essai > pire)
                    break;
                pire = essai;
                somme += reste[fin++].Aire;
            }
            double epaisseur = fin == reste.Count ? Math.Max(largeur, hauteur) : somme / cote, avance = 0;
            for (int i = debut; i < fin; i++)
            {
                double part = reste[i].Aire / somme * cote;
                cases.Add(largeur >= hauteur
                    ? new Case(reste[i].Rang, x, y + avance, epaisseur, part)
                    : new Case(reste[i].Rang, x + avance, y, part, epaisseur));
                avance += part;
            }
            if (largeur >= hauteur)
                (x, largeur) = (x + epaisseur, largeur - epaisseur);
            else
                (y, hauteur) = (y + epaisseur, hauteur - epaisseur);
            debut = fin;
        }
        return cases;
    }

    /// <summary>Rapport entre les côtés de la case la plus allongée d'une rangée ; 1 pour un carré.</summary>
    private static double Allongement(double plusGrande, double plusPetite, double somme, double cote) =>
        Math.Max(cote * cote * plusGrande / (somme * somme), somme * somme / (cote * cote * plusPetite));
}
