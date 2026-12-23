using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;

namespace Hygie.App;

/// <summary>Socle MVVM minimal, pour ne dépendre d'aucune bibliothèque tierce.</summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Signaler([CallerMemberName] string? propriete = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propriete));

    protected bool Changer<T>(ref T champ, T valeur, [CallerMemberName] string? propriete = null)
    {
        if (EqualityComparer<T>.Default.Equals(champ, valeur))
            return false;
        champ = valeur;
        Signaler(propriete);
        return true;
    }

    /// <summary>
    /// Pour une case dont dépend un bouton : WPF ne réévalue les boutons qu'après la souris ou le clavier, pas
    /// quand la case est cochée par un lecteur d'écran.
    /// </summary>
    protected void Cocher(ref bool champ, bool valeur, [CallerMemberName] string? propriete = null)
    {
        if (Changer(ref champ, valeur, propriete))
            CommandManager.InvalidateRequerySuggested();
    }
}

public sealed class Commande(Action<object?> executer, Func<bool>? peutExecuter = null) : ICommand
{
    public Commande(Action executer, Func<bool>? peutExecuter = null) : this(_ => executer(), peutExecuter)
    {
    }

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public bool CanExecute(object? parametre) => peutExecuter?.Invoke() ?? true;

    public void Execute(object? parametre) => executer(parametre);
}

public sealed class CommandeAsynchrone(Func<Task> executer, Func<bool>? peutExecuter = null) : ICommand
{
    private static int _ouvertes;
    private bool _enCours;

    /// <summary>Vrai tant qu'une page travaille : ce n'est pas le moment de fermer l'application.</summary>
    public static bool UneEnCours => _ouvertes > 0;

    public static int Ouvertes => _ouvertes;

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public bool CanExecute(object? parametre) => !_enCours && (peutExecuter?.Invoke() ?? true);

    public async void Execute(object? parametre)
    {
        // Un bouton grisé ne passe jamais ici ; la recherche et les autres pages, si.
        if (!CanExecute(parametre))
            return;
        _enCours = true;
        _ouvertes++;
        CommandManager.InvalidateRequerySuggested();
        var action = SuiviFenetre.Action;
        long depart = System.Diagnostics.Stopwatch.GetTimestamp();
        try { await executer(); }
        finally
        {
            Hygie.Coeur.Systeme.Suivi.NoterDuree("commande", $"après « {action} », terminée", depart);
            _enCours = false;
            _ouvertes--;
            CommandManager.InvalidateRequerySuggested();
        }
    }
}

/// <summary>Vrai → Visible. Avec Inverse, vrai → Collapsed.</summary>
public sealed class VisibiliteBooleenne : IValueConverter
{
    public bool Inverse { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        (value is true) ^ Inverse ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Le nom seul d'un chemin complet.</summary>
public sealed class NomDeFichier : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => System.IO.Path.GetFileName(value as string ?? "");
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Texte vide ou nul → Collapsed.</summary>
public sealed class VisibiliteTexte : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        string.IsNullOrEmpty(value as string) ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Hauteur laissée à un cadre du bas une fois réservée celle donnée en paramètre : il défile plutôt que de chasser la liste.</summary>
public sealed class HauteurRestante : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is double hauteur && hauteur > 0 ? Math.Max(100, hauteur - double.Parse((string)parameter, CultureInfo.InvariantCulture)) : double.PositiveInfinity;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
