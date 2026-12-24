using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis;

/// <summary>
/// Relève les phrases du code, telles qu'elles arriveront à l'écran : une phrase à trous devient « {0} fichiers dans {1} », deux
/// morceaux ajoutés n'en font qu'une, et Mots.Nombre donne son singulier et son pluriel. Chargé par textes.ps1.
/// </summary>
public sealed class Textes : CSharpSyntaxWalker
{
    // Rien de ce que reçoivent ces méthodes ne s'affiche.
    private static readonly HashSet<string> Muettes = new(StringComparer.Ordinal)
    {
        "Noter", "NoterErreur", "OpenSubKey", "CreateSubKey", "GetValue", "SetValue", "DeleteValue", "DeleteSubKeyTree", "GetEnvironmentVariable", "StartsWith", "EndsWith", "Contains", "IndexOf", "LastIndexOf",
        "Replace", "Split", "Equals", "TrimStart", "TrimEnd", "Trim", "Combine", "GetProperty", "TryGetProperty", "IsMatch", "Match", "Matches", "GetCultureInfo", "Chemin", "FindResource", "TryFindResource", "GetField", "GetMethod",
        "Journaliser", "Garder", "Charger", "Filtre", "ParseExact", "TryParseExact", "GetType", "InvokeMember", "ExtendedProperty", "NewGuid", "GetNodes", "SelectNodes", "SelectSingleNode", "Element", "Elements", "Attribute", "Descendants", "Signaler",
    };

    private readonly List<(string Texte, string Fichier, int Ligne)> _releve = new();
    private string _fichier = "";

    public static List<string[]> Relever(IEnumerable<string> fichiers)
    {
        var t = new Textes();
        foreach (var f in fichiers)
        {
            t._fichier = Path.GetFileName(f);
            t.Visit(CSharpSyntaxTree.ParseText(File.ReadAllText(f)).GetRoot());
        }
        return t._releve.Select(r => new[] { r.Texte, r.Fichier, r.Ligne.ToString() }).ToList();
    }

    public override void VisitAttribute(AttributeSyntax node) { }
    public override void VisitCaseSwitchLabel(CaseSwitchLabelSyntax node) { }
    public override void VisitConstantPattern(ConstantPatternSyntax node) { }
    public override void VisitBracketedArgumentList(BracketedArgumentListSyntax node) { }

    public override void VisitInvocationExpression(InvocationExpressionSyntax node)
    {
        var nom = node.Expression switch { MemberAccessExpressionSyntax m => m.Name.Identifier.Text, IdentifierNameSyntax i => i.Identifier.Text, MemberBindingExpressionSyntax b => b.Name.Identifier.Text, _ => "" };
        if (nom is "Nombre" or "Accorder" && node.ArgumentList.Arguments.Count is 2 or 3 && node.Expression.ToString().StartsWith("Mots."))
        {
            var avant = nom == "Nombre" ? "{0} " : "";
            var args = node.ArgumentList.Arguments;
            foreach (var un in Branches(args[1].Expression))
            {
                Ajouter(avant + un, node);
                if (args.Count == 2)
                    Ajouter(avant + string.Join(' ', un.Split(' ').Select(m => m.Length == 0 || m[^1] is 's' or 'x' or 'z' ? m : m + "s")), node);
            }
            if (args.Count == 3)
                foreach (var plusieurs in Branches(args[2].Expression))
                    Ajouter(avant + plusieurs, node);
            Visit(args[0]);
            return;
        }
        if (Muettes.Contains(nom))
        {
            // La cible, elle, peut être une phrase : « $"…".Trim() ».
            Visit(node.Expression);
            return;
        }
        base.VisitInvocationExpression(node);
    }

    public override void VisitBinaryExpression(BinaryExpressionSyntax node)
    {
        if (node.IsKind(SyntaxKind.EqualsExpression) || node.IsKind(SyntaxKind.NotEqualsExpression))
        {
            // Un texte comparé ne s'affiche pas ; la question d'une boîte, dont on compare la réponse, si.
            foreach (var cote in new[] { node.Left, node.Right }.OfType<InvocationExpressionSyntax>().Where(i => i.Expression.ToString().EndsWith("MessageBox.Show")))
                Visit(cote);
            return;
        }
        if (node.IsKind(SyntaxKind.AddExpression) && EstTexte(node))
            Phrase(node);
        else
            base.VisitBinaryExpression(node);
    }

    public override void VisitLiteralExpression(LiteralExpressionSyntax node)
    {
        if (node.IsKind(SyntaxKind.StringLiteralExpression))
            Phrase(node);
    }

    public override void VisitInterpolatedStringExpression(InterpolatedStringExpressionSyntax node) => Phrase(node);

