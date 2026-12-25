using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IzzyBlazor.Cli;

/// <summary>What a field is shown and edited as, from its type, its attributes and its name.</summary>
enum FieldKind { Text, LongText, Email, Phone, Url, Integer, Decimal, Money, Bool, Date, DateTime, Time, Enum, Guid }

/// <summary>An enum's member: its name in code and the label people see.</summary>
sealed record EnumValue(string Name, string Label);

/// <summary>
/// A property of the model, as crud shows and edits it.
/// </summary>
/// <param name="Name">The property's name.</param>
/// <param name="Label">From <c>[Display(Name)]</c>, else the name in words: LifetimeValue is "Lifetime value".</param>
/// <param name="ShortLabel">A column's title: <c>[Display(ShortName)]</c>, else the label.</param>
/// <param name="Type">The property's type as written, such as <c>decimal?</c> or <c>CustomerStatus</c>.</param>
/// <param name="Required">Has to have a value: <c>[Required]</c>, <c>required</c>, a value type that isn't nullable, or a reference type that isn't nullable where nullable is on.</param>
/// <param name="ReadOnly">Shown but not edited: no public setter, <c>[Editable(false)]</c> or a value the database makes.</param>
/// <param name="MaxLength">From <c>[StringLength]</c> or <c>[MaxLength]</c>; 0 when there's none.</param>
/// <param name="Values">An enum's members, for its Select; empty otherwise.</param>
sealed record ModelField(string Name, string Label, string ShortLabel, FieldKind Kind, string Type, bool Required, bool ReadOnly, int MaxLength, IReadOnlyList<EnumValue> Values)
{
    /// <summary>An enum's full name, with its namespace and any class it's in (Shop.Models.Ticket.Kind); empty otherwise.</summary>
    public string EnumFullName { get; init; } = "";

    /// <summary>An enum whose value can be several at once ([Flags]).</summary>
    public bool Flags { get; init; }

    /// <summary>The field shown in its place where it's empty: an account's email for its name. Null for any other field.</summary>
    public string? Else { get; init; }

    /// <summary>Its column's name from <c>[Column("…")]</c>; null when it's the property's name.</summary>
    public string? Column { get; init; }

    /// <summary>
    /// Its validation attributes a form's own class can carry as written, such as <c>StringLength(80)</c>: the
    /// DataAnnotations checks whose arguments are plain values. Others are checked on the model itself.
    /// </summary>
    public IReadOnlyList<string> Checks { get; init; } = [];

    public bool Nullable => Type.EndsWith('?');
    public bool Numeric => Kind is FieldKind.Integer or FieldKind.Decimal or FieldKind.Money;
}

/// <summary>A DbContext in the project that has a <c>DbSet</c> of the model.</summary>
sealed record ContextInfo(string Name, string Namespace, string SetName);

/// <summary>The model crud is generated for.</summary>
/// <param name="Name">The class or record's name.</param>
/// <param name="Namespace">Its namespace; empty for the global one.</param>
/// <param name="File">The file it's in, from the app's folder.</param>
/// <param name="Key">The key: <c>[Key]</c>, else Id, else {Model}Id.</param>
/// <param name="KeyGenerated">Whether the database makes the key (a whole number with no <c>[DatabaseGenerated(None)]</c>).</param>
/// <param name="Fields">The other properties crud shows, in the order written.</param>
/// <param name="Skipped">Properties left out, each with why.</param>
/// <param name="Contexts">The DbContexts with a DbSet of it.</param>
/// <param name="Linked">Properties left out because they link to other records: another model, or a list of them.</param>
sealed record ModelInfo(string Name, string Namespace, string File, ModelField Key, bool KeyGenerated,
    IReadOnlyList<ModelField> Fields, IReadOnlyList<string> Skipped, IReadOnlyList<ContextInfo> Contexts, IReadOnlyList<string> Linked)
{
    /// <summary>The links to one record of another model whose key property is one of <see cref="Fields"/>: Order's Customer by its CustomerId.</summary>
    public IReadOnlyList<ModelReference> References { get; init; } = [];

    /// <summary>The links to a list of another model's records: Customer's Orders.</summary>
    public IReadOnlyList<ModelCollection> Collections { get; init; } = [];

    /// <summary>The app's accounts (its ApplicationUser), read only as what another model links to: <see cref="ModelReader.ReadAccount"/>.</summary>
    public bool Account { get; init; }

    /// <summary>Its table's name from <c>[Table("…")]</c>; null when the model has none.</summary>
    public string? Table { get; init; }

    /// <summary>The table's schema from <c>[Table("…", Schema = "…")]</c>; null when it has none.</summary>
    public string? Schema { get; init; }
}

/// <summary>
/// A link to one record of another model, as EF Core reads it: the navigation property (Customer), the model it
/// points at, and the property holding that record's key (CustomerId), from <c>[ForeignKey]</c> on either one, else
/// {Navigation}Id, else {Model}Id.
/// </summary>
sealed record ModelReference(string Navigation, string Target, string Property);

