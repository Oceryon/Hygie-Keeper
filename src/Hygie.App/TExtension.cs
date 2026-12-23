using System.Windows.Markup;
using Hygie.Coeur.Systeme;

namespace Hygie.App;

/// <summary>
/// Un texte de page, dans la langue d'Hygie : <c>Text="{app:T 'Tout vérifier'}"</c>. Une apostrophe s'y écrit <c>\'</c>.
/// </summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TExtension(string francais) : MarkupExtension
{
    [ConstructorArgument("francais")]
    public string Francais { get; set; } = francais;

    public override object ProvideValue(IServiceProvider services) => Langue.T(Francais);
}
