using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Systeme;

namespace Hygie.App;

/// <summary>La fiche de secours sur le papier : une page, noire sur blanc, lisible par quelqu'un d'autre.</summary>
internal static class Impression
{
    private const double Marge = 52, Grande = 16, Petite = 9.5;

    /// <summary>Vrai si elle est partie à l'imprimante, faux si la fenêtre d'impression a été refermée.</summary>
    public static bool Imprimer(EtatDuPc pc, DateTime maintenant)
    {
        var dialogue = new PrintDialog();
        if (dialogue.ShowDialog() != true)
            return false;
        dialogue.PrintDocument(((IDocumentPaginatorSource)Composer(pc, maintenant, new(dialogue.PrintableAreaWidth, dialogue.PrintableAreaHeight))).DocumentPaginator, Langue.T(Secours.Titre));
        return true;
    }

    /// <summary>Aussi grand que possible sur une seule page : à deux, l'une se perd.</summary>
    internal static FlowDocument Composer(EtatDuPc pc, DateTime maintenant, Size page)
    {
        for (double corps = Grande; ; corps -= 0.5)
        {
            var document = Ecrire(pc, maintenant, page, corps);
            var pages = ((IDocumentPaginatorSource)document).DocumentPaginator;
            pages.ComputePageCount();
            if (pages.PageCount <= 1 || corps <= Petite)
                return document;
        }
    }

    private static FlowDocument Ecrire(EtatDuPc pc, DateTime maintenant, Size page, double corps)
    {
        var document = new FlowDocument
        {
            PageWidth = page.Width, PageHeight = page.Height, PagePadding = new(Marge), ColumnWidth = double.PositiveInfinity, FontFamily = new("Segoe UI"), FontSize = corps,
            Foreground = Brushes.Black, Background = Brushes.White, TextAlignment = TextAlignment.Left, Language = System.Windows.Markup.XmlLanguage.GetLanguage(Langue.Code),
        };
        document.Blocks.Add(new Paragraph(new Run(Langue.T(Secours.Titre))) { FontSize = corps * 1.9, FontWeight = FontWeights.SemiBold, Margin = new(0) });
        document.Blocks.Add(new Paragraph(new Run(Langue.T(Secours.SousTitre(pc, maintenant)))) { Margin = new(0, 2, 0, corps * 0.6) });
        foreach (var partie in Secours.Fiche(pc, maintenant))
        {
            document.Blocks.Add(new Paragraph(new Run(Langue.T(partie.Titre))) { FontSize = corps * 1.2, FontWeight = FontWeights.SemiBold, Margin = new(0, corps * 0.9, 0, corps * 0.25), KeepWithNext = true });
            foreach (var ligne in partie.Lignes)
                document.Blocks.Add(new Paragraph(new Run(Langue.T(ligne))) { Margin = new(corps, 0, 0, corps * 0.35), LineHeight = corps * 1.45 });
        }
        return document;
    }
}