/// <summary>A link to a list of another model's records: the navigation (Orders) and the model of each (Order).</summary>
sealed record ModelCollection(string Navigation, string Target);

/// <summary>
/// Reads a model class from the app's source, with no build: Roslyn's syntax trees, not a compilation, so
/// a project that doesn't build yet can still be read, and only what's written in the app is known. A type
/// from another assembly that isn't one of the kinds below is skipped and named, never guessed.
/// </summary>
static partial class ModelReader
{
    static readonly HashSet<string> Integers = ["int", "long", "short", "byte", "Int32", "Int64", "Int16", "Byte", "uint", "ulong", "ushort"];
    static readonly HashSet<string> Decimals = ["decimal", "double", "float", "Decimal", "Double", "Single"];

    /// <param name="files">The app's C# files: path from the app's folder, and text.</param>
    /// <param name="model">The class name, or a full name with its namespace.</param>
    /// <param name="nullableEnabled">Whether the project turns on nullable reference types.</param>
    public static ModelInfo Read(IReadOnlyList<(string Path, string Text)> files, string model, bool nullableEnabled) =>
        Read(Parse(files), model, nullableEnabled);

    /// <summary>The app's C# files as syntax trees, for reading several models from one parse.</summary>
    public static IReadOnlyList<(string Path, CompilationUnitSyntax Root)> Parse(IReadOnlyList<(string Path, string Text)> files) =>
        [.. files.Select(f => (f.Path, CSharpSyntaxTree.ParseText(f.Text, path: f.Path).GetCompilationUnitRoot()))];

    /// <summary>
    /// The classes and records that could be models: top-level, not abstract, static or generic, not a DbContext, with
    /// a key as <see cref="Read"/> finds one (Id, {Name}Id or [Key], in the class or a base it has in the app). Each
    /// by its full name, with the file and line of its first declaration.
    /// </summary>
    public static IReadOnlyList<(string Name, string FullName, string Path, int Line)> Candidates(IReadOnlyList<(string Path, CompilationUnitSyntax Root)> trees)
    {
        var all = trees.SelectMany(t => t.Root.DescendantNodes().OfType<TypeDeclarationSyntax>().Where(d => d is ClassDeclarationSyntax or RecordDeclarationSyntax).Select(d => (t.Path, Decl: d))).ToList();
        var declared = all.GroupBy(d => d.Decl.Identifier.Text).ToDictionary(g => g.Key, g => g.Select(d => d.Decl).ToList());
        bool HasKey(string name, string model, HashSet<string> seen)
        {
            if (!seen.Add(name) || !declared.TryGetValue(name, out var decls)) return false;
            bool IsKey(string n) => n == "Id" || n == model + "Id";
            if (decls.Any(d => d.Members.OfType<PropertyDeclarationSyntax>().Any(p => IsKey(p.Identifier.Text) || HasAttribute(p.AttributeLists, "Key"))
                || d.ParameterList?.Parameters.Any(p => IsKey(p.Identifier.Text)) == true))
                return true;
            return decls.SelectMany(d => d.BaseList?.Types ?? []).Any(b => HasKey(BaseName(b.Type), model, seen));
        }
        return [.. all
            .Where(d => d.Decl.Parent is not TypeDeclarationSyntax && d.Decl.TypeParameterList is null
                && !d.Decl.Identifier.Text.EndsWith("DbContext", StringComparison.Ordinal)
                && d.Decl.BaseList?.Types.Any(b => BaseName(b.Type).EndsWith("DbContext", StringComparison.Ordinal)) != true)
            .GroupBy(d => (NamespaceOf(d.Decl), d.Decl.Identifier.Text))
            // Abstract or static in any of its parts.
            .Where(g => !g.Any(d => d.Decl.Modifiers.Any(m => m.Kind() is SyntaxKind.AbstractKeyword or SyntaxKind.StaticKeyword)))
            .Where(g => HasKey(g.Key.Item2, g.Key.Item2, []))
            .Select(g => g.OrderBy(d => d.Path, StringComparer.Ordinal).First())
            .Select(d => (d.Decl.Identifier.Text, FullName(d.Decl), d.Path, d.Decl.Identifier.GetLocation().GetLineSpan().StartLinePosition.Line + 1))
            .OrderBy(c => c.Item1, StringComparer.Ordinal).ThenBy(c => c.Item2, StringComparer.Ordinal)];
    }

