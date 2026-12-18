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
        if (!ComponentDefaults.TakesDefaults(typeof(TComponent)))
        {
            throw new ArgumentException(
                $"{typeof(TComponent).Name} doesn't take app defaults: only IzzyBlazor's components do.", nameof(parameter));
        }
        if (parameter.Body is not MemberExpression { Member: PropertyInfo property } member || member.Expression is not ParameterExpression
            || property.GetCustomAttribute<ParameterAttribute>() is not { CaptureUnmatchedValues: false } || !property.CanWrite)
        {
            throw new ArgumentException(
                $"Defaults<{typeof(TComponent).Name}>().Set takes one of its parameters, such as .Set(c => c.Size, ControlSize.Lg); {parameter} isn't one.",
                nameof(parameter));
        }
        if (typeof(TComponent).GetCustomAttributes<RefusesParameterAttribute>(inherit: true).Any(r => r.Name == property.Name))
        {
            throw new ArgumentException($"{typeof(TComponent).Name} doesn't take {property.Name}.", nameof(parameter));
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

    /// <summary>Whether <paramref name="type"/> sets the app's defaults: IzzyBlazor's parts, fields and ErrorGuard do.</summary>
    public static bool TakesDefaults(Type type)
    {
        if (typeof(IzzyPartBase).IsAssignableFrom(type) || typeof(ErrorGuard).IsAssignableFrom(type)) return true;
        for (var t = type; t is not null; t = t.BaseType)
        {
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(FieldBase<>)) return true;
        }
        return false;
    }

    public void Add(Type component, PropertyInfo property, object? value)
    {
        lock (_registered)
        {
            _registered.Add((component.IsGenericType ? component.GetGenericTypeDefinition() : component, property, value));
            _byType.Clear();
        }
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
        (Type, PropertyInfo, object?)[] registeredNow;
        lock (_registered) registeredNow = [.. _registered];
        foreach (var (registered, property, value) in registeredNow)
        {
            if (registered != key) continue;
            // Another item type of a generic component has its own property of the same name.
            var target = property.ReflectedType == type ? property : Closest(type, property.Name);
            if (target is null || value is not null && !target.PropertyType.IsInstanceOfType(value)) continue;
            found[property.Name] = (target, value);
        }
        return [.. found.Values];
    }

    // The property a type's tag sets by that name: a parameter re-declared with `new` has one per level, and the
    // most derived wins.
    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "A component's public properties are kept for the renderer, which sets its parameters by reflection.")]
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "A component's public properties are kept for the renderer, which sets its parameters by reflection.")]
    private static PropertyInfo? Closest(Type type, string name)
    {
        for (var t = type; t is not null; t = t.BaseType)
        {
            if (t.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly) is { } found) return found;
        }
        return null;
    }
}
