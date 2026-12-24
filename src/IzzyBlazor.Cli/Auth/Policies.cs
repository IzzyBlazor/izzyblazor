using System.Text.RegularExpressions;
using IzzyBlazor.Generation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IzzyBlazor.Cli;

/// <summary>
/// The app's authorization policies (izzy policy add, izzy auth) and who may open a page (add page, add crud
/// and set --access). The policies are constants in one file, Security/Policies.cs, with one method that
/// registers their rules: in the .Client project when the app has one, so the server's Program.cs and the
/// browser's both register the same rules, as a page or nav link running in the browser checks them there. The
/// CRM kit's file (a list of each policy's roles) is read and added to in its own shape.
/// </summary>
static partial class AppPolicies
{
    /// <summary>A policy: its constant, its value, what it asks for and where it's declared.</summary>
    public sealed record Policy(string Name, string Value, List<string> Roles, bool Authenticated, List<(string Type, List<string> Values)> Claims, string? Summary, int Line);

    /// <summary>The app's policies file as it is, or where it goes.</summary>
    public sealed record State
    {
        public required ProjectInfo Project { get; init; }
        /// <summary>The policies file, or where izzy policy add writes it.</summary>
        public required string Path { get; init; }
        public required string Namespace { get; init; }
        /// <summary>Its text; null when there's no file yet.</summary>
        public string? Text { get; init; }
        /// <summary>izzy's (AddPolicy calls in AddAppPolicies) or the CRM kit's (a list of each policy's roles).</summary>
        public bool RoleList { get; init; }
        /// <summary>
        /// The policies are permissions (izzy add page roles): Policies.All lists them, roles are given them on the
        /// Roles page, and Admin has them all.
        /// </summary>
        public bool Permissions { get; init; }
        /// <summary>Whether AddAppPolicies extends AuthorizationBuilder (the CRM kit's: AddAuthorizationBuilder().AddAppPolicies()), not AuthorizationOptions.</summary>
        public bool OnBuilder { get; init; }
        public required List<Policy> Policies { get; init; }
        /// <summary>The CRM kit's roles, by constant: Roles.Admin and its value.</summary>
        public required Dictionary<string, string> RoleConstants { get; init; }
        public bool ServerRegisters { get; init; }
        /// <summary>Whether the .Client project's Program.cs registers them; null without a .Client project.</summary>
        public bool? ClientRegisters { get; init; }

        public Policy? Find(string name) => Policies.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || p.Value.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    const string FileName = "Policies.cs";

    /// <summary>The record the permissions are, beside Policies.</summary>
    public const string PermissionType = "Permission";

    public static State Read(ProjectInfo project)
    {
        var path = Locate(project);
        var inClient = project.Client is { } c && path.StartsWith(c, StringComparison.Ordinal);
        var text = project.ReadFile(path);
        var ns = inClient ? (project.ClientNamespace ?? project.RootNamespace + ".Client") + ".Security" : project.RootNamespace + ".Security";
        var policies = new List<Policy>();
        var roles = new Dictionary<string, string>(StringComparer.Ordinal);
        var roleList = false;
        var permissions = false;
        var onBuilder = false;
        if (text is not null)
        {
            var root = CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
            if (root.DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>().FirstOrDefault() is { } declared) ns = declared.Name.ToString();
            var classes = root.DescendantNodes().OfType<ClassDeclarationSyntax>().ToList();
            if (classes.FirstOrDefault(k => k.Identifier.Text == "Roles") is { } roleClass)
                foreach (var (name, value, _, _) in Constants(roleClass, text)) roles[name] = value;
            var policyClass = classes.FirstOrDefault(k => k.Identifier.Text == "Policies")
                ?? throw new UsageException($"{path} has no class Policies for izzy to read.");
            var constants = Constants(policyClass, text);
            // RequireRole(Roles.Admin): the roles file's constants (izzy add page users), by name.
            var appRoles = AppUsers.RoleConstants(project.ReadFile(AppUsers.RolesPath(path)));
            // The CRM kit's: All, a list of (Name, what it allows, roles).
            var list = policyClass.Members.OfType<PropertyDeclarationSyntax>().FirstOrDefault(p => p.Identifier.Text == "All")?.Initializer?.Value as CollectionExpressionSyntax;
            // izzy add page roles's: a Permission record beside Policies, and All a list of new(Name, Title, Description).
            permissions = root.DescendantNodes().OfType<RecordDeclarationSyntax>().Any(r => r.Identifier.Text == PermissionType);
            roleList = list is not null && !permissions;
            onBuilder = policyClass.Members.OfType<MethodDeclarationSyntax>().FirstOrDefault(m => m.Identifier.Text == "AddAppPolicies")?.ParameterList.Parameters.FirstOrDefault()?.Type?.ToString().EndsWith("AuthorizationBuilder", StringComparison.Ordinal) == true;
            foreach (var (name, value, summary, line) in constants)
            {
                List<string> rolesOf = [];
                var authenticated = false;
                List<(string, List<string>)> claims = [];
                if (list is not null && !permissions)
                {
                    var entry = list.Elements.OfType<ExpressionElementSyntax>().Select(e => e.Expression).OfType<TupleExpressionSyntax>()
                        .FirstOrDefault(t => t.Arguments.Count >= 3 && t.Arguments[0].Expression.ToString() == name);
                    if (entry?.Arguments[2].Expression is CollectionExpressionSyntax members)
                        foreach (var m in members.Elements.OfType<ExpressionElementSyntax>().Select(e => e.Expression))
                            rolesOf.Add(m is LiteralExpressionSyntax l ? l.Token.ValueText : roles.GetValueOrDefault(m.ToString().Split('.')[^1]) ?? m.ToString());
                }
                else if (Rule(policyClass, name) is { } rule)
                    foreach (var call in rule.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>().Reverse())
                    {
                        var method = call.Expression is MemberAccessExpressionSyntax ma ? ma.Name.Identifier.Text : "";
                        var args = call.ArgumentList.Arguments.Select(a => a.Expression is LiteralExpressionSyntax lit ? lit.Token.ValueText : a.Expression.ToString()).ToList();
                        if (method == "RequireRole") rolesOf.AddRange(args.Select(a => appRoles.GetValueOrDefault(a.Split('.')[^1]) ?? a));
                        else if (method == "RequireAuthenticatedUser") authenticated = true;
                        else if (method == "RequireClaim" && args.Count > 0) claims.Add((args[0], args.Skip(1).ToList()));
                    }
                policies.Add(new Policy(name, value, rolesOf, authenticated, claims, summary, line));
            }
            // Record permissions (crud's, with the Roles page): a class per kind of record, Policies.Customers.View.
            if (permissions)
                foreach (var record in policyClass.Members.OfType<ClassDeclarationSyntax>())
                    foreach (var (name, value, summary, line) in Constants(record, text))
                        policies.Add(new Policy(record.Identifier.Text + "." + name, value, [], false, [], summary, line));
        }
        string Program(string? folder) => folder is null ? "" : project.ReadFile(folder + "Program.cs") ?? "";
        return new State
        {
            Project = project, Path = path, Namespace = ns, Text = text, RoleList = roleList, Permissions = permissions, OnBuilder = onBuilder, Policies = policies, RoleConstants = roles,
            ServerRegisters = Program(project.Host).Contains("AddAppPolicies(", StringComparison.Ordinal),
            ClientRegisters = project.Client is null ? null : Program(project.Client).Contains("AddAppPolicies(", StringComparison.Ordinal),
        };
    }