    public static ModelInfo Read(IReadOnlyList<(string Path, CompilationUnitSyntax Root)> trees, string model, bool nullableEnabled)
    {
        var simple = model.Contains('.') ? model[(model.LastIndexOf('.') + 1)..] : model;
        var wantedNamespace = model.Contains('.') ? model[..model.LastIndexOf('.')] : null;

        var declarations = trees
            .SelectMany(t => t.Root.DescendantNodes().OfType<TypeDeclarationSyntax>().Where(d => d is ClassDeclarationSyntax or RecordDeclarationSyntax).Select(d => (t.Path, Decl: d)))
            .Where(d => d.Decl.Identifier.Text == simple && d.Decl.Parent is not TypeDeclarationSyntax)
            .Where(d => wantedNamespace is null || NamespaceOf(d.Decl) == wantedNamespace)
            .ToList();
        if (declarations.Count == 0)
            throw new UsageException($"No class or record named {model} in the project. Give the model's name as it's declared, such as izzy add crud Customer.");
        var byNamespace = declarations.GroupBy(d => NamespaceOf(d.Decl)).ToList();
        if (byNamespace.Count > 1)
            throw new UsageException($"More than one {simple}: {string.Join(", ", byNamespace.Select(g => (g.Key.Length > 0 ? g.Key + "." : "") + simple))}. Give the full name.");
        var parts = byNamespace[0].ToList();
        var ns = byNamespace[0].Key;

        var allEnums = trees.SelectMany(t => t.Root.DescendantNodes().OfType<EnumDeclarationSyntax>())
            .GroupBy(e => e.Identifier.Text).ToDictionary(g => g.Key, g => g.ToList());
        var classes = trees.SelectMany(t => t.Root.DescendantNodes().OfType<TypeDeclarationSyntax>()).Select(d => d.Identifier.Text).ToHashSet();

        var fields = new List<ModelField>();
        var skipped = new List<string>();
        var linked = new List<string>();
        // The type each linked property names: one model, or a list of them.
        var links = new List<(PropertyDeclarationSyntax Property, string Target, bool List)>();
        ModelField? key = null;
        var keyGenerated = false;
        // Its base classes in the app come first (an Entity with the Id), as their properties come first at run time.
        var declared = trees.SelectMany(t => t.Root.DescendantNodes().OfType<TypeDeclarationSyntax>()).GroupBy(d => d.Identifier.Text).ToDictionary(g => g.Key, g => g.ToList());
        // A generic base (Entity<TKey> under Entity<int>) has its type parameters replaced by the arguments given.
        var chain = new List<TypeDeclarationSyntax>();
        var typeArguments = new Dictionary<TypeDeclarationSyntax, Dictionary<string, TypeSyntax>>();
        var seen = new HashSet<string> { simple };
        var levelArguments = new Dictionary<string, TypeSyntax>();
        for (var level = parts.Select(p => p.Decl).ToList(); level.Count > 0;)
        {
            chain.InsertRange(0, level);
            foreach (var d in level) typeArguments[d] = levelArguments;
            var baseType = level.SelectMany(d => d.BaseList?.Types ?? []).Select(b => b.Type)
                .FirstOrDefault(t => declared.TryGetValue(BaseName(t), out var ds) && ds.Any(d => d is ClassDeclarationSyntax or RecordDeclarationSyntax));
            if (baseType is null || !seen.Add(BaseName(baseType))) break;
            var current = levelArguments;
            level = declared[BaseName(baseType)].Where(d => d is ClassDeclarationSyntax or RecordDeclarationSyntax).ToList();
            levelArguments = [];
            if (baseType is GenericNameSyntax generic && level.FirstOrDefault(d => d.TypeParameterList is not null) is { TypeParameterList: { } parameters })
                for (var i = 0; i < Math.Min(parameters.Parameters.Count, generic.TypeArgumentList.Arguments.Count); i++)
                {
                    var argument = generic.TypeArgumentList.Arguments[i];
                    levelArguments[parameters.Parameters[i].Identifier.Text] =
                        argument is IdentifierNameSyntax id && current.TryGetValue(id.Identifier.Text, out var outer) ? outer : argument;
                }
        }
        TypeSyntax TypeOf(PropertyDeclarationSyntax p)
        {
            var map = p.Parent is TypeDeclarationSyntax owner && typeArguments.TryGetValue(owner, out var m) ? m : [];
            return p.Type switch
            {
                IdentifierNameSyntax id when map.TryGetValue(id.Identifier.Text, out var t) => t,
                NullableTypeSyntax { ElementType: IdentifierNameSyntax id } when map.TryGetValue(id.Identifier.Text, out var t) => SyntaxFactory.NullableType(t),
                _ => p.Type,
            };
        }
        // The enum a property names: one declared in the model or its bases, else the one whose full name ends as
        // written (Models.Level), else one in the model's namespace, else the only one.
        EnumDeclarationSyntax? EnumFor(TypeSyntax type)
        {
            if (!allEnums.TryGetValue(LastName(type), out var candidates)) return null;
            var written = type.ToString().TrimEnd('?');
            return candidates.FirstOrDefault(e => e.Parent is TypeDeclarationSyntax t && chain.Contains(t))
                ?? (written.Contains('.') ? candidates.FirstOrDefault(e => FullName(e) == written || FullName(e).EndsWith("." + written, StringComparison.Ordinal)) : null)
                ?? candidates.FirstOrDefault(e => NamespaceOf(e) == ns)
                ?? candidates[0];
        }
        var properties = chain.SelectMany(d => d.Members.OfType<PropertyDeclarationSyntax>())
            .Where(p => p.Modifiers.Any(SyntaxKind.PublicKeyword) && !p.Modifiers.Any(SyntaxKind.StaticKeyword))
            // An override or new in the model replaces the base's.
            .Reverse().DistinctBy(p => p.Identifier.Text).Reverse()
            .ToList();
        if (parts.Any(p => HasAttribute(p.Decl.AttributeLists, "Keyless")))
            throw new UsageException($"{simple} is [Keyless], so its records have no address for a detail or edit page.");
        if (parts.Select(p => Attribute(p.Decl.AttributeLists, "PrimaryKey")).FirstOrDefault(a => a is not null) is { } primaryKey && primaryKey.ArgumentList?.Arguments.Count > 1)
            throw new UsageException($"{simple} has a key of more than one property ({primaryKey.ArgumentList}): crud's pages need one key, such as an Id.");
        // A positional record (or a class with a primary constructor) can't be made empty.
        var positional = parts.SelectMany(p => p.Decl.ParameterList?.Parameters ?? []).ToList();

        // The pages make a new one with new() and let the form fill it in, as Blazor's form binding does.
        var constructors = parts.SelectMany(p => p.Decl.Members.OfType<ConstructorDeclarationSyntax>()).Where(c => !c.Modifiers.Any(SyntaxKind.StaticKeyword)).ToList();
        // A primary constructor's parameters must be given by every other constructor (CS8862), so new() can't be added.
        if (positional.Count > 0)
            throw new UsageException($"{simple} takes its values in its declaration ({string.Join(", ", positional.Select(p => p.Identifier.Text))}), so it can't be made empty, and crud's form makes one empty and fills it in. Declare them as properties with set accessors in its body instead (public string Name {{ get; set; }} = \"\";).");
        if (constructors.Count > 0 &&!constructors.Any(c => c.ParameterList.Parameters.Count == 0 && c.Modifiers.Any(SyntaxKind.PublicKeyword)))
            throw new UsageException($"{simple} has no public constructor without parameters, which crud's form needs to make one: add public {simple}() {{ }}, or give crud a class with settable properties.");
        // The edit page changes the saved one: an init-only property can't be set after it's made.
        if (properties.FirstOrDefault(p => p.AccessorList?.Accessors.Any(a => a.IsKind(SyntaxKind.InitAccessorDeclaration) && !a.Modifiers.Any()) == true) is { } initOnly)
            throw new UsageException($"{simple}.{initOnly.Identifier.Text} is init-only, and crud's edit page changes a saved {simple}: give its properties set accessors (a record can have them too).");
        if (properties.FirstOrDefault(p => p.Modifiers.Any(SyntaxKind.RequiredKeyword)) is { } requiredMember)
            throw new UsageException($"{simple}.{requiredMember.Identifier.Text} is a required member, so new {simple}() needs it set, and crud's form makes one empty and fills it in. Use [Required] instead of the required keyword.");

        var keys = properties.Where(p => HasAttribute(p.AttributeLists, "Key")).Select(p => p.Identifier.Text).ToList();
        if (keys.Count > 1)
            throw new UsageException($"{simple} has a key of more than one property ({string.Join(", ", keys)}): crud's pages need one key, such as an Id.");
        string? keyName = keys.FirstOrDefault();
        var names = properties.Select(p => p.Identifier.Text).Concat(positional.Select(p => p.Identifier.Text)).ToList();
        keyName ??= names.FirstOrDefault(n => n == "Id") ?? names.FirstOrDefault(n => n == simple + "Id");

        foreach (var p in properties)
        {
            var name = p.Identifier.Text;
            var attributes = p.AttributeLists;
            if (HasAttribute(attributes, "ScaffoldColumn") && AttributeArgument(attributes, "ScaffoldColumn") is "false")
            {
                skipped.Add($"{name}: [ScaffoldColumn(false)]");
                continue;
            }
            if (HasAttribute(attributes, "NotMapped"))
            {
                skipped.Add($"{name}: [NotMapped]");
                continue;
            }
            // Worked out from other properties (FullName => First + " " + Last): nothing to store, search or sort.
            if (p.ExpressionBody is not null || p.AccessorList?.Accessors.Any(a => a.Body is not null || a.ExpressionBody is not null) == true)
            {
                skipped.Add($"{name}: worked out from other properties, not stored");
                continue;
            }
            var setter = p.AccessorList?.Accessors.FirstOrDefault(a => a.Kind() is SyntaxKind.SetAccessorDeclaration or SyntaxKind.InitAccessorDeclaration);
            var writable = setter is not null && !setter.Modifiers.Any(m => m.Kind() is SyntaxKind.PrivateKeyword or SyntaxKind.ProtectedKeyword or SyntaxKind.InternalKeyword);
            var field = Field(name, TypeOf(p), attributes, writable, p.Modifiers.Any(SyntaxKind.RequiredKeyword), EnumFor, classes, NullableAt(p, nullableEnabled), out var why);
            if (field is null && why is null)
            {
                linked.Add(name);
                var linkType = TypeOf(p) is NullableTypeSyntax wrapped ? wrapped.ElementType : TypeOf(p);
                links.Add(linkType switch
                {
                    ArrayTypeSyntax array => (p, LastName(array.ElementType), true),
                    GenericNameSyntax generic => (p, LastName(generic.TypeArgumentList.Arguments.Last()), true),
                    _ => (p, LastName(linkType), false),
                });
                continue;
            }
            if (field is null)
            {
                skipped.Add($"{name}: {why}");
                continue;
            }
            if (Literal(AttributeArgument(attributes, "Column")) is { } column) field = field with { Column = column };
            field = field with { Checks = Checks(attributes) };
            if (name == keyName)
            {
                key = field;
                var generated = AttributeArgument(attributes, "DatabaseGenerated");
                // EF makes whole-number and Guid keys unless told not to.
                keyGenerated = generated is null ? field.Kind is FieldKind.Integer or FieldKind.Guid : !generated.EndsWith("None", StringComparison.Ordinal);
                continue;
            }
            fields.Add(field);
        }
        if (key is null)
            throw new UsageException(keyName is not null && skipped.FirstOrDefault(s => s.StartsWith(keyName + ":", StringComparison.Ordinal)) is { } skippedKey
                ? $"{simple}'s key {skippedKey}."
                : $"{simple} has no key: add an Id property (or {simple}Id, or mark one [Key]), so each record has an address.");
        // The kinds a Blazor route carries: {Id:int}, {Id:long}, {Id:guid} and text.
        var keyType = key.Type.TrimEnd('?') switch
        {
            "Int32" or "System.Int32" => "int",
            "Int64" or "System.Int64" => "long",
            "System.Guid" => "Guid",
            "String" or "System.String" => "string",
            var t => t,
        };
        if (keyType is not ("int" or "long" or "Guid" or "string"))
            throw new UsageException($"{simple}'s key {key.Name} is a {key.Type}: crud's addresses carry an int, long, Guid or string key.");
        key = key with { Type = keyType };
        if (fields.Count == 0)
            throw new UsageException($"{simple} has no properties crud can show besides its key.");

        var contexts = trees.SelectMany(t => t.Root.DescendantNodes().OfType<ClassDeclarationSyntax>())
            .Where(c => c.BaseList?.Types.Any(b => Regex.IsMatch(BaseName(b.Type), @"DbContext$")) == true || c.Identifier.Text.EndsWith("DbContext", StringComparison.Ordinal))
            .Select(c => (Class: c, Set: c.Members.OfType<PropertyDeclarationSyntax>().FirstOrDefault(p =>
                p.Type is GenericNameSyntax { Identifier.Text: "DbSet" } g && g.TypeArgumentList.Arguments.Count == 1 && LastName(g.TypeArgumentList.Arguments[0]) == simple)))
            .Where(c => c.Set is not null)
            .Select(c => new ContextInfo(c.Class.Identifier.Text, NamespaceOf(c.Class), c.Set!.Identifier.Text))
            .DistinctBy(c => (c.Namespace, c.Name))
            .ToList();

        // A link's key property, as EF Core finds it: [ForeignKey] on the navigation (naming the property) or on the
        // property (naming the navigation), else {Navigation}Id, else {Model}Id. Only one crud shows, never the key.
        var references = new List<ModelReference>();
        foreach (var (property, target, _) in links.Where(l => !l.List))
        {
            var navigation = property.Identifier.Text;
            var named = ForeignKeyName(property.AttributeLists)
                ?? properties.FirstOrDefault(o => ForeignKeyName(o.AttributeLists) == navigation)?.Identifier.Text;
            var fk = named is not null ? fields.FirstOrDefault(f => f.Name == named)
                : fields.FirstOrDefault(f => f.Name == navigation + "Id") ?? fields.FirstOrDefault(f => f.Name == target + "Id");
            if (fk is not null && fk.Kind is FieldKind.Integer or FieldKind.Guid or FieldKind.Text && references.All(r => r.Property != fk.Name))
                references.Add(new ModelReference(navigation, target, fk.Name));
        }
        var table = parts.Select(p => Attribute(p.Decl.AttributeLists, "Table")).FirstOrDefault(a => a is not null);
        return new ModelInfo(simple, ns, parts[0].Path, key, keyGenerated, fields, skipped, contexts, linked)
        {
            References = references,
            Collections = [.. links.Where(l => l.List).Select(l => new ModelCollection(l.Property.Identifier.Text, l.Target))],
            Table = Literal(table?.ArgumentList?.Arguments.FirstOrDefault(a => a.NameEquals is null && a.NameColon is null)?.Expression.ToString()),
            Schema = Literal(table?.ArgumentList?.Arguments.FirstOrDefault(a => a.NameEquals?.Name.Identifier.Text == "Schema")?.Expression.ToString()),
        };
    }