    private static bool EstTexte(ExpressionSyntax e) => e switch
    {
        LiteralExpressionSyntax l => l.IsKind(SyntaxKind.StringLiteralExpression),
        InterpolatedStringExpressionSyntax => true,
        ParenthesizedExpressionSyntax p => EstTexte(p.Expression),
        ConditionalExpressionSyntax c => EstTexte(c.WhenTrue) || EstTexte(c.WhenFalse),
        BinaryExpressionSyntax b when b.IsKind(SyntaxKind.AddExpression) => EstTexte(b.Left) || EstTexte(b.Right),
        _ => false,
    };

    private IEnumerable<string> Branches(ExpressionSyntax e) => e switch
    {
        ParenthesizedExpressionSyntax p => Branches(p.Expression),
        ConditionalExpressionSyntax c => Branches(c.WhenTrue).Concat(Branches(c.WhenFalse)),
        _ => new[] { Decalee(Modele(e)) },
    };

    // Le nombre prend le trou zéro : ceux de la phrase viennent après.
    private static string Decalee(string modele) => Regex.Replace(modele, @"\{(\d+)\}", m => "{" + (int.Parse(m.Groups[1].Value) + 1) + "}");

    private void Phrase(ExpressionSyntax e) => Ajouter(Modele(e), e);

    private string Modele(ExpressionSyntax e)
    {
        var sortie = new StringBuilder();
        int trous = 0;
        bool dernierTrou = false;
        void Trou(ExpressionSyntax dedans)
        {
            Visit(dedans);
            if (!dernierTrou)
                sortie.Append('{').Append(trous++).Append('}');
            dernierTrou = true;
        }
        void Litteral(string texte)
        {
            if (texte.Length == 0)
                return;
            sortie.Append(texte);
            dernierTrou = false;
        }
        void Suivre(ExpressionSyntax x)
        {
            switch (x)
            {
                case LiteralExpressionSyntax l when l.IsKind(SyntaxKind.StringLiteralExpression):
                    Litteral(l.Token.ValueText);
                    break;
                case InterpolatedStringExpressionSyntax i:
                    foreach (var c in i.Contents)
                        if (c is InterpolatedStringTextSyntax t)
                            Litteral(t.TextToken.ValueText);
                        else
                            Trou(((InterpolationSyntax)c).Expression);
                    break;
                case BinaryExpressionSyntax b when b.IsKind(SyntaxKind.AddExpression):
                    Suivre(b.Left);
                    Suivre(b.Right);
                    break;
                case ParenthesizedExpressionSyntax { Expression: BinaryExpressionSyntax or LiteralExpressionSyntax or InterpolatedStringExpressionSyntax } p:
                    Suivre(p.Expression);
                    break;
                default:
                    Trou(x);
                    break;
            }
        }
        Suivre(e);
        return sortie.ToString();
    }

    private void Ajouter(string texte, SyntaxNode ou)
    {
        if (SeLit(texte))
            _releve.Add((texte, _fichier, ou.GetLocation().GetLineSpan().StartLinePosition.Line + 1));
    }

    /// <summary>Une phrase, et non un chemin, une clé, un identifiant ou une commande.</summary>
    private static bool SeLit(string t)
    {
        var nu = Regex.Replace(t, @"\{\d+\}", "\u0001");
        if (!Regex.IsMatch(nu, "[a-zà-ÿ]{2}|^[A-Z][a-z] [A-Z]") || Regex.IsMatch(nu, @"^(https?:|[A-Z]:\\|\\\\|HK|SOFTWARE|SYSTEM\\|root\\|ms-|--|/)|\\[A-Za-z]+\\|[<>]\w+[ />]|SELECT .* FROM|\w=\w+;|^\w+\.\w+(\.\w+)*$"))
            return false;
        return Regex.IsMatch(nu, "[àâéèêëîïôùûçœÀÉÈÊÔÇ]") || Regex.IsMatch(nu, @"[A-Za-z]{2,}[ ,:].*[A-Za-z]{2,}") || Regex.IsMatch(nu, "^[A-Z][a-z]{2,}$") || Regex.IsMatch(nu, @"^[A-Z][a-z]+(['-][a-z]+)+$|^\d+ [a-z]{2,}|(^|\u0001)[A-Z][a-z]+ \u0001|^[A-Z][a-z]+ [A-Z]+$") || Regex.IsMatch(nu, "\u0001.*(^|[ (.])[a-z]{2,}|(^|[ (.])[a-z]{2,}.*\u0001") || Regex.IsMatch(nu, @"^[a-z]{3,}$|^[LD]'[a-z]{3,}$|^[A-Z][a-z]{2,} : \u0001");
    }
}
