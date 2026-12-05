using System.Text.RegularExpressions;
using IzzyBlazor.Generation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace IzzyBlazor.Cli;

// izzy policy set, remove and rename, where each policy is used, and the roles the app gives.
static partial class AppPolicies
{
    // ---------------------------------------------------------------- Where a policy is used

    /// <summary>
    /// A place the app names a policy: its name's offset and length (Policies.Admin's Admin, or "Admin" in
    /// Policy="Admin"), its line and column, and what it is: page for a page's @attribute [Authorize…] (with the
    /// page's route), part for anything else (a nav link, an AuthorizeView, a check in code).
    /// </summary>
    public sealed record Use(string Path, int Offset, int Length, int Line, int Column, string Kind, string? Route, string Text, bool Literal);

    /// <summary>Where the app names the policy, outside its policies file and outside comments.</summary>
    public static List<Use> Uses(State state, Policy policy) => Uses(state, [policy])[policy.Name];

    /// <summary>Each policy's uses, the app's files read once.</summary>
    public static Dictionary<string, List<Use>> Uses(State state, IReadOnlyList<Policy> policies)
    {
        var uses = policies.ToDictionary(p => p.Name, _ => new List<Use>(), StringComparer.Ordinal);
        if (policies.Count == 0 || state.Project.Directory is not { } root || !Directory.Exists(root)) return uses;
        var patterns = policies.Select(p => (p, Constant: new Regex($@"\bPolicies\s*\.\s*(?<n>{Regex.Escape(p.Name)})\b(?!\s*\.\s*\w)"),
            // A value written out: [Authorize(Policy = "Admin")], Policy="Admin".
            Literal: new Regex($@"\bPolicy\s*=\s*""(?<n>{Regex.Escape(p.Value)})"""))).ToList();
        foreach (var path in ReleaseChanges.Files(root).Where(f => !f.EndsWith(".css", StringComparison.OrdinalIgnoreCase) && f != state.Path))
        {
            var text = state.Project.ReadFile(path);
            if (string.IsNullOrEmpty(text) || !text.Contains("Polic", StringComparison.Ordinal)) continue;
            var route = path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase)
                && Regex.Match(text, @"^[ \t]*@page\s+""(?<r>[^""]*)""", RegexOptions.Multiline) is { Success: true } r ? r.Groups["r"].Value : null;
            foreach (var (p, constant, literal) in patterns)
                foreach (var (m, isLiteral) in constant.Matches(text).Select(m => (m, false)).Concat(literal.Matches(text).Select(m => (m, true))))
                {
                    var name = m.Groups["n"];
                    var lineStart = text.LastIndexOf('\n', Math.Max(0, name.Index - 1)) + 1;
                    var lineEnd = text.IndexOf('\n', name.Index);
                    var line = text[lineStart..(lineEnd < 0 ? text.Length : lineEnd)].TrimEnd('\r');
                    if (Commented(text, lineStart, name.Index)) continue;
                    var page = route is not null && Regex.IsMatch(line, @"^[ \t]*@attribute\s+\[");
                    uses[p.Name].Add(new Use(path, name.Index, name.Length, text[..lineStart].Count(c => c == '\n') + 1, name.Index - lineStart + 1,
                        page ? "page" : "part", page ? route : null, line.Trim(), isLiteral));
                }
        }
        foreach (var list in uses.Values) list.Sort((a, b) => a.Path == b.Path ? a.Offset.CompareTo(b.Offset) : string.CompareOrdinal(a.Path, b.Path));
        return uses;
    }

    // Inside a comment: // or /// before it on its line, or an open /* or @* before it.
    static bool Commented(string text, int lineStart, int at)
    {
        var before = text[lineStart..at];
        if (Regex.IsMatch(before, @"(^|[^:""])//") || Regex.IsMatch(before, @"^\s*\*")) return true;
        foreach (var (open, close) in new[] { ("/*", "*/"), ("@*", "*@") })
        {
            var o = text.LastIndexOf(open, at, StringComparison.Ordinal);
            if (o >= 0 && text.IndexOf(close, o + 2, StringComparison.Ordinal) is var c && (c < 0 || c > at)) return true;
        }
        return false;
    }

    /// <summary>izzy policy remove refused: the app still names the policy, at these places.</summary>
    public sealed class InUseException(string message, IReadOnlyList<Use> uses) : Exception(message)
    {
        public IReadOnlyList<Use> Uses { get; } = uses;
    }

    // ---------------------------------------------------------------- The roles the app gives

    /// <summary>
    /// The roles izzy user set --role takes: Security/Roles.cs's when the app has the Users page (source "roles"),
    /// else the roles its policies ask for (source "policies"), in the order they're written.
    /// </summary>
    public static List<(string Name, string Source, string Path)> KnownRoles(State state)
    {
        var rolesPath = AppUsers.RolesPath(state.Path);
        if (state.Project.ReadFile(rolesPath) is { } rolesFile)
            return [.. AppUsers.RoleConstants(rolesFile).Values.Distinct(StringComparer.Ordinal).Select(r => (r, "roles", rolesPath))];
        if (state.RoleConstants.Count > 0)
            return [.. state.RoleConstants.Values.Distinct(StringComparer.Ordinal).Select(r => (r, "roles", state.Path))];
        return [.. state.Policies.SelectMany(p => p.Roles).Distinct(StringComparer.Ordinal).Select(r => (r, "policies", state.Path))];
    }

    // ---------------------------------------------------------------- izzy policy set

    /// <summary>
    /// A policy's rule replaced (any of <paramref name="roles"/>, <paramref name="authenticated"/> and
    /// <paramref name="claims"/> given is the whole new rule), and its description. What the new rule needs, as
    /// policy add has it: Identity's roles, the Users page's roles, every claim passed to the browser.
    /// </summary>
    public static Change Set(State state, Auth.State auth, string name, List<string>? roles, bool? authenticated, List<(string Type, string? Value)>? claims, string? summary)
    {
        var project = state.Project;
        var policy = state.Find(name) ?? throw Unknown(state, name);
        name = policy.Name;
        if (name.Contains('.') || state.Permissions)
            throw new UsageException($"{name} is a permission: who has it is ticked on the Roles page (/{AppRoles.Route}), and Admin has them all. izzy policy set changes a policy with a rule of its own.");
        var ruleGiven = roles is not null || authenticated is not null || claims is not null;
        if (!ruleGiven && summary is null)
            throw new UsageException($"Say what to change: --role <Role> (once per role), --authenticated true|false, --claim <type>[=<value>] (together they're {name}'s whole new rule) or --description <text>.");
        roles = roles is null ? ruleGiven ? [] : [.. policy.Roles] : [.. roles.Distinct(StringComparer.Ordinal)];
        var isAuthenticated = authenticated ?? (!ruleGiven && policy.Authenticated);
        var claimRules = claims is null
            ? ruleGiven ? [] : policy.Claims
            : claims.GroupBy(c => c.Type, StringComparer.Ordinal)
                .Select(g => (Type: g.Key, Values: g.Any(c => c.Value is null) ? new List<string>() : g.Select(c => c.Value!).Distinct(StringComparer.Ordinal).ToList())).ToList();
        if (roles.Count == 0 && !isAuthenticated && claimRules.Count == 0)
            throw new UsageException($"Say who has {name}: --role <Role> (once per role; any of them will do), --authenticated true (anyone logged in) or --claim <type>[=<value>].");
        foreach (var value in roles.Concat(claimRules.SelectMany(c => c.Values.Prepend(c.Type))))
            if (value.Length == 0 || value.Any(ch => ch is '"' or '\\' || char.IsControl(ch)))
                throw new UsageException($"\"{value}\" isn't a role or claim izzy can write: give it without quotes or backslashes.");
        // The description izzy made follows the rule; one of the person's own stays unless a new one is given.
        var made = Summary(policy.Roles, policy.Authenticated, policy.Claims);
        var newSummary = summary?.Trim() is { Length: > 0 } given ? given
            : ruleGiven && (policy.Summary is null || policy.Summary == made) ? Summary(roles, isAuthenticated, claimRules) : null;

        var text = state.Text!;
        var nl = Newline(text);
        var warnings = new List<string>();
        var notes = new List<string>();
        var texts = new Dictionary<string, (string Original, string Text)>(StringComparer.Ordinal);
        string? Read(string path)
        {
            if (texts.TryGetValue(path, out var t)) return t.Text;
            if (project.ReadFile(path) is not { } read) return null;
            texts[path] = (read, read);
            return read;
        }
        void Write(string path, string edited) => texts[path] = (texts[path].Original, edited);
        Read(state.Path);

        if (ruleGiven)
        {
            var root = CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
            var policyClass = root.DescendantNodes().OfType<ClassDeclarationSyntax>().First(k => k.Identifier.Text == "Policies");
            if (state.RoleList)
            {
                if (isAuthenticated || claimRules.Count > 0)
                    throw new UsageException($"{state.Path} gives each policy a list of roles (the CRM kit's Policies.All), so izzy sets them by --role there. For a rule with a claim, change Program.cs's AddAuthorizationBuilder() chain by hand.");
                var entry = (policyClass.Members.OfType<PropertyDeclarationSyntax>().First(p => p.Identifier.Text == "All").Initializer!.Value as CollectionExpressionSyntax)!
                    .Elements.OfType<ExpressionElementSyntax>().Select(e => e.Expression).OfType<TupleExpressionSyntax>()
                    .FirstOrDefault(t => t.Arguments.Count >= 3 && t.Arguments[0].Expression.ToString() == name)
                    ?? throw new UsageException($"{state.Path}'s Policies.All has no entry for {name} for izzy to change: give it its roles there.");
                roles = [.. roles.Select(r => state.RoleConstants.Values.FirstOrDefault(v => v.Equals(r, StringComparison.OrdinalIgnoreCase)) ?? r).Distinct(StringComparer.Ordinal)];
                var refs = roles.Select(r => state.RoleConstants.FirstOrDefault(c => c.Value == r) is { Key: { } constant } ? "Security.Roles." + constant : $"\"{r}\"").ToList();
                foreach (var r in roles.Where(r => !state.RoleConstants.ContainsValue(r)))
                    warnings.Add($"{r} isn't one of the app's roles (Roles in {state.Path}): add it there and to Roles.All, so the app makes it, and to the team list's UserRole, so people can be given it.");
                var list = entry.Arguments[2].Expression;
                text = text[..list.SpanStart] + $"[{string.Join(", ", refs)}]" + text[list.Span.End..];
            }
            else
            {
                var call = policyClass.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .FirstOrDefault(i => i.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "AddPolicy" } && i.ArgumentList.Arguments.Count == 2
                        && i.ArgumentList.Arguments[0].Expression.ToString().Split('.')[^1] == name);
                if (call?.FirstAncestorOrSelf<ExpressionStatementSyntax>() is not { } statement || call.Expression is not MemberAccessExpressionSyntax access)
                    throw new UsageException($"{state.Path} gives {name} a rule izzy didn't write (izzy writes options.AddPolicy({name}, policy => …) in AddAppPolicies): change it at line {policy.Line}.");
                var indent = Indent(text, statement.SpanStart);
                var rule = Rule(name, roles, isAuthenticated, claimRules, indent).Replace("\n", nl, StringComparison.Ordinal);
                // The receiver as the file names it (options, or the method's own parameter).
                rule = indent + access.Expression + rule[(indent.Length + "options".Length)..];
                var start = text.LastIndexOf('\n', Math.Max(0, statement.SpanStart - 1)) + 1;
                text = text[..start] + rule + text[statement.Span.End..];
            }
        }
        if (newSummary is not null) text = WithSummary(text, name, newSummary);
        Write(state.Path, text);

        // What the new rule needs, as policy add does it.
        var rolesPath = AppUsers.RolesPath(state.Path);
        if (roles.Count > 0 && !state.RoleList && Read(rolesPath) is { } rolesFile)
        {
            var added = roles.Where(r => AppUsers.WithRoles(rolesFile, [r]) is { } one && one != rolesFile).ToList();
            if (AppUsers.WithRoles(rolesFile, roles) is not { } withRoles) warnings.Add(AppUsers.Unreadable(rolesPath));
            else if (withRoles != rolesFile)
            {
                Write(rolesPath, withRoles);
                notes.Add($"{rolesPath} has {string.Join(" and ", added)} now, so the Users page (/{AppUsers.Route}) can give {(added.Count == 1 ? "it" : "them")}.");
            }
        }
        var serverProgram = project.Host + "Program.cs";
        if (Read(serverProgram) is { } program)
        {
            var before = program;
            if (roles.Count > 0 && auth.Individual) program = AddIdentityRoles(project, program, serverProgram, warnings);
            if (claimRules.Count > 0 && auth.UsesWebAssembly && Regex.Match(program, @"\.AddAuthenticationStateSerialization\(\s*\)") is { Success: true } serialization)
            {
                program = program[..serialization.Index] + ".AddAuthenticationStateSerialization(options => options.SerializeAllClaims = true)" + program[(serialization.Index + serialization.Length)..];
                notes.Add("Components in the browser get every claim now (SerializeAllClaims), so the claim rule holds there too.");
            }
            if (program != before) Write(serverProgram, program);
        }
        if (roles.Count > 0 && (auth.Entra || auth.Oidc))
            notes.Add(auth.Entra ? "Roles are the app registration's app roles: the token's roles claim carries them." : "Roles come from the provider's roles claim.");
        if (roles.Count > 0 && auth.Individual && !policy.Roles.SequenceEqual(roles))
            notes.Add("People have a role from their next login (or next page, with the Users page's check on every request).");

        var settings = new Dictionary<string, string>(StringComparer.Ordinal) { ["Name"] = name };
        if (ruleGiven)
        {
            if (roles.Count > 0) settings["Role"] = string.Join(",", roles);
            settings["Authenticated"] = isAuthenticated ? "true" : "false";
            if (claimRules.Count > 0) settings["Claim"] = string.Join(",", claimRules.SelectMany(c => c.Values.Count == 0 ? [c.Type] : c.Values.Select(v => $"{c.Type}={v}")));
        }
        if (newSummary is not null) settings["Description"] = newSummary;
        return new Change(Changes(texts, warnings, settings), notes, name);
    }

    // The constant's one-line summary, in place of the one it has (or above it when it has none).
    static string WithSummary(string text, string name, string summary)
    {
        var root = CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
        var policyClass = root.DescendantNodes().OfType<ClassDeclarationSyntax>().First(k => k.Identifier.Text == "Policies");
        var field = policyClass.Members.OfType<FieldDeclarationSyntax>().First(f => f.Declaration.Variables.Any(v => v.Identifier.Text == name));
        var indent = Indent(text, field.SpanStart);
        var line = $"{indent}/// <summary>{System.Net.WebUtility.HtmlEncode(summary)}</summary>{Newline(text)}";
        var fieldLine = text.LastIndexOf('\n', Math.Max(0, field.SpanStart - 1)) + 1;
        var doc = field.GetLeadingTrivia().FirstOrDefault(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia));
        if (doc.Span.Length == 0) return text.Insert(fieldLine, line);
        var docLine = text.LastIndexOf('\n', Math.Max(0, doc.SpanStart - 1)) + 1;
        return text[..docLine] + line + text[fieldLine..];
    }

    // ---------------------------------------------------------------- izzy policy remove

    /// <summary>
    /// A policy taken out of the policies file: its constant (with its doc comment) and its rule, or its entry in
    /// Policies.All. Refused while a page or a part of the app names it (<see cref="InUseException"/>).
    /// </summary>
    public static Change Remove(State state, string name)
    {
        var policy = state.Find(name) ?? throw Unknown(state, name);
        name = policy.Name;
        if (name.Contains('.'))
            throw new UsageException($"{name} is one of a kind of record's permissions, which izzy add crud made with its pages: they go with the pages.");
        var uses = Uses(state, policy);
        if (uses.Count > 0)
            throw new InUseException($"The app still uses {name}, so nothing was removed: {string.Join(", ", uses.Select(u => $"{u.Path}:{u.Line}").Distinct())}. Change those first (izzy set <page> --access), or rename it with izzy policy rename.", uses);

        var text = state.Text!;
        var root = CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
        var policyClass = root.DescendantNodes().OfType<ClassDeclarationSyntax>().First(k => k.Identifier.Text == "Policies");
        var spans = new List<(int Start, int End)>();
        // Whole lines, from the first line's start to just past the last one's end.
        void Lines(SyntaxNode node, int from) => spans.Add((text.LastIndexOf('\n', Math.Max(0, from - 1)) + 1, LineEnd(text, node.Span.End)));

        var field = policyClass.Members.OfType<FieldDeclarationSyntax>().First(f => f.Declaration.Variables.Any(v => v.Identifier.Text == name));
        if (field.Declaration.Variables.Count > 1)
            throw new UsageException($"{state.Path} declares {name} beside other constants on one line ({field.Declaration.Variables}): take it out there.");
        var doc = field.GetLeadingTrivia().FirstOrDefault(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia));
        Lines(field, doc.Span.Length > 0 ? doc.SpanStart : field.SpanStart);

        if (state.RoleList || state.Permissions)
        {
            var list = policyClass.Members.OfType<PropertyDeclarationSyntax>().First(p => p.Identifier.Text == "All").Initializer!.Value as CollectionExpressionSyntax;
            var entry = list?.Elements.OfType<ExpressionElementSyntax>().FirstOrDefault(e => e.Expression switch
            {
                TupleExpressionSyntax t => t.Arguments.FirstOrDefault()?.Expression.ToString() == name,
                BaseObjectCreationExpressionSyntax o => o.ArgumentList?.Arguments.FirstOrDefault()?.Expression.ToString() == name,
                _ => false,
            });
            if (entry is not null) Lines(entry, entry.SpanStart);
        }
        else
        {
            var statement = policyClass.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(i => i.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "AddPolicy" } && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString().Split('.')[^1] == name)?.FirstAncestorOrSelf<ExpressionStatementSyntax>();
            if (statement is null)
                throw new UsageException($"{state.Path} gives {name} a rule izzy didn't write (izzy writes options.AddPolicy({name}, policy => …) in AddAppPolicies): take the policy out there.");
            Lines(statement, statement.SpanStart);
        }
        foreach (var (start, end) in spans.OrderByDescending(s => s.Start)) text = text.Remove(start, end - start);
        var notes = new List<string>();
        if (state.Permissions) notes.Add($"Roles given {name} on the Roles page keep it in the database, where it no longer counts.");
        return new Change(Changes(new() { [state.Path] = (state.Text!, text) }, [], new Dictionary<string, string>(StringComparer.Ordinal) { ["Name"] = name }), notes, name);
    }

    // ---------------------------------------------------------------- izzy policy rename

    /// <summary>
    /// A policy's new name: its constant and every place the policies file names it, and every Policies.&lt;Name&gt;
    /// in the app (and Policy="&lt;Name&gt;" when its value is its name, as nameof makes it).
    /// </summary>
    public static Change Rename(State state, string name, string to)
    {
        var policy = state.Find(name) ?? throw Unknown(state, name);
        name = policy.Name;
        if (name.Contains('.') || state.Permissions)
            throw new UsageException($"{name} is a permission, which each role that has it keeps by name in the database: a new name would take it from them. Add a permission with the new name (izzy policy add), tick it on the Roles page, then remove {name}.");
        CheckName(state, to, policy);
        var text = state.Text!;
        var root = CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
        var policyClass = root.DescendantNodes().OfType<ClassDeclarationSyntax>().First(k => k.Identifier.Text == "Policies");
        var declarator = policyClass.Members.OfType<FieldDeclarationSyntax>().SelectMany(f => f.Declaration.Variables).First(v => v.Identifier.Text == name);
        // Its value follows its name when it's nameof(Name).
        var valueFollows = declarator.Initializer?.Value is InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "nameof" } };
        var spans = new List<TextSpan> { declarator.Identifier.Span };
        foreach (var id in root.DescendantNodes().OfType<IdentifierNameSyntax>().Where(i => i.Identifier.Text == name))
        {
            // Roles.Admin isn't the Admin policy; Policies.Admin and a bare Admin are.
            if (id.Parent is MemberAccessExpressionSyntax ma && ma.Name == id && ma.Expression.ToString().Split('.')[^1] != "Policies") continue;
            spans.Add(id.Span);
        }
        var edits = new Dictionary<string, List<(int Offset, int Length, string Text)>>(StringComparer.Ordinal)
        {
            [state.Path] = [.. spans.Distinct().Select(s => (s.Start, s.Length, to))],
        };
        foreach (var use in Uses(state, policy).Where(u => !u.Literal || valueFollows))
            (edits.TryGetValue(use.Path, out var list) ? list : edits[use.Path] = []).Add((use.Offset, use.Length, to));
        var texts = new Dictionary<string, (string Original, string Text)>(StringComparer.Ordinal);
        foreach (var (path, list) in edits)
        {
            var original = path == state.Path ? text : state.Project.ReadFile(path)!;
            var edited = original;
            foreach (var (offset, length, replacement) in list.Distinct().OrderByDescending(e => e.Offset)) edited = edited[..offset] + replacement + edited[(offset + length)..];
            texts[path] = (original, edited);
        }
        var notes = new List<string>();
        if (!valueFollows) notes.Add($"Its value stays \"{policy.Value}\", as {state.Path} writes it, so nothing that checks the value changes.");
        return new Change(Changes(texts, [], new Dictionary<string, string>(StringComparer.Ordinal) { ["Name"] = name, ["To"] = to }), notes, to);
    }

    // A new policy name: a C# name, not one the file or --access uses, and not another policy's.
    static void CheckName(State state, string name, Policy? renamed = null)
    {
        if (!Regex.IsMatch(name, "^[A-Z][A-Za-z0-9_]*$"))
            throw new UsageException($"A policy's name is a C# name, such as Admin or EditOrders, not \"{name}\": it starts with a capital letter and has no spaces.");
        if (new[] { "Everyone", "Authenticated", "Policies", "AddAppPolicies", "All", "Roles" }.FirstOrDefault(n => n.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } reserved)
            throw new UsageException(reserved is "Everyone" or "Authenticated"
                ? $"{reserved} is what --access takes for {(reserved == "Everyone" ? "a page open to everyone" : "anyone logged in")}, so a policy can't have that name. Choose another."
                : $"{reserved} is a name the policies file uses itself (Policies.{reserved}), so a policy named {name} wouldn't compile. Choose another.");
        if (state.Find(name) is { } taken && taken != renamed)
            throw new UsageException($"{state.Path} has a policy named {taken.Name} already (policy names don't depend on case). Choose another name.");
    }

    static UsageException Unknown(State state, string name) => new(state.Policies.Count == 0
        ? $"{state.Project.Name} has no policies yet. izzy policy add {name} --role <Role> adds one."
        : $"{state.Project.Name} has no policy {name}. Its policies: {string.Join(", ", state.Policies.Where(p => !p.Name.Contains('.')).Select(p => p.Name))}.");

    // The files' changes as a changeset.
    static Changeset Changes(Dictionary<string, (string Original, string Text)> texts, List<string> warnings, Dictionary<string, string> settings) => new()
    {
        Creates = [],
        Inserts = [.. texts.OrderBy(t => t.Key, StringComparer.Ordinal).Where(t => t.Value.Text != t.Value.Original).Select(t => AppSettings.Replace(t.Key, t.Value.Original, t.Value.Text))],
        Packages = [], Conflicts = [], Warnings = warnings, Settings = settings,
    };
}
