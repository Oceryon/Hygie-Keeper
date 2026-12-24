using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Markup;
using Hygie.Coeur.Systeme;

namespace Hygie.App;

/// <summary>
/// Une liaison vers une phrase à lire : <c>Text="{app:Lu Resume}"</c>. En français, c'est une liaison ordinaire ; sinon, la
/// phrase passe par la traduction. Pas pour une valeur qu'on compare, ni pour un champ où l'on écrit.
/// </summary>
[MarkupExtensionReturnType(typeof(object))]
public sealed class LuExtension : MarkupExtension
{
    public LuExtension() { }
    public LuExtension(string chemin) => Chemin = chemin;

    [ConstructorArgument("chemin")]
    public string Chemin { get; set; } = "";

    [DefaultValue(null)]
    public string? StringFormat { get; set; }
    public BindingMode Mode { get; set; } = BindingMode.OneWay;
    /// <summary>Le nom d'un dossier, d'un programme, d'un réseau : « Images » y reste « Images ».</summary>
    public bool Propre { get; set; }
    public string? ElementName { get; set; }
    public RelativeSource? RelativeSource { get; set; }
    public object? FallbackValue { get; set; }

    public override object ProvideValue(IServiceProvider services)
    {
        var liaison = Chemin.Length == 0 ? new Binding() : new Binding(Chemin);
        liaison.Mode = Mode;
        if (ElementName is not null)
            liaison.ElementName = ElementName;
        if (RelativeSource is not null)
            liaison.RelativeSource = RelativeSource;
        if (FallbackValue is not null)
            liaison.FallbackValue = FallbackValue;
        if (Langue.Active || Chemin.Length == 0)
            liaison.Converter = new Lecture(StringFormat, Propre);
        else
            liaison.StringFormat = StringFormat;
        return liaison.ProvideValue(services);
    }

    /// <summary>La même liaison, pour ce qui se construit en code.</summary>
    internal static Binding Liaison(string chemin) => new(chemin) { Mode = BindingMode.OneWay, Converter = new Lecture(null) };

    private sealed class Lecture(string? format, bool propre = false) : IValueConverter
    {
        private static readonly CultureInfo Francais = CultureInfo.GetCultureInfo("fr-FR");

        public object? Convert(object? valeur, Type cible, object parametre, CultureInfo culture) => valeur switch
        {
            null => null,
            _ when format is not null => Langue.T(string.Format(Francais, format.Contains('{') ? format : $"{{0:{format}}}", valeur)),
            string texte => propre ? Langue.Nom(texte) : Langue.T(texte),
            _ when cible == typeof(string) => Langue.T(System.Convert.ToString(valeur, Francais) ?? ""),
            _ => valeur,
        };

        public object ConvertBack(object valeur, Type cible, object parametre, CultureInfo culture) => throw new NotSupportedException();
    }
}