    // Security/Policies.cs in the .Client project, else the server's; one elsewhere in the app with a class Policies.
    static string Locate(ProjectInfo project)
    {
        var places = new List<string>();
        if (project.Client is { } client) places.Add(client + "Security/" + FileName);
        places.Add(project.Host + "Security/" + FileName);
        if (places.FirstOrDefault(p => project.ReadFile(p) is not null) is { } found) return found;
        if (project.Directory is { } root && Directory.Exists(root))
        {
            var own = Pages.AppFiles(root, ".cs")
                .Where(f => System.IO.Path.GetFileName(f).Equals(FileName, StringComparison.OrdinalIgnoreCase))
                .FirstOrDefault(f => Regex.IsMatch(project.ReadFile(f) ?? "", @"\bstatic\s+(partial\s+)?class\s+Policies\b"));
            if (own is not null) return own;
        }
        return places[0];
    }

    // A class's string constants: name, value (nameof(X) is X), its summary and line.
    static List<(string Name, string Value, string? Summary, int Line)> Constants(ClassDeclarationSyntax type, string text)
    {
        var list = new List<(string, string, string?, int)>();
        foreach (var field in type.Members.OfType<FieldDeclarationSyntax>().Where(f => f.Modifiers.Any(SyntaxKind.ConstKeyword)))
            foreach (var v in field.Declaration.Variables)
            {
                var value = v.Initializer?.Value switch
                {
                    LiteralExpressionSyntax l => l.Token.ValueText,
                    InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "nameof" } } n => n.ArgumentList.Arguments[0].ToString().Split('.')[^1],
                    _ => v.Identifier.Text,
                };
                var doc = field.GetLeadingTrivia().Select(t => t.GetStructure()).OfType<DocumentationCommentTriviaSyntax>().FirstOrDefault();
                var summary = doc?.Content.OfType<XmlElementSyntax>().FirstOrDefault(e => e.StartTag.Name.ToString() == "summary") is { } s
                    ? Regex.Replace(string.Concat(s.Content.Select(c => c.ToString())).Replace("///", " ", StringComparison.Ordinal), @"\s+", " ").Trim()
                    : null;
                list.Add((v.Identifier.Text, value, summary is { Length: > 0 } ? System.Net.WebUtility.HtmlDecode(summary) : null, v.GetLocation().GetLineSpan().StartLinePosition.Line + 1));
            }
        return list;
    }

    // The rule izzy's AddAppPolicies gives a policy: options.AddPolicy(Name, policy => …)'s lambda.
    static SyntaxNode? Rule(ClassDeclarationSyntax type, string name) =>
        type.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .FirstOrDefault(i => i.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "AddPolicy" } && i.ArgumentList.Arguments.Count == 2
                && i.ArgumentList.Arguments[0].Expression.ToString().Split('.')[^1] == name)?.ArgumentList.Arguments[1].Expression;

    /// <summary>What a policy asks for, in words: "role Admin or Manager, claim department Sales".</summary>
    public static string Describe(Policy p)
    {
        var parts = new List<string>();
        if (p.Authenticated) parts.Add("logged in");
        if (p.Roles.Count > 0) parts.Add((p.Roles.Count == 1 ? "role " : "roles ") + string.Join(" or ", p.Roles));
        foreach (var (type, values) in p.Claims) parts.Add($"claim {type}" + (values.Count > 0 ? " " + string.Join(" or ", values) : ""));
        return parts.Count > 0 ? string.Join(", ", parts) : "its own rule";
    }

    // ---------------------------------------------------------------- izzy policy add

    /// <summary>What policy add does: the changeset, and what to tell the person.</summary>
    public sealed record Change(Changeset Changeset, List<string> Notes, string Name);

    /// <summary>
    /// A new policy: its constant and its rule in the policies file (the file, its registration in both projects'
    /// Program.cs and the _Imports.razor usings when it's the first), and what the rule needs to work: Identity's
    /// roles for a role in an app with Individual accounts, every claim passed to the browser for a claim.
    /// </summary>
    public static Change Add(State state, Auth.State auth, string name, List<string> roles, bool authenticated, List<(string Type, string? Value)> claims, string? summary)
    {
        var project = state.Project;
        if (!Regex.IsMatch(name, "^[A-Z][A-Za-z0-9_]*$"))
            throw new UsageException($"A policy's name is a C# name, such as Admin or EditOrders, not \"{name}\": it starts with a capital letter and has no spaces.");
        // --access reads Everyone and Authenticated before the policies; the others are the file's own names.
        if (new[] { "Everyone", "Authenticated", "Policies", "AddAppPolicies", "All", "Roles" }.FirstOrDefault(n => n.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } reserved)
            throw new UsageException(reserved is "Everyone" or "Authenticated"
                ? $"{reserved} is what --access takes for {(reserved == "Everyone" ? "a page open to everyone" : "anyone logged in")}, so a policy can't have that name. Choose another, such as {(reserved == "Everyone" ? "Members" : "LoggedIn")}."
                : $"{reserved} is a name the policies file uses itself (Policies.{reserved}), so a policy named {name} wouldn't compile. Choose another.");
        if (!Crud.SignsIn(project.ReadFile(project.Host + "Program.cs") ?? ""))
            throw new UsageException($"{project.Name} doesn't log people in, so a policy has no one to check. izzy auth add individual (or entra, oidc) adds login first.");
        if (state.Find(name) is { } taken)
            throw new UsageException($"{state.Path} has a policy named {taken.Name} already (policy names don't depend on case). Choose another name, or change its rule there.");
        if (state.Permissions && (authenticated || claims.Count > 0 || roles.Any(r => r != AdminRole)))
            throw new UsageException($"{state.Path} has permissions, which roles are given on the Roles page (/{AppRoles.Route}): izzy policy add {name} adds one, which Admin has, and you tick it there for the other roles.");
        if (!state.Permissions && roles.Count == 0 && !authenticated && claims.Count == 0)
            throw new UsageException($"Say who has {name}: --role <Role> (once per role; any of them will do), --authenticated (anyone logged in) or --claim <type>[=<value>].");
        foreach (var value in roles.Concat(claims.SelectMany(c => new[] { c.Type, c.Value ?? "x" })))
            if (value.Length == 0 || value.Any(ch => ch is '"' or '\\' || char.IsControl(ch)))
                throw new UsageException($"\"{value}\" isn't a role or claim izzy can write: give it without quotes or backslashes.");
        roles = [.. roles.Distinct(StringComparer.Ordinal)];
        // A claim's values together: any of them will do.
        var claimRules = claims.GroupBy(c => c.Type, StringComparer.Ordinal)
            .Select(g => (Type: g.Key, Values: g.Any(c => c.Value is null) ? new List<string>() : g.Select(c => c.Value!).Distinct(StringComparer.Ordinal).ToList())).ToList();
        summary = summary?.Trim() is { Length: > 0 } given ? given : Summary(roles, authenticated, claimRules);

        var notes = new List<string>();
        var warnings = new List<string>();
        var creates = new List<FileCreate>();
        var texts = new Dictionary<string, (string Original, string Text)>(StringComparer.Ordinal);
        string? Text(string path)
        {
            if (texts.TryGetValue(path, out var t)) return t.Text;
            if (project.ReadFile(path) is not { } read) return null;
            texts[path] = (read, read);
            return read;
        }
        void Write(string path, string text) => texts[path] = (texts[path].Original, text);

        if (state.Text is null)
        {
            creates.Add(new FileCreate(state.Path, NewFile(state.Namespace, name, summary, Rule(name, roles, authenticated, claimRules, "        ")), null));
            notes.Add($"{state.Path} has the app's policies: {name} is Policies.{name}. Pages ask for it with @attribute [Authorize(Policy = Policies.{name})], and izzy add page --access {name} writes that, and with --nav a link in the app's NavItem menu that only they see.");
        }
        else if (state.Permissions)
        {
            var text = Text(state.Path)!;
            text = AddConstant(text, state.Path, name, summary);
            text = AddToList(text, state.Path, PermissionEntry(name, summary, ""));
            Write(state.Path, text);
            roles = [];
            notes.Add($"Admin has {name}. Give it to other roles on the Roles page (/{AppRoles.Route}).");
        }
        else if (state.RoleList)
        {
            if (authenticated || claims.Count > 0)
                throw new UsageException($"{state.Path} gives each policy a list of roles (the CRM kit's Policies.All), so izzy adds policies by --role there. For a rule with a claim, add options.AddPolicy(…) to Program.cs's AddAuthorizationBuilder() chain by hand.");
            var refs = new List<string>();
            roles = [.. roles.Select(r => state.RoleConstants.Values.FirstOrDefault(v => v.Equals(r, StringComparison.OrdinalIgnoreCase)) ?? r).Distinct(StringComparer.Ordinal)];
            foreach (var role in roles)
            {
                if (state.RoleConstants.FirstOrDefault(r => r.Value.Equals(role, StringComparison.OrdinalIgnoreCase)) is { Key: { } constant }) refs.Add("Security.Roles." + constant);
                else
                {
                    refs.Add($"\"{role}\"");
                    warnings.Add($"{role} isn't one of the app's roles (Roles in {state.Path}): add it there and to Roles.All, so the app makes it, and to the team list's UserRole, so people can be given it.");
                }
            }
            var text = Text(state.Path)!;
            text = AddConstant(text, state.Path, name, summary);
            text = AddToList(text, state.Path, $"({name}, \"{summary.TrimEnd('.').Replace("\"", "'", StringComparison.Ordinal)}\", [{string.Join(", ", refs)}]),");
            Write(state.Path, text);
        }
        else
        {
            var text = Text(state.Path)!;
            text = AddConstant(text, state.Path, name, summary);
            text = AddRule(text, state.Path, Rule(name, roles, authenticated, claimRules, null));
            Write(state.Path, text);
        }

        // The app's roles (izzy add page users's Security/Roles.cs), so the Users page can give the new ones.
        var rolesPath = AppUsers.RolesPath(state.Path);
        if (roles.Count > 0 && Text(rolesPath) is { } rolesFile)
        {
            var added = roles.Where(r => AppUsers.WithRoles(rolesFile, [r]) is { } one && one != rolesFile).ToList();
            if (AppUsers.WithRoles(rolesFile, roles) is not { } withRoles) warnings.Add(AppUsers.Unreadable(rolesPath));
            else if (withRoles != rolesFile)
            {
                Write(rolesPath, withRoles);
                notes.Add($"{rolesPath} has {string.Join(" and ", added)} now, so the Users page (/{AppUsers.Route}) can give {(added.Count == 1 ? "it" : "them")}.");
            }
        }

        // Registered where the rules are checked: the server, and the browser when there's a .Client project.
        var ns = state.Namespace;
        var serverProgram = project.Host + "Program.cs";
        var program = Text(serverProgram) ?? throw new UsageException($"{serverProgram} isn't there, so izzy can't register the policies.");
        var before = program;
        if (!program.Contains("AddAppPolicies(", StringComparison.Ordinal))
        {
            var bare = Regex.Match(program, @"builder\.Services\.AddAuthorization\(\s*\)");
            program = state.OnBuilder
                ? Auth.Code.BeforeBuild(program, [$"// Who may open what: the app's policies ({state.Path}).", "builder.Services.AddAuthorizationBuilder().AddAppPolicies();"], serverProgram)
                : bare.Success
                ? program[..bare.Index] + "builder.Services.AddAuthorization(options => options.AddAppPolicies())" + program[(bare.Index + bare.Length)..]
                : Auth.Code.BeforeBuild(program, [$"// Who may open what: the app's policies ({(state.Path.StartsWith(project.Host, StringComparison.Ordinal) ? state.Path[project.Host.Length..] : state.Path)}, izzy policy add).", "builder.Services.AddAuthorization(options => options.AddAppPolicies());"], serverProgram);
            program = Auth.Code.Usings(program, [ns]);
        }
        if (roles.Count > 0 && auth.Individual) program = AddIdentityRoles(project, program, serverProgram, warnings);
        if (roles.Count > 0 && auth.Individual && Text(rolesPath) is null && !state.RoleList)
            notes.Add($"Give people roles on a Users page with izzy add page users, or one at a time with izzy user set <email> --role {roles[0]}. They have it from their next login.");
        else if (roles.Count > 0 && (auth.Entra || auth.Oidc))
            notes.Add(auth.Entra ? $"Roles are the app registration's app roles (App roles, then assign people under Enterprise applications): the token's roles claim carries them." : "Roles come from the provider's roles claim: have the provider put the role in the ID token under roles.");
        // Where an account's claim comes from: izzy gives roles, never claims.
        if (claimRules.Count > 0)
            notes.Add(auth.Individual
                ? $"An account has the {claimRules[0].Type} claim when the AspNetUserClaims table gives it one (UserManager.AddClaimAsync in the app), or a claims factory of the app's adds it at login."
                : auth.Entra || auth.Oidc ? $"The {claimRules[0].Type} claim comes in the provider's ID token: have the provider issue it."
                : $"The {claimRules[0].Type} claim comes from the app's login, once it has one (izzy auth add).");
        // Every claim to the browser, or a claim rule fails there: the server passes the name and roles alone.
        if (claimRules.Count > 0 && auth.UsesWebAssembly)
        {
            var serialization = Regex.Match(program, @"\.AddAuthenticationStateSerialization\(\s*\)");
            if (serialization.Success)
            {
                program = program[..serialization.Index] + ".AddAuthenticationStateSerialization(options => options.SerializeAllClaims = true)" + program[(serialization.Index + serialization.Length)..];
                notes.Add("Components in the browser get every claim now (SerializeAllClaims), so the claim rule holds there too.");
            }
            else if (!program.Contains("SerializeAllClaims", StringComparison.Ordinal))
                warnings.Add($"{serverProgram}'s AddAuthenticationStateSerialization passes the name and roles to the browser alone: set options.SerializeAllClaims = true, or {name} fails in the browser.");
        }
        if (program != before) Write(serverProgram, program);
        if (project.Client is { } client && Text(client + "Program.cs") is { } code && !code.Contains("AddAppPolicies(", StringComparison.Ordinal))
        {
            var inClient = state.Path.StartsWith(client, StringComparison.Ordinal);
            if (state.OnBuilder)
                warnings.Add($"{state.Path}'s AddAppPolicies takes an AuthorizationBuilder, which the browser's app hasn't: pages and links running there can't check {name}. Give the .Client project its policies in its AddAuthorizationCore(options => ...).");
            else if (!inClient)
                warnings.Add($"{state.Path} is in the server project, which the .Client project can't see: pages and links in the browser can't check {name}. Move it to {client}Security/ and call options.AddAppPolicies() in {client}Program.cs's AddAuthorizationCore.");
            else
            {
                var bare = Regex.Match(code, @"builder\.Services\.AddAuthorizationCore\(\s*\)");
                var run = Regex.Match(code, @"^(?<i>[ \t]*)await\s+builder\.Build\(\)\.RunAsync\(\)\s*;", RegexOptions.Multiline);
                if (bare.Success) code = code[..bare.Index] + "builder.Services.AddAuthorizationCore(options => options.AddAppPolicies())" + code[(bare.Index + bare.Length)..];
                else if (run.Success) code = code.Insert(run.Index, $"{run.Groups["i"].Value}builder.Services.AddAuthorizationCore(options => options.AddAppPolicies());{Newline(code)}{Newline(code)}");
                else warnings.Add($"{client}Program.cs has no AddAuthorizationCore or await builder.Build().RunAsync(); for izzy to register the policies: add builder.Services.AddAuthorizationCore(options => options.AddAppPolicies()).");
                Write(client + "Program.cs", Auth.Code.Usings(code, [ns]));
            }
        }

        // The pages and layouts name Policies.X: its namespace (and [Authorize]'s) in each project's _Imports.razor.
        foreach (var imports in ImportsFiles(project, state))
            if (Text(imports) is { } razor)
            {
                var edited = Using(razor, "Microsoft.AspNetCore.Authorization");
                edited = Using(edited, ns);
                if (edited != razor) Write(imports, edited);
            }

        var inserts = texts.OrderBy(t => t.Key, StringComparer.Ordinal).Where(t => t.Value.Text != t.Value.Original)
            .Select(t => AppSettings.Replace(t.Key, t.Value.Original, t.Value.Text)).ToList();
        var settings = new Dictionary<string, string>(StringComparer.Ordinal) { ["Name"] = name };
        if (roles.Count > 0) settings["Role"] = string.Join(",", roles);
        if (authenticated) settings["Authenticated"] = "true";
        if (claims.Count > 0) settings["Claim"] = string.Join(",", claims.Select(c => c.Value is null ? c.Type : $"{c.Type}={c.Value}"));
        return new Change(new Changeset { Creates = creates, Inserts = inserts, Packages = [], Conflicts = [], Warnings = warnings, Settings = settings }, notes, name);
    }

    /// <summary>Identity's roles in Program.cs: AddRoles before the stores, so they keep the roles too.</summary>
    /// <remarks>The role type is the app's (<see cref="IdentityModel.RoleType"/>): IdentityRole&lt;Guid&gt; for Guid keys, or its own class.</remarks>
    public static string AddIdentityRoles(ProjectInfo project, string program, string path, List<string> warnings)
    {
        var model = IdentityModel.Read(project, program, IdentityModel.ContextOf(program));
        if (model.HasRoles) return program;
        var role = model.RoleTypeFor(program);
        var stores = Regex.Match(program, @"^(?<i>[ \t]*)\.AddEntityFrameworkStores<", RegexOptions.Multiline);
        if (stores.Success) return program.Insert(stores.Index, $"{stores.Groups["i"].Value}.AddRoles<{role}>(){Newline(program)}");
        warnings.Add($"{path} has no .AddEntityFrameworkStores<…>() on a line of its own for izzy to add .AddRoles<{role}>() before: add it to Identity's chain, or the accounts have no roles.");
        return program;
    }

    // The _Imports.razor files whose pages can see the policies: the server's Components and, with the file in the .Client project, the browser's.
    static IEnumerable<string> ImportsFiles(ProjectInfo project, State state)
    {
        yield return project.Host + "Components/_Imports.razor";
        if (project.Client is { } client && state.Path.StartsWith(client, StringComparison.Ordinal)) yield return client + "_Imports.razor";
    }

    // An @using line in an _Imports.razor, after its last @using; the text as it is when it's there.
    static string Using(string text, string ns)
    {
        if (Regex.IsMatch(text, $@"^\s*@using\s+{Regex.Escape(ns)}\s*;?\s*$", RegexOptions.Multiline)) return text;
        var nl = Newline(text);
        // Microsoft's beside Microsoft's, the app's own after the rest.
        var framework = ns.StartsWith("Microsoft.", StringComparison.Ordinal) || ns.StartsWith("System", StringComparison.Ordinal);
        var last = Regex.Matches(text, framework ? @"^@using (Microsoft\.AspNetCore\.Components|System)[^\r\n]*\r?\n" : @"^@using [^\r\n]*\r?\n", RegexOptions.Multiline);
        if (last.Count == 0) last = Regex.Matches(text, @"^@using [^\r\n]*\r?\n", RegexOptions.Multiline);
        var at = last.Count > 0 ? last[^1].Index + last[^1].Length : 0;
        return text.Insert(at, $"@using {ns}{nl}");
    }

    static string Summary(List<string> roles, bool authenticated, List<(string Type, List<string> Values)> claims)
    {
        var parts = new List<string>();
        if (roles.Count > 0) parts.Add($"the {string.Join(" or ", roles)} role");
        foreach (var (type, values) in claims) parts.Add(values.Count == 0 ? $"a {type} claim" : $"a {type} claim of {string.Join(" or ", values)}");
        return parts.Count == 0 ? "People who are logged in." : $"{(authenticated ? "Logged-in people" : "People")} with {string.Join(" and ", parts)}.";
    }

    // options.AddPolicy(Name, policy => policy.Require…), on one line for one rule, a line each for more.
    static string Rule(string name, List<string> roles, bool authenticated, List<(string Type, List<string> Values)> claims, string? indent)
    {
        static string Quote(string s) => "\"" + s + "\"";
        var calls = new List<string>();
        if (authenticated) calls.Add("RequireAuthenticatedUser()");
        if (roles.Count > 0) calls.Add($"RequireRole({string.Join(", ", roles.Select(Quote))})");
        foreach (var (type, values) in claims) calls.Add($"RequireClaim({string.Join(", ", new[] { type }.Concat(values).Select(Quote))})");
        indent ??= "";
        return calls.Count == 1
            ? $"{indent}options.AddPolicy({name}, policy => policy.{calls[0]});"
            : $"{indent}options.AddPolicy({name}, policy => policy\n{string.Join("\n", calls.Select((c, i) => $"{indent}    .{c}{(i == calls.Count - 1 ? ");" : "")}"))}";
    }

    static string NewFile(string ns, string name, string summary, string rule) => $$"""
        using Microsoft.AspNetCore.Authorization;

        namespace {{ns}};

        /// <summary>
        /// The app's authorization policies: who may open a page or see a link, by name. A page asks for one with
        /// <c>@attribute [Authorize(Policy = Policies.{{name}})]</c>, a nav link with <c>Policy="@Policies.{{name}}"</c>,
        /// and <c>&lt;AuthorizeView Policy="@Policies.{{name}}"&gt;</c> shows part of a page only to those who have it.
        /// izzy policy add adds one; change who has it in <see cref="AddAppPolicies"/>.
        /// </summary>
        public static class Policies
        {
            /// <summary>{{System.Net.WebUtility.HtmlEncode(summary)}}</summary>
            public const string {{name}} = nameof({{name}});

            /// <summary>
            /// Each policy's rule. The server's Program.cs registers them (AddAuthorization), and so does the browser's
            /// when the app has a .Client project (AddAuthorizationCore), so a page or link running there checks the same.
            /// </summary>
            public static void AddAppPolicies(this AuthorizationOptions options)
            {
        {{rule}}
            }
        }

        """;

    // A constant after the class's last one, with its summary.
    static string AddConstant(string text, string path, string name, string summary)
    {
        var nl = Newline(text);
        var root = CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
        var type = root.DescendantNodes().OfType<ClassDeclarationSyntax>().First(k => k.Identifier.Text == "Policies");
        var last = type.Members.OfType<FieldDeclarationSyntax>().LastOrDefault(f => f.Modifiers.Any(SyntaxKind.ConstKeyword));
        var indent = "    ";
        int at;
        if (last is not null)
        {
            indent = Indent(text, last.SpanStart);
            at = LineEnd(text, last.Span.End);
        }
        else
        {
            at = LineEnd(text, type.OpenBraceToken.Span.End);
            indent = Indent(text, type.SpanStart) + "    ";
        }
        var block = $"{nl}{indent}/// <summary>{System.Net.WebUtility.HtmlEncode(summary)}</summary>{nl}{indent}public const string {name} = nameof({name});{nl}";
        if (last is null) block = block[nl.Length..] + nl;
        return text.Insert(at, block);
    }

    // izzy's rule after the last one in AddAppPolicies.
    static string AddRule(string text, string path, string rule)
    {
        var nl = Newline(text);
        var root = CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
        var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>().FirstOrDefault(m => m.Identifier.Text == "AddAppPolicies")
            ?? throw new UsageException($"{path} has no AddAppPolicies method for izzy to add the rule to.");
        if (method.Body is not { } body) throw new UsageException($"{path}'s AddAppPolicies has no body for izzy to add the rule to.");
        var last = body.Statements.LastOrDefault(s => s.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(i => i.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "AddPolicy" }));
        var returns = body.Statements.OfType<ReturnStatementSyntax>().FirstOrDefault();
        StatementSyntax? near = last ?? returns;
        var indent = near is not null ? Indent(text, near.SpanStart) : Indent(text, body.SpanStart) + "    ";
        var lines = string.Join(nl, rule.Split('\n').Select(l => indent + l));
        if (last is not null) return text.Insert(LineEnd(text, last.Span.End), lines + nl);
        var lineStart = returns is not null ? text.LastIndexOf('\n', Math.Max(0, returns.SpanStart - 1)) + 1 : LineEnd(text, body.OpenBraceToken.Span.End);
        return text.Insert(lineStart, lines + nl);
    }

    const string AdminRole = "Admin";

    // A permission's line in Policies.All.
    static string PermissionEntry(string name, string? summary, string description)
    {
        var (title, own) = Known.TryGetValue(name, out var known) ? known : ((summary ?? name).Trim().TrimEnd('.'), description);
        return $"new({name}, {Quoted(title)}, {Quoted(own)}),";
    }

    // izzy's own policies, as the Roles page shows them.
    static readonly Dictionary<string, (string Title, string Description)> Known = new(StringComparer.Ordinal)
    {
        ["ManageUsers"] = ("Manage users and roles", "Invite people, change roles, deactivate accounts"),
        ["ViewAudit"] = ("See the audit log", "See who changed what, and when"),
        ["ManageArticles"] = ("Write help center articles", "Write, publish and delete articles, and change their categories"),
    };

    static string Quoted(string text) => "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    /// <summary>
    /// izzy add page roles: Policies.cs with permissions. Each policy that asks only for roles becomes a permission
    /// (its rule goes; Policies.All lists it, and AddAppPolicies gives it to Admin and to roles with its claim), and
    /// the roles it named are returned, to be given it once (Admin/PermissionSeed.cs). A policy with another rule
    /// (logged in, a claim) keeps it. Null when the file has permissions already.
    /// </summary>
    // The permissions izzy adds, in the order the Roles page lists them.
    static readonly string[] KnownOrder = ["ManageUsers", "ViewAudit"];

    public static (string Text, List<(string Role, string Permission)> Seed, List<string> Kept)? ToPermissions(State state)
    {
        if (state.Permissions || state.Text is not { } text) return null;
        var root = CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
        var policyClass = root.DescendantNodes().OfType<ClassDeclarationSyntax>().First(k => k.Identifier.Text == "Policies");
        var method = policyClass.Members.OfType<MethodDeclarationSyntax>().FirstOrDefault(m => m.Identifier.Text == "AddAppPolicies" && m.Body is not null)
            ?? throw new UsageException($"{state.Path} has no AddAppPolicies method izzy can change: the Roles page needs one that registers the app's policies.");
        if (state.OnBuilder) throw new UsageException($"{state.Path}'s AddAppPolicies takes an AuthorizationBuilder; izzy changes one that takes AuthorizationOptions, as izzy policy add writes it.");
        var options = method.ParameterList.Parameters[0].Identifier.Text;
        var converted = state.Policies.Where(p => p.Roles.Count > 0 && !p.Authenticated && p.Claims.Count == 0).ToList();
        var seed = converted.SelectMany(p => p.Roles.Where(r => r != AdminRole).Select(r => (Role: r, Permission: p.Value))).Distinct().ToList();
        var kept = state.Policies.Except(converted).Select(p => p.Name).ToList();
        var nl = Newline(text);
        text = text.Replace("/// izzy policy add adds one; change who has it in <see cref=\"AddAppPolicies\"/>.", "/// izzy policy add adds one, which Admin has; the Roles page gives it to other roles.", StringComparison.Ordinal);

        // The rules that go, last first so the positions hold.
        var statements = method.Body!.Statements.OfType<ExpressionStatementSyntax>()
            .Where(st => st.Expression is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.Text: "AddPolicy" } } call
                && call.ArgumentList.Arguments.Count == 2 && converted.Any(p => p.Name == call.ArgumentList.Arguments[0].Expression.ToString().Split('.')[^1]))
            .OrderByDescending(st => st.SpanStart).ToList();
        foreach (var st in statements)
        {
            var start = text.LastIndexOf('\n', Math.Max(0, st.SpanStart - 1)) + 1;
            var end = LineEnd(text, st.Span.End);
            text = text.Remove(start, end - start);
        }
        // The loop first in AddAppPolicies, and All before it.
        root = CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
        method = root.DescendantNodes().OfType<MethodDeclarationSyntax>().First(m => m.Identifier.Text == "AddAppPolicies");
        var body = method.Body!;
        var indent = Indent(text, method.SpanStart);
        var inner = indent + "    ";
        var loop = $"{inner}// Each permission: the Admin role has it, and so does any role it's given on the Roles page (a role claim).{nl}"
            + $"{inner}foreach (var permission in All){nl}"
            + $"{inner}    {options}.AddPolicy(permission.Name, policy => policy.RequireAssertion(context =>{nl}"
            + $"{inner}        context.User.IsInRole(Roles.Admin) || context.User.HasClaim({PermissionType}.ClaimType, permission.Name)));{nl}";
        text = text.Insert(LineEnd(text, body.OpenBraceToken.Span.End), loop);
        var docStart = method.GetLeadingTrivia().FirstOrDefault(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)) is { } doc && doc.Span.Length > 0
            ? text.LastIndexOf('\n', Math.Max(0, doc.SpanStart - 1)) + 1
            : text.LastIndexOf('\n', Math.Max(0, method.SpanStart - 1)) + 1;
        var all = $"{indent}/// <summary>{nl}"
            + $"{indent}/// The permissions, as the Roles page (/{AppRoles.Route}) lists them: each with its title there and what it lets{nl}"
            + $"{indent}/// people do. A role has one when it's ticked there; Admin has them all. izzy policy add adds one.{nl}"
            + $"{indent}/// </summary>{nl}"
            + $"{indent}public static IReadOnlyList<{PermissionType}> All {{ get; }} ={nl}{indent}[{nl}"
            // izzy's own first, in the Roles page's order, then the app's as written (OrderBy keeps their order).
            + string.Concat(converted.OrderBy(p => Array.IndexOf(KnownOrder, p.Value) is var i and >= 0 ? i : KnownOrder.Length)
                .Select(p => $"{inner}{PermissionEntry(p.Value, p.Summary, "")}{nl}"))
            + $"{indent}];{nl}{nl}";
        text = text.Insert(docStart, all);
        text = text.TrimEnd() + nl + nl
            + $"/// <summary>{nl}"
            + $"/// A permission: its name (a constant of <see cref=\"Policies\"/>), its title and what it lets people do. A{nl}"
            + $"/// record's (Customers.View, .Add, .Edit, .Delete) names its kind of record, a row of the Roles page's Records table;{nl}"
            + $"/// the rest are its Other permissions.{nl}"
            + $"/// </summary>{nl}"
            + $"public sealed record {PermissionType}(string Name, string Title, string Description, string? Record = null){nl}{{{nl}"
            + $"    /// <summary>The claim type a role's permissions are kept in (Identity role claims), and that a person's are added as on each request.</summary>{nl}"
            + $"    public const string ClaimType = \"permission\";{nl}}}{nl}";
        return (text, seed, kept);
    }

    /// <summary>The actions a kind of record's permissions are for, in the Roles page's order.</summary>
    public static readonly string[] RecordActions = ["View", "Add", "Edit", "Delete"];

    /// <summary>
    /// A kind of record's permissions in an app whose policies are permissions: a class of constants in Policies
    /// (Policies.Customers.View is "Customers.View") and an entry each in Policies.All, for the Roles page's Records
    /// table. Only those missing are added; the text is returned as it is when none are. <paramref name="prefix"/> is
    /// the class's name, <paramref name="record"/> the row's title ("Sales orders").
    /// </summary>
    public static string WithRecordPermissions(State state, string prefix, string record, IEnumerable<string> actions, List<string> added)
    {
        if (!state.Permissions || state.Text is not { } text) throw new InvalidOperationException("Record permissions go in a permissions file.");
        var wanted = RecordActions.Where(a => actions.Contains(a, StringComparer.Ordinal)).ToList();
        var nl = Newline(text);
        var root = CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
        var policyClass = root.DescendantNodes().OfType<ClassDeclarationSyntax>().First(k => k.Identifier.Text == "Policies");
        if (Constants(policyClass, text).Any(c => c.Name == prefix))
            throw new UsageException($"{state.Path} has a permission named {prefix}, which is the name izzy gives the {Lower(record)}'s permissions (Policies.{prefix}.View). Rename it, then run again.");
        var nested = policyClass.Members.OfType<ClassDeclarationSyntax>().FirstOrDefault(k => k.Identifier.Text == prefix);
        var have = nested is null ? [] : Constants(nested, text).Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        var missing = wanted.Where(a => !have.Contains(a)).ToList();
        var listed = AllEntries(policyClass);
        var unlisted = wanted.Where(a => !listed.Contains($"{prefix}.{a}")).ToList();
        if (missing.Count == 0 && unlisted.Count == 0) return text;

        // The constants: the class after Policies' own constants, or the missing ones after its last.
        if (missing.Count > 0)
        {
            string Line(string indent, string action) => $"{indent}public const string {action} = \"{prefix}.{action}\";{nl}";
            if (nested is null)
            {
                var anchor = policyClass.Members.OfType<ClassDeclarationSyntax>().LastOrDefault() as MemberDeclarationSyntax
                    ?? policyClass.Members.OfType<FieldDeclarationSyntax>().LastOrDefault(f => f.Modifiers.Any(SyntaxKind.ConstKeyword));
                var indent = anchor is not null ? Indent(text, anchor.SpanStart) : Indent(text, policyClass.SpanStart) + "    ";
                var at = anchor is not null ? LineEnd(text, anchor.Span.End) : LineEnd(text, policyClass.OpenBraceToken.Span.End);
                var block = $"{nl}{indent}/// <summary>What people may do with {Lower(record)}: a row of the Roles page's Records table.</summary>{nl}"
                    + $"{indent}public static class {prefix}{nl}{indent}{{{nl}"
                    + string.Concat(missing.Select(a => Line(indent + "    ", a)))
                    + $"{indent}}}{nl}";
                text = text.Insert(at, block);
            }
            else
            {
                var last = nested.Members.OfType<FieldDeclarationSyntax>().LastOrDefault();
                var indent = last is not null ? Indent(text, last.SpanStart) : Indent(text, nested.SpanStart) + "    ";
                var at = last is not null ? LineEnd(text, last.Span.End) : LineEnd(text, nested.OpenBraceToken.Span.End);
                text = text.Insert(at, string.Concat(missing.Select(a => Line(indent, a))));
            }
        }
        // Policies.All: in the actions' order, after the record's last entry, else at the end.
        foreach (var action in unlisted)
        {
            var entry = $"new({prefix}.{action}, {Quoted($"{action} {Lower(record)}")}, \"\", {Quoted(record)}),";
            var after = RecordActions.TakeWhile(a => a != action).Reverse().Select(a => $"{prefix}.{a}").FirstOrDefault(AllEntries(text).Contains);
            text = after is null ? AddToList(text, state.Path, entry) : AddToListAfter(text, after, entry);
            added.Add($"{prefix}.{action}");
        }
        return text;
    }

    static string Lower(string words) => words.Length > 1 && char.IsUpper(words[0]) && !char.IsUpper(words[1]) ? char.ToLowerInvariant(words[0]) + words[1..] : words;

    // The names Policies.All lists, as written (ManageUsers, Customers.View).
    static HashSet<string> AllEntries(ClassDeclarationSyntax policyClass) =>
        policyClass.Members.OfType<PropertyDeclarationSyntax>().FirstOrDefault(p => p.Identifier.Text == "All")?.Initializer?.Value is CollectionExpressionSyntax list
            ? [.. list.Elements.OfType<ExpressionElementSyntax>().Select(e => e.Expression).OfType<BaseObjectCreationExpressionSyntax>()
                .Select(o => o.ArgumentList?.Arguments.FirstOrDefault()?.Expression.ToString()).OfType<string>()]
            : [];

    static HashSet<string> AllEntries(string text) =>
        AllEntries(CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().First(k => k.Identifier.Text == "Policies"));

    // Policies.All: an entry after the one whose name is written <paramref name="name"/>.
    static string AddToListAfter(string text, string name, string entry)
    {
        var nl = Newline(text);
        var root = CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
        var list = (CollectionExpressionSyntax)root.DescendantNodes().OfType<PropertyDeclarationSyntax>().First(p => p.Identifier.Text == "All" && p.Parent is ClassDeclarationSyntax { Identifier.Text: "Policies" }).Initializer!.Value;
        var element = list.Elements.OfType<ExpressionElementSyntax>().First(e => e.Expression is BaseObjectCreationExpressionSyntax o && o.ArgumentList?.Arguments.FirstOrDefault()?.Expression.ToString() == name);
        var index = list.Elements.IndexOf(element);
        var end = element.Span.End;
        if (index < list.Elements.SeparatorCount) end = list.Elements.GetSeparator(index).Span.End;
        else { text = text.Insert(end, ","); end++; }
        return text.Insert(LineEnd(text, end), Indent(text, element.SpanStart) + entry + nl);
    }

    // The CRM kit's All: an entry after its last.
    static string AddToList(string text, string path, string entry)
    {
        var nl = Newline(text);
        var root = CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
        var list = root.DescendantNodes().OfType<PropertyDeclarationSyntax>().First(p => p.Identifier.Text == "All" && p.Parent is ClassDeclarationSyntax { Identifier.Text: "Policies" })
            .Initializer!.Value as CollectionExpressionSyntax ?? throw new UsageException($"{path}'s Policies.All isn't a list izzy can add to.");
        if (list.Elements.LastOrDefault() is not { } last) throw new UsageException($"{path}'s Policies.All is empty: add the policy there by hand.");
        // After the last entry's comma (one is added when it has none).
        var end = last.Span.End;
        var comma = list.Elements.GetSeparators().LastOrDefault();
        var withComma = comma.Span.End > end ? comma.Span.End : -1;
        if (withComma < 0) { text = text.Insert(end, ","); end++; }
        else end = withComma;
        return text.Insert(LineEnd(text, end), Indent(text, last.SpanStart) + entry + nl);
    }

    static string Indent(string text, int position)
    {
        var lineStart = text.LastIndexOf('\n', Math.Max(0, position - 1)) + 1;
        return Regex.Match(text[lineStart..], @"^[ \t]*").Value;
    }

    // Just past the end of the line that position is on.
    static int LineEnd(string text, int position)
    {
        var end = text.IndexOf('\n', Math.Min(position, text.Length));
        return end < 0 ? text.Length : end + 1;
    }

    static string Newline(string text) => text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

    // ---------------------------------------------------------------- Who may open a page

    /// <summary>A page's access: Everyone, Authenticated, or a policy by its constant and value.</summary>
    public sealed record Access(string Kind, Policy? Policy)
    {
        public string Shown => Policy?.Name ?? Kind;
    }

    /// <summary>--access as given: everyone, authenticated or a policy's name (any case), refused without login or for an unknown policy.</summary>
    public static Access Parse(string value, State state, bool signsIn)
    {
        value = value.Trim();
        if (value.Equals("Everyone", StringComparison.OrdinalIgnoreCase)) return new("Everyone", null);
        if (!signsIn)
            throw new UsageException($"{state.Project.Name} doesn't log people in, so --access {value} has no one to let in. izzy auth add individual (or entra, oidc) adds login first.");
        if (value.Equals("Authenticated", StringComparison.OrdinalIgnoreCase)) return new("Authenticated", null);
        if (state.Find(value) is { } policy) return new("Policy", policy);
        throw new UsageException(state.Policies.Count == 0
            ? $"{state.Project.Name} has no policies yet, so there's no {value}. --access takes Everyone or Authenticated, or a policy izzy policy add {value} --role <Role> adds."
            : $"{state.Project.Name} has no policy {value}. --access takes Everyone, Authenticated or one of its policies: {string.Join(", ", state.Policies.Select(p => p.Name))} (izzy policy add adds another).");
    }

    /// <summary>Whether Program.cs makes every page ask for login unless it says otherwise (a fallback policy).</summary>
    public static bool HasFallback(ProjectInfo project) => Regex.IsMatch(project.ReadFile(project.Host + "Program.cs") ?? "", @"\bFallbackPolicy\b|\bSetFallbackPolicy\s*\(");

    /// <summary>The page's lines for its access (an @using when its _Imports.razor files don't have it, then the @attribute); empty for Everyone without a fallback policy.</summary>
    public static List<string> PageLines(Access access, State state, string file, bool fallback)
    {
        var imports = ImportsOf(state.Project, file);
        if (access.Kind != "Everyone") RefuseOpenFolder(state.Project, file, "--access " + access.Shown, "the page");
        var lines = new List<string>();
        void Need(string ns) { if (!Imported(imports, ns)) lines.Add($"@using {ns}"); }
        switch (access.Kind)
        {
            // [AllowAnonymous] too where a folder's _Imports.razor makes its pages ask for login.
            case "Everyone" when fallback || AppRoutes.AuthorizingImports(state.Project, file) is not null:
                Need("Microsoft.AspNetCore.Authorization");
                lines.Add("@attribute [AllowAnonymous]");
                break;
            case "Everyone":
                break;
            case "Authenticated":
                Need("Microsoft.AspNetCore.Authorization");
                lines.Add("@attribute [Authorize]");
                break;
            default:
                Need("Microsoft.AspNetCore.Authorization");
                Need(state.Namespace);
                lines.Add($"@attribute [Authorize(Policy = Policies.{access.Policy!.Name})]");
                break;
        }
        return lines;
    }

    /// <summary>
    /// Refuses a page that asks for login in a folder whose _Imports.razor gives it [AllowAnonymous]:
    /// beside [Authorize] it lets everyone in. <paramref name="asked"/> is the option that asked ("--access Admins").
    /// </summary>
    public static void RefuseOpenFolder(ProjectInfo project, string file, string asked, string what)
    {
        if (AnonymousImports(project, file) is { } open)
            throw new UsageException($"{open} gives every page in its folder @attribute [AllowAnonymous], which lets everyone in whatever the page asks for, so {asked} wouldn't hold. Put {what} in another folder (--folder), or take [AllowAnonymous] out of {open}.");
    }

    /// <summary>A nav link's Policy attribute (with its space) for the layout's file: the constant, by its namespace when the layout can't see it.</summary>
    public static string NavAttribute(Access access, State state, string layoutFile) =>
        access.Policy is not { } p ? "" : $" Policy=\"@{(Imported(ImportsOf(state.Project, layoutFile), state.Namespace) ? "" : state.Namespace + ".")}Policies.{p.Name}\"";

    /// <summary>The newest IzzyBlazor without NavItem's Policy, which would be an HTML attribute there: the link shown to everyone.</summary>
    const string BeforeNavPolicy = "0.1.0-alpha.32";

    /// <summary>
    /// The app's IzzyBlazor version when it predates NavItem's Policy, else null: a newer package, a project
    /// reference to the library's source, or a version izzy can't find.
    /// </summary>
    public static string? WithoutNavPolicy(ProjectInfo project)
    {
        try
        {
            // An app izzy new is making (its project file not written yet) gets the package izzy writes.
            var version = project.Directory is null ? null
                : !File.Exists(Path.Combine(project.Directory, project.Host, project.Name + ".csproj")) ? Generator.IzzyBlazorVersion
                : Cli.AppVersion(AppLayout.Of(project));
            return version is not null && Releases.Compare(version, BeforeNavPolicy) <= 0 ? version : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or UsageException) { return null; }
    }

    /// <summary>What to say when the link goes in without its Policy, for an app whose IzzyBlazor predates it.</summary>
    public static string NavPolicyLeftOff(string version, string policy, string route) =>
        $"The app's IzzyBlazor {version} has no NavItem Policy, so izzy left Policy off the link to /{route}, and everyone sees the link: the page's [Authorize] still keeps out people without {policy}. Update the package (izzy upgrade --apply), then give the link Policy=\"@Policies.{policy}\" (izzy set <the page's .razor file> --access {policy} does it).";

    static bool Imported(string imports, string ns) => Regex.IsMatch(imports, $@"^\s*@using\s+{Regex.Escape(ns)}\s*;?\s*$", RegexOptions.Multiline);

    // The _Imports.razor files that apply to a file, its own folder's first, up to its project's folder.
    static IEnumerable<string> ImportsFilesOf(string file)
    {
        for (var dir = System.IO.Path.GetDirectoryName(file)?.Replace('\\', '/'); dir is not null; dir = dir.Length == 0 ? null : System.IO.Path.GetDirectoryName(dir)?.Replace('\\', '/'))
            yield return (dir.Length > 0 ? dir + "/" : "") + "_Imports.razor";
    }

    // Their text, together.
    static string ImportsOf(ProjectInfo project, string file) =>
        string.Concat(ImportsFilesOf(file).Select(f => project.ReadFile(f) + "\n"));

    // The _Imports.razor that gives the file's folder [AllowAnonymous], or null.
    static string? AnonymousImports(ProjectInfo project, string file) =>
        ImportsFilesOf(file).FirstOrDefault(f => project.ReadFile(f) is { } text
            && Regex.IsMatch(text, @"^[ \t]*@attribute\s+\[\s*(?:global::)?(?:Microsoft\.AspNetCore\.Authorization\.)?AllowAnonymous(?:Attribute)?\b", RegexOptions.Multiline));

    // The attribute lines a page has for its access: [Authorize…] and [AllowAnonymous], short or by namespace.
    static readonly Regex AccessLine = new(@"^[ \t]*@attribute\s+\[\s*(?:global::)?(?:Microsoft\.AspNetCore\.Authorization\.)?(?:Authorize|AllowAnonymous)(?:Attribute)?\b[^\]\r\n]*\][ \t]*\r?\n", RegexOptions.Multiline);

    /// <summary>
    /// izzy set --access: the page's attribute in place of the one it has (after its @page, @rendermode and
    /// @layout lines when it had none), and its nav link's Policy. An unneeded @using is left alone.
    /// </summary>
    public static Changeset SetPage(string path, string page, Access access, State state, bool fallback, List<string> warnings)
    {
        var project = state.Project;
        var nl = Newline(page);
        var lines = PageLines(access, state, path, fallback)
            // An @using the page has itself already.
            .Where(l => !l.StartsWith("@using ", StringComparison.Ordinal) || !Imported(page, l["@using ".Length..])).ToList();
        var existing = AccessLine.Matches(page);
        var edited = page;
        int at;
        if (existing.Count > 0)
        {
            at = existing[0].Index;
            for (var i = existing.Count - 1; i >= 0; i--) edited = edited.Remove(existing[i].Index, existing[i].Length);
        }
        else
        {
            var directives = Regex.Matches(page, @"^[ \t]*@(page|rendermode|layout)\b[^\r\n]*\r?\n", RegexOptions.Multiline);
            if (directives.Count == 0) throw new UsageException($"{path} has no @page line: --access is for a page, which has a route.");
            at = directives[^1].Index + directives[^1].Length;
        }
        // A policy's @using goes with the attribute, before it.
        edited = edited.Insert(Math.Min(at, edited.Length), string.Concat(lines.Select(l => l + nl)));
        var inserts = new List<TextInsert>();
        if (edited != page) inserts.Add(AppSettings.Replace(path, page, edited));
        if (page.Contains("izzy add crud", StringComparison.Ordinal))
            warnings.Add($"{path} is one of add crud's pages, whose export (and API) check access as add crud set it: run izzy add crud again with --access {access.Shown} to change them all.");

        // The nav link to the page's route, when the layout has one.
        var route = Regex.Match(page, @"^[ \t]*@page\s+""/?(?<r>[^""]*)""", RegexOptions.Multiline) is { Success: true } r ? r.Groups["r"].Value.TrimEnd('/') : null;
        var (navFile, nav) = Pages.Nav(project);
        nav ??= project.ReadFile(navFile);
        if (route is not null && !route.Contains('{') && nav is not null)
        {
            var link = Regex.Match(nav, $@"<NavItem\b[^>]*\bHref=""/?{Regex.Escape(route)}""[^>]*>", RegexOptions.IgnoreCase);
            if (link.Success)
            {
                var tag = Regex.Replace(link.Value, @"\s+Policy=""[^""]*""", "");
                var attribute = NavAttribute(access, state, navFile);
                if (attribute.Length > 0 && WithoutNavPolicy(project) is { } old)
                {
                    attribute = "";
                    warnings.Add(NavPolicyLeftOff(old, access.Policy!.Name, route));
                }
                // Last, before the tag's end, as add page writes it.
                if (attribute.Length > 0) tag = Regex.Replace(tag, @"\s*(/?)>$", m => attribute + (m.Groups[1].Value == "/" ? " />" : ">"));
                if (tag != link.Value) inserts.Add(AppSettings.Replace(navFile, nav, nav[..link.Index] + tag + nav[(link.Index + link.Length)..]));
            }
        }
        // A link izzy doesn't change (.NET's NavLink, which has no Policy): said, since it still shows to everyone,
        // unless it's inside an AuthorizeView already.
        if (route is not null && !route.Contains('{') && access.Kind != "Everyone" && !(nav is not null && Regex.IsMatch(nav, $@"<NavItem\b[^>]*\bHref=""/?{Regex.Escape(route)}""", RegexOptions.IgnoreCase)))
            foreach (var file in new[] { navFile, Pages.NavMenuFile(project, navFile) }.OfType<string>().Distinct())
                if (project.ReadFile(file) is { } menu && Regex.Match(menu, $@"<(?:NavLink|a)\b[^>]*\bhref=""/?{Regex.Escape(route)}""", RegexOptions.IgnoreCase) is { Success: true } other
                    && Regex.Matches(menu[..other.Index], "<AuthorizeView\\b").Count <= Regex.Matches(menu[..other.Index], "</AuthorizeView>").Count)
                {
                    warnings.Add($"{file}'s link to /{route} still shows to everyone: put it inside <AuthorizeView{(access.Policy is { } p ? $" Policy=\"@Policies.{p.Name}\"" : "")}>, so only people who can open the page see it.");
                    break;
                }
        return new Changeset { Creates = [], Inserts = inserts, Packages = [], Conflicts = [], Warnings = warnings, Settings = new Dictionary<string, string>(StringComparer.Ordinal) { ["Access"] = access.Shown } };
    }
}