    /// <summary>
    /// The app's account class (ApplicationUser : IdentityUser), as a link to it is shown: by its name where it has a Name,
    /// DisplayName or FullName, and its email where that's empty. Its key and email are Identity's, which the app's source
    /// doesn't have. Null when the class isn't one. For links only: accounts themselves are the Users pages'.
    /// </summary>
    public static ModelInfo? ReadAccount(IReadOnlyList<(string Path, CompilationUnitSyntax Root)> trees, string name)
    {
        var classes = trees.SelectMany(t => t.Root.DescendantNodes().OfType<ClassDeclarationSyntax>().Select(c => (t.Path, Class: c))).ToList();
        var parts = classes.Where(c => c.Class.Identifier.Text == name && c.Class.Parent is not TypeDeclarationSyntax).ToList();
        var identity = parts.SelectMany(c => c.Class.BaseList?.Types ?? []).Select(b => b.Type).FirstOrDefault(t => BaseName(t) == "IdentityUser");
        if (identity is null) return null;
        var keyType = identity is GenericNameSyntax { TypeArgumentList.Arguments: [var argument] } ? LastName(argument) : "string";
        var kind = keyType switch { "string" or "String" => FieldKind.Text, "Guid" => FieldKind.Guid, _ => FieldKind.Integer };
        static ModelField Text(string field, string type) => new(field, Words(field), Words(field), FieldKind.Text, type, false, false, 0, []);
        var own = parts.SelectMany(c => c.Class.Members.OfType<PropertyDeclarationSyntax>())
            .Where(p => p.Modifiers.Any(SyntaxKind.PublicKeyword) && p.ExpressionBody is null && !HasAttribute(p.AttributeLists, "NotMapped") && LastName(p.Type) is "string" or "String")
            .Select(p => Text(p.Identifier.Text, p.Type.ToString())).ToList();
        var named = new[] { "Name", "DisplayName", "FullName" }.Select(n => own.FirstOrDefault(f => f.Name == n)).FirstOrDefault(f => f is not null);
        var email = Text("Email", "string?");
        List<ModelField> fields = named is null ? [email, .. own] : [named with { Else = "Email" }, email, .. own.Where(f => f != named)];
        // IdentityDbContext<ApplicationUser> has their DbSet, Users.
        var contexts = classes.Where(c => c.Class.BaseList?.Types.Any(b => b.Type is GenericNameSyntax { Identifier.Text: "IdentityDbContext" or "IdentityUserContext" } g
                && LastName(g.TypeArgumentList.Arguments[0]) == name) == true)
            .Select(c => new ContextInfo(c.Class.Identifier.Text, NamespaceOf(c.Class), "Users")).DistinctBy(c => (c.Namespace, c.Name)).ToList();
        return new ModelInfo(name, NamespaceOf(parts[0].Class), parts[0].Path, new("Id", "ID", "ID", kind, keyType, true, true, 0, []), false, fields, [], contexts, []) { Account = true };
    }

