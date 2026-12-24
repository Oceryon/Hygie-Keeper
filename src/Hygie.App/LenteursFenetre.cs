using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Threading;
using Hygie.Coeur.Systeme;

namespace Hygie.App;

/// <summary>
/// Dit ce que la fenêtre faisait pendant un gel. Tout ce qu'elle fait passe par sa file d'attente, une chose après
/// l'autre : chacune se mesure, et la plus longue depuis le dernier battement explique le retard. Sous un antivirus
/// d'entreprise, une bibliothèque de plus à charger coûte parfois une seconde : leur nombre se lit à côté.
/// </summary>
internal sealed class LenteursFenetre
{
    private readonly Stack<(DispatcherOperation Operation, long Depart)> _enCours = new();
    private DispatcherOperation? _pire;
    private TimeSpan _duree, _pause = GC.GetTotalPauseDuration();
    private int _bibliotheques;
    private bool _branche;

    /// <summary>Sans effet la seconde fois : le suivi peut s'allumer en route.</summary>
    public void Brancher(Dispatcher fenetre)
    {
        if (_branche)
            return;
        _branche = true;
        fenetre.Hooks.OperationStarted += (_, e) => _enCours.Push((e.Operation, Stopwatch.GetTimestamp()));
        fenetre.Hooks.OperationCompleted += (_, e) => Finir(e.Operation);
        fenetre.Hooks.OperationAborted += (_, e) => Finir(e.Operation);
        AppDomain.CurrentDomain.AssemblyLoad += (_, _) => Interlocked.Increment(ref _bibliotheques);
    }

    private void Finir(DispatcherOperation operation)
    {
        // Une opération retirée avant d'avoir commencé n'est pas dans la pile.
        if (!_enCours.TryPeek(out var derniere) || derniere.Operation != operation)
            return;
        _enCours.Pop();
        if (Stopwatch.GetElapsedTime(derniere.Depart) is var duree && duree > _duree)
            (_duree, _pire) = (duree, operation);
    }

    /// <summary>L'explication d'un retard, puis repart de zéro pour le battement suivant.</summary>
    public string Expliquer(TimeSpan retard)
    {
        var parties = new List<string>();
        // Une opération bien plus courte que le gel n'y est pour rien : le temps est passé dans un clic, une touche ou Windows.
        parties.Add(_pire is { } pire && _duree.Ticks * 2 > retard.Ticks ? $"étape : {Nom(pire)} ({_duree.TotalSeconds:0.0} s)" : "étape : la réponse à un clic ou à une touche, ou Windows lui-même");
        if (Volatile.Read(ref _bibliotheques) is > 0 and var n)
            parties.Add(Mots.Nombre(n, "bibliothèque chargée"));
        if (GC.GetTotalPauseDuration() - _pause is { TotalMilliseconds: >= 50 } pause)
            parties.Add($"mémoire triée pendant {pause.TotalMilliseconds:0} ms");
        return string.Join(", ", parties);
    }

    public void Repartir()
    {
        (_duree, _pire, _pause) = (default, null, GC.GetTotalPauseDuration());
        Interlocked.Exchange(ref _bibliotheques, 0);
    }

    /// <summary>
    /// WPF garde pour lui la méthode de chaque opération. Une suite de méthode asynchrone n'y paraît que sous le nom du
    /// mécanisme : on cherche alors, dans ce qu'il transporte, la méthode qui attendait.
    /// </summary>
    internal static string Nom(DispatcherOperation operation)
    {
        try
        {
            var type = typeof(DispatcherOperation);
            var methode = type.GetField("_method", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(operation) as Delegate;
            var porte = type.GetField("_args", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(operation);
            if (Suite(porte) is { } suite)
                return suite;
            var nom = methode is null ? "" : Lisible(methode.Method.DeclaringType, methode.Method.Name);
            return nom switch
            {
                _ when nom.Contains("RenderMessageHandler", StringComparison.Ordinal) => "dessin de la page",
                "" => $"priorité {operation.Priority}",
                _ => nom,
            };
        }
        // Rien de tout cela n'est promis par WPF : une version suivante peut l'avoir changé.
        catch (Exception e) when (e is TargetException or FieldAccessException or NotSupportedException or InvalidOperationException) { return $"priorité {operation.Priority}"; }
    }

    private static string? Suite(object? porte) => porte switch
    {
        // « [état, ...] » : le contexte de la fenêtre range la suite dans un tableau.
        object[] tableau => tableau.Select(Suite).FirstOrDefault(s => s is not null),
        Delegate { Target: { } cible } when Machine(cible.GetType()) is { } machine => Lisible(machine.DeclaringType, machine.Name),
        Delegate d when d.Method.DeclaringType?.Assembly == typeof(LenteursFenetre).Assembly => Lisible(d.Method.DeclaringType, d.Method.Name),
        _ => null,
    };

    /// <summary>La « machine à états » d'une méthode asynchrone, que son enveloppe porte dans son type.</summary>
    private static Type? Machine(Type enveloppe)
    {
        for (var t = enveloppe; t is not null; t = t.BaseType)
            if (t.IsGenericType && t.GetGenericArguments().FirstOrDefault(a => typeof(IAsyncStateMachine).IsAssignableFrom(a)) is { } machine)
                return machine;
        return null;
    }

    /// <summary>« AccueilVM » et « &lt;LireAsync&gt;d__12 » donnent « AccueilVM.LireAsync ».</summary>
    internal static string Lisible(Type? type, string methode)
    {
        // Le compilateur range les fonctions courtes dans des classes à lui, au nom sans intérêt.
        while (type is { DeclaringType: { } dehors } && type.Name.StartsWith('<'))
            type = dehors;
        var nom = methode.StartsWith('<') && methode.IndexOf('>') is > 1 and var fin ? methode[1..fin] : methode;
        return type is null ? nom : $"{type.Name}.{nom}";
    }
}
