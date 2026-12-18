using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.AspNetCore.Components;

namespace IzzyBlazor;

/// <summary>
/// The app's default values for one component's parameters, from <see cref="IzzyBlazorOptions.Defaults{TComponent}"/>.
/// </summary>
/// <example>
/// <code>
/// o.Defaults&lt;DialogFooter&gt;().Set(f => f.StackBelow, Breakpoint.Sm);
/// </code>
/// </example>
public sealed class ComponentDefaults<TComponent> where TComponent : IComponent
{
    private readonly ComponentDefaults _all;

    internal ComponentDefaults(ComponentDefaults all) => _all = all;

    /// <summary>
    /// Sets <paramref name="parameter"/>'s default to <paramref name="value"/>, such as
    /// <c>.Set(f => f.StackBelow, Breakpoint.Sm)</c>. A value written on the component's tag still wins,
    /// <c>@null</c> included. Returns this, for the component's next parameter.
    /// </summary>
    public ComponentDefaults<TComponent> Set<TValue>(Expression<Func<TComponent, TValue>> parameter, TValue value)
    {
        ArgumentNullException.ThrowIfNull(parameter);
        if (parameter.Body is not MemberExpression { Member: PropertyInfo property } member || member.Expression is not ParameterExpression
            || property.GetCustomAttribute<ParameterAttribute>() is not { CaptureUnmatchedValues: false } || !property.CanWrite)
        {
            throw new ArgumentException(
                $"Defaults<{typeof(TComponent).Name}>().Set takes one of its parameters, such as .Set(c => c.Size, ControlSize.Lg); {parameter} isn't one.",
                nameof(parameter));
        }
        _all.Add(typeof(TComponent), property, value);
        return this;
    }
}

/// <summary>
/// Every registered default (<see cref="IzzyBlazorOptions.Defaults{TComponent}"/>). A component gets its own before
/// its tag's parameters, so a value written on the tag wins. They reach that component only, not the components built
/// on it; a generic component's reach every item type of it (a value typed by the item only its own).
/// </summary>
internal sealed class ComponentDefaults
{
    private readonly List<(Type Key, PropertyInfo Property, object? Value)> _registered = [];
    private readonly ConcurrentDictionary<Type, (PropertyInfo Property, object? Value)[]> _byType = new();

    public void Add(Type component, PropertyInfo property, object? value)
    {
        _registered.Add((component.IsGenericType ? component.GetGenericTypeDefinition() : component, property, value));
        _byType.Clear();
    }

    /// <summary>Sets the registered defaults on <paramref name="component"/>, before its tag's parameters.</summary>
    public void Apply(IComponent component)
    {
        if (_registered.Count == 0) return;
        foreach (var (property, value) in _byType.GetOrAdd(component.GetType(), For)) property.SetValue(component, value);
    }

    // One component type's defaults, a later Set of the same parameter winning.
    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "A component's public properties are kept for the renderer, which sets its parameters by reflection.")]
    private (PropertyInfo, object?)[] For(Type type)
    {
        var key = type.IsGenericType ? type.GetGenericTypeDefinition() : type;
        var found = new Dictionary<string, (PropertyInfo, object?)>();
        foreach (var (registered, property, value) in _registered)
        {
            if (registered != key) continue;
            // Another item type of a generic component has its own property of the same name.
            var target = property.ReflectedType == type ? property : type.GetProperty(property.Name, BindingFlags.Instance | BindingFlags.Public);
            if (target is null || value is not null && !target.PropertyType.IsInstanceOfType(value)) continue;
            found[property.Name] = (target, value);
        }
        return [.. found.Values];
    }
}