    // A string literal's text ("Customers" is Customers); null for anything else, such as a constant's name.
    // A string literal's value as the compiler reads it: "a\"b", @"a\b" and """a"b""" too.
    static string? Literal(string? written) => written is { Length: >= 2 }
        && SyntaxFactory.ParseExpression(written) is LiteralExpressionSyntax { RawKind: (int)SyntaxKind.StringLiteralExpression } literal
        && !literal.ContainsDiagnostics ? literal.Token.ValueText : null;

    // [ForeignKey("CustomerId")] or [ForeignKey(nameof(CustomerId))]: the name it gives.
    static string? ForeignKeyName(SyntaxList<AttributeListSyntax> lists) => AttributeArgument(lists, "ForeignKey") switch
    {
        null => null,
        var text when text.StartsWith("nameof(", StringComparison.Ordinal) => text[7..^1].Split('.')[^1].Trim(),
        var text => text.Trim('"').Split(',')[0].Trim(),
    };

    static ModelField? Field(string name, TypeSyntax type, SyntaxList<AttributeListSyntax> attributes, bool writable, bool required,
        Func<TypeSyntax, EnumDeclarationSyntax?> enumFor, HashSet<string> classes, bool nullableEnabled, out string? why)
    {
        // why is null for a property that links to other records: the run names them together.
        why = "";
        var nullable = type is NullableTypeSyntax;
        var inner = type is NullableTypeSyntax n ? n.ElementType : type;
        var typeName = LastName(inner);
        var written = type.ToString();

        if (inner is GenericNameSyntax { Identifier.Text: "Nullable" } wrapped)
        {
            nullable = true;
            inner = wrapped.TypeArgumentList.Arguments[0];
            typeName = LastName(inner);
            written = inner + "?";
        }
        if (inner is ArrayTypeSyntax { ElementType: PredefinedTypeSyntax { Keyword.Text: "byte" } })
        {
            why = "binary data (a file or a row version)";
            return null;
        }
        if (inner is GenericNameSyntax or ArrayTypeSyntax)
        {
            var item = inner is ArrayTypeSyntax array ? array.ElementType : ((GenericNameSyntax)inner).TypeArgumentList.Arguments.LastOrDefault();
            why = item is not null && classes.Contains(LastName(item)) ? null : "a list, which crud's pages don't show";
            return null;
        }

        var dataType = AttributeArgument(attributes, "DataType") is { } dt ? dt[(dt.LastIndexOf('.') + 1)..] : null;
        FieldKind? kind = typeName switch
        {
            "string" or "String" =>
                dataType == "MultilineText" ? FieldKind.LongText
                : dataType == "EmailAddress" || HasAttribute(attributes, "EmailAddress") || name.EndsWith("Email", StringComparison.Ordinal) ? FieldKind.Email
                : dataType == "PhoneNumber" || HasAttribute(attributes, "Phone") || name.EndsWith("Phone", StringComparison.Ordinal) ? FieldKind.Phone
                : dataType == "Url" || HasAttribute(attributes, "Url") || name.EndsWith("Url", StringComparison.Ordinal) || name == "Website" ? FieldKind.Url
                : MaxLength(attributes) > 500 ? FieldKind.LongText
                : name is "Description" or "Notes" or "Body" or "Comments" ? FieldKind.LongText
                : FieldKind.Text,
            _ when Integers.Contains(typeName) => FieldKind.Integer,
            // Money when it says so, or a decimal named like money; a double is a measurement.
            _ when Decimals.Contains(typeName) =>
                dataType == "Currency" || typeName is "decimal" or "Decimal" && Regex.IsMatch(name, "(Price|Total|Amount|Cost|Revenue|Balance|Fee|Salary|Subtotal|Tax)$") ? FieldKind.Money : FieldKind.Decimal,
            "bool" or "Boolean" => FieldKind.Bool,
            "DateOnly" => FieldKind.Date,
            "DateTime" or "DateTimeOffset" => dataType == "Date" ? FieldKind.Date : FieldKind.DateTime,
            "TimeOnly" => FieldKind.Time,
            "Guid" => FieldKind.Guid,
            _ when enumFor(inner) is not null => FieldKind.Enum,
            _ => null,
        };
        if (kind is null)
        {
            why = classes.Contains(typeName) ? null : $"its type {typeName} isn't one crud knows";
            return null;
        }

        var isReference = kind is FieldKind.Text or FieldKind.LongText or FieldKind.Email or FieldKind.Phone or FieldKind.Url;
        var isRequired = HasAttribute(attributes, "Required") || required
            || kind == FieldKind.Bool
            || (!nullable && (!isReference || nullableEnabled));
        var generated = AttributeArgument(attributes, "DatabaseGenerated");
        var readOnly = !writable
            || AttributeArgument(attributes, "Editable") is "false"
            || generated is not null && !generated.EndsWith("None", StringComparison.Ordinal);
        var declaration = kind == FieldKind.Enum ? enumFor(inner)! : null;
        var values = declaration is not null
            ? declaration.Members.Select(m => new EnumValue(m.Identifier.Text, DisplayName(m.AttributeLists) ?? Words(m.Identifier.Text))).ToList()
            : [];
        var label = DisplayName(attributes) ?? Words(name);
        return new ModelField(name, label, DisplayName(attributes, "ShortName") ?? label, kind.Value, written, isRequired, readOnly, MaxLength(attributes), values)
        {
            EnumFullName = declaration is null ? "" : FullName(declaration),
            Flags = declaration is not null && declaration.AttributeLists.SelectMany(l => l.Attributes).Any(a => a.Name.ToString().Split('.')[^1] is "Flags" or "FlagsAttribute"),
        };
    }

