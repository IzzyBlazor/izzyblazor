using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using Microsoft.AspNetCore.Components.Forms;

namespace IzzyBlazor;

/// <summary>
/// Shows DataAnnotations' built-in messages the way careful forms word them (GOV.UK's pattern): "Enter
/// first name" in place of "The FirstName field is required.", named by the field's label, not its
/// property. Only a message the attribute made from its own default text is replaced; an
/// <c>ErrorMessage</c> or a resource message of the app's own shows as written. The validator's
/// messages stay as they are: the replacement is made where a message is shown.
/// </summary>
internal static class ValidationText
{
    private static readonly ConcurrentDictionary<(Type, string), (string Name, ValidationAttribute[] Defaults, bool List)> Attributes = new();

    /// <summary>
    /// The message to show for <paramref name="message"/> on <paramref name="field"/>: the library's
    /// wording when it is an attribute's default, otherwise <paramref name="message"/>.
    /// </summary>
    /// <param name="field">The field the message is about.</param>
    /// <param name="message">The message as the validator made it.</param>
    /// <param name="label">The field's label, or null for one made from the property.</param>
    /// <param name="text">The library's text, for the wording.</param>
    /// <param name="choice">Whether the field is picked from options ("Select …") rather than typed ("Enter …").</param>
    public static string Show(FieldIdentifier field, string message, string? label, bool choice, IzzyText text)
    {
        if (field.Model is null || string.IsNullOrEmpty(field.FieldName))
        {
            return message;
        }

        var (name, defaults, list) = Attributes.GetOrAdd((field.Model.GetType(), field.FieldName), static key => Read(key.Item1, key.Item2));
        foreach (var attribute in defaults)
        {
            if (attribute.FormatErrorMessage(name) == message)
            {
                return Word(attribute, label ?? Label(field.Model.GetType(), field.FieldName) ?? name, choice, list, text) ?? message;
            }
        }

        return message;
    }

    /// <summary>A label for a property with no field to give one: its <c>[Display(Name)]</c>, or its name in words.</summary>
    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Reads the attributes DataAnnotations validation itself read to make the message; a property the trimmer took has no message to replace, and the message shows as made.")]
    public static string? Label(Type type, string property) =>
        type.GetProperty(property)?.GetCustomAttribute<DisplayAttribute>()?.GetName() ?? Humanize(property);

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Reads the attributes DataAnnotations validation itself read to make the message; a property the trimmer took has no message to replace, and the message shows as made.")]
    private static (string, ValidationAttribute[], bool) Read(Type type, string property)
    {
        var info = type.GetProperty(property);
        if (info is null)
        {
            return (property, [], false);
        }

        // The name DataAnnotations puts in its messages: [Display(Name)], or the property's name.
        var name = info.GetCustomAttribute<DisplayAttribute>()?.GetName() ?? property;
        // [MinLength] and [MaxLength] count a text's characters or a list's items, each in its own words. An
        // exclusive [Range]'s message says "exclusive", which the library's "between" would lose.
        var text = info.PropertyType == typeof(string);
        var list = !text && typeof(System.Collections.IEnumerable).IsAssignableFrom(info.PropertyType);
        return (name, [.. info.GetCustomAttributes<ValidationAttribute>(true).Where(IsDefault).Where(a => a switch
        {
            MinLengthAttribute or MaxLengthAttribute => text || list,
            RangeAttribute range => !range.MinimumIsExclusive && !range.MaximumIsExclusive,
            _ => true,
        })], list);
    }

    private static bool IsDefault(ValidationAttribute attribute) =>
        attribute.ErrorMessageResourceName is null
        && (attribute.ErrorMessage is null
            // [EmailAddress] and [Url] report their built-in text as ErrorMessage when none is set.
            || attribute is EmailAddressAttribute && attribute.ErrorMessage == new EmailAddressAttribute().ErrorMessage
            || attribute is UrlAttribute && attribute.ErrorMessage == new UrlAttribute().ErrorMessage);

    private static string? Word(ValidationAttribute attribute, string label, bool choice, bool list, IzzyText text) => attribute switch
    {
        RequiredAttribute => Format(choice ? text.ValidationSelect : text.ValidationEnter, Lower(label)),
        // A list that needs one item is a required list: "Select tags."
        MinLengthAttribute { Length: <= 1 } when list => Format(choice ? text.ValidationSelect : text.ValidationEnter, Lower(label)),
        MinLengthAttribute length when list => Format(text.ValidationMinItems, label, length.Length),
        MaxLengthAttribute { Length: > 0 } length when list => Format(text.ValidationMaxItems, label, length.Length),
        MaxLengthAttribute when list => null,
        StringLengthAttribute { MinimumLength: > 0 } length => Format(text.ValidationLengthBetween, label, length.MinimumLength, length.MaximumLength),
        StringLengthAttribute length => Format(text.ValidationMaxLength, label, length.MaximumLength),
        MaxLengthAttribute { Length: > 0 } length => Format(text.ValidationMaxLength, label, length.Length),
        MinLengthAttribute length => Format(text.ValidationMinLength, label, length.Length),
        RangeAttribute range => Format(text.ValidationRange, label, range.Minimum, range.Maximum),
        EmailAddressAttribute => text.ValidationEmail,
        UrlAttribute => text.ValidationUrl,
        PhoneAttribute => Format(text.ValidationPhone, Lower(label)),
        _ => null,
    };

    internal static string Format(string format, params object?[] args) => string.Format(CultureInfo.CurrentCulture, format, args);

    /// <summary>"Order date" becomes "order date" inside a sentence; "URL" and "VAT number" keep their capitals.</summary>
    internal static string Lower(string label) =>
        label.Length > 1 && char.IsUpper(label[0]) && !char.IsUpper(label[1])
            ? char.ToLower(label[0], CultureInfo.CurrentCulture) + label[1..]
            : label;

    /// <summary><c>FirstName</c> becomes <c>First name</c>.</summary>
    internal static string? Humanize(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        var sb = new System.Text.StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (i > 0 && char.IsUpper(c) && !char.IsUpper(name[i - 1]))
            {
                sb.Append(' ').Append(char.ToLowerInvariant(c));
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }
}