    // Whether nullable reference types are on where the property is: the last #nullable before it in its file
    // (enable, or disable; restore goes back to the project's), else the project's setting.
    static bool NullableAt(SyntaxNode node, bool project)
    {
        var directive = node.SyntaxTree.GetRoot().DescendantTrivia()
            .Where(t => t.IsKind(SyntaxKind.NullableDirectiveTrivia) && t.SpanStart < node.SpanStart)
            .Select(t => (NullableDirectiveTriviaSyntax)t.GetStructure()!)
            .LastOrDefault(d => d.TargetToken.IsKind(SyntaxKind.None) || d.TargetToken.IsKind(SyntaxKind.AnnotationsKeyword));
        return directive?.SettingToken.Kind() switch
        {
            SyntaxKind.EnableKeyword => true,
            SyntaxKind.DisableKeyword => false,
            _ => project,
        };
    }

    /// <summary>
    /// A name in words, first word capitalized: LifetimeValue is "Lifetime value", PostalCode "Postal code", URL
    /// and Q1 stay, and a common acronym written as a word reads as one: Vip is "VIP", WebsiteUrl "Website URL".
    /// The library names an enum's values by the same rules (EnumNames.Words): keep the two in step.
    /// </summary>
    public static string Words(string name)
    {
        var words = Regex.Matches(name, @"[A-Z]+(?![a-z])\d*|[A-Z]?[a-z]+|\d+").Select(m => m.Value).ToList();
        if (words.Count == 0) return name;
        return string.Join(' ', words.Select((w, i) => Acronyms.Contains(w) ? w.ToUpperInvariant() : i == 0 || !w.Any(char.IsLower) ? w : w.ToLowerInvariant()));
    }

    // Acronyms a property name writes as a word (Vip, Url), never words in their own right.
    static readonly HashSet<string> Acronyms = new(StringComparer.OrdinalIgnoreCase)
    {
        "Id", "Vip", "Url", "Uri", "Api", "Sku", "Vat", "Iban", "Bic", "Ssn", "Ein", "Html", "Json", "Xml", "Csv", "Pdf", "Sms", "Ip", "Gps", "Faq", "Ceo", "Cto", "Cfo",
    };

    // [Display(Name = "...")], or with ShortName, the shorter name grids use for a column.
    static string? DisplayName(SyntaxList<AttributeListSyntax> lists, string property = "Name") =>
        Attribute(lists, "Display")?.ArgumentList?.Arguments
            .FirstOrDefault(a => a.NameEquals?.Name.Identifier.Text == property)?.Expression is LiteralExpressionSyntax { } literal
            ? Safe(literal.Token.ValueText) : null;

    // A label goes into C# strings, Razor attributes and Razor text: quotes, backslashes, braces and @ would end
    // or open one, and < or & would start a tag or an entity.
    internal static string Safe(string text) => text.Replace('"', '\'').Replace('\\', '/').Replace('{', '(').Replace('}', ')').Replace("@", " at ")
        .Replace('<', '\u2039').Replace('>', '\u203A').Replace("&", "and");

    static int MaxLength(SyntaxList<AttributeListSyntax> lists) =>
        (AttributeArgument(lists, "StringLength") ?? AttributeArgument(lists, "MaxLength")) is { } text && int.TryParse(text, out var n) ? n : 0;

    // The DataAnnotations checks a form's class takes from the model, so the form's fields read their limits from
    // it (a text field's maxlength, a number's range) and the form checks them as people fill it in.
    static readonly HashSet<string> FormChecks = ["Required", "StringLength", "MaxLength", "MinLength", "Length", "Range", "RegularExpression",
        "EmailAddress", "Phone", "Url", "CreditCard", "AllowedValues", "DeniedValues", "Base64String"];

    static List<string> Checks(SyntaxList<AttributeListSyntax> lists) =>
        [.. lists.SelectMany(l => l.Attributes)
            .Select(a => (Name: LastName(a.Name) is var n && n.EndsWith("Attribute", StringComparison.Ordinal) ? n[..^"Attribute".Length] : n, Attribute: a))
            .Where(a => FormChecks.Contains(a.Name) && (a.Attribute.ArgumentList?.Arguments.All(x => PlainValue(x.Expression)) ?? true))
            .Select(a => a.Name + (a.Attribute.ArgumentList is { } arguments ? arguments.ToString() : ""))];

    // A value that means the same anywhere: a literal, a negative one, or typeof a built-in type. A constant or an
    // enum would need the model's namespaces.
    static bool PlainValue(ExpressionSyntax e) => e switch
    {
        LiteralExpressionSyntax => true,
        PrefixUnaryExpressionSyntax { Operand: LiteralExpressionSyntax } => true,
        TypeOfExpressionSyntax { Type: PredefinedTypeSyntax } => true,
        _ => false,
    };

    static bool HasAttribute(SyntaxList<AttributeListSyntax> lists, string name) => Attribute(lists, name) is not null;

    static AttributeSyntax? Attribute(SyntaxList<AttributeListSyntax> lists, string name) =>
        lists.SelectMany(l => l.Attributes).FirstOrDefault(a => LastName(a.Name) is var n && (n == name || n == name + "Attribute"));

    /// <summary>The attribute's first positional argument as written, such as <c>DataType.EmailAddress</c> or <c>50</c>.</summary>
    static string? AttributeArgument(SyntaxList<AttributeListSyntax> lists, string name) =>
        Attribute(lists, name)?.ArgumentList?.Arguments.FirstOrDefault(a => a.NameEquals is null && a.NameColon is null)?.Expression.ToString();

    static string LastName(SyntaxNode node) => node switch
    {
        QualifiedNameSyntax q => q.Right.Identifier.Text,
        AliasQualifiedNameSyntax a => a.Name.Identifier.Text,
        SimpleNameSyntax s => s.Identifier.Text,
        PredefinedTypeSyntax p => p.Keyword.Text,
        NullableTypeSyntax n => LastName(n.ElementType),
        _ => node.ToString(),
    };

    static string BaseName(TypeSyntax type) => LastName(type is GenericNameSyntax g ? g : type);

    // A type's name with its namespace and the types it's declared in: Shop.Models.Ticket.Kind.
    static string FullName(BaseTypeDeclarationSyntax type)
    {
        var names = new List<string> { type.Identifier.Text };
        for (var parent = type.Parent; parent is TypeDeclarationSyntax outer; parent = parent.Parent) names.Insert(0, outer.Identifier.Text);
        return (NamespaceOf(type) is { Length: > 0 } space ? space + "." : "") + string.Join('.', names);
    }

    static string NamespaceOf(SyntaxNode node)
    {
        var names = new List<string>();
        for (var parent = node.Parent; parent is not null; parent = parent.Parent)
            if (parent is BaseNamespaceDeclarationSyntax ns) names.Insert(0, ns.Name.ToString());
        return string.Join('.', names);
    }
}
