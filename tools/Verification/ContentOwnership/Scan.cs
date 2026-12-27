// Loaded by the verification process only. Use the Roslyn shipped with PowerShell 7.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Aura.Verification
{
    public sealed class OwnershipIssue
    {
        public string Rule { get; }
        public string Path { get; }
        public int Line { get; }
        public string Detail { get; }
        public string Key { get; }
        internal int Start { get; }

        internal OwnershipIssue(string path, string rule, SyntaxNode site, string detail)
        {
            Path = path;
            Rule = rule;
            Line = site.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
            Detail = detail;
            Start = site.SpanStart;
            // Pin the operation in its declaring member, independent of whitespace and line numbers.
            var member = site.AncestorsAndSelf().OfType<MemberDeclarationSyntax>().FirstOrDefault();
            var owner = member is MethodDeclarationSyntax method ? method.Identifier.ValueText :
                        member is PropertyDeclarationSyntax property ? property.Identifier.ValueText :
                        member is FieldDeclarationSyntax field ? field.Declaration.Variables.First().Identifier.ValueText :
                        member?.Kind().ToString() ?? "";
            var tokens = string.Join("\n", site.DescendantTokens().Select(t => t.Text));
            var bytes = Encoding.UTF8.GetBytes(owner + "\n" + tokens);
            Key = rule + "/" + Convert.ToHexString(SHA256.HashData(bytes)).Substring(0, 24);
        }
    }

    public static class ContentScanner
    {
        private static readonly HashSet<string> Publication = new HashSet<string>(StringComparer.Ordinal) {
            "RegisterContent", "UpdateContent", "SetCardTable", "UpdateCardOverride", "RegisterResource",
            "UpdateResource", "RegisterPresentation", "UpdatePresentation", "RegisterScheme", "RegisterSceneTools", "RegisterScenePresets",
            "RegisterCareerPortrait", "RegisterCharacterOrbit", "RegisterLibraryJson", "RegisterProjection",
            "RegisterLibrary", "RegisterNotation", "RegisterBattleOpening", "RegisterScenePortrait",
            "RegisterRouteStory", "RegisterAdventureBlessings"
        };
        private static readonly HashSet<string> Definitions = new HashSet<string>(StringComparer.Ordinal) {
            "PresentationDefinition", "ContentDefinition", "CardVisualMapping", "ResourceDescriptor", "WorkScheme",
            "BattleOpeningDefinition", "CareerPortraitDefinition", "CombatNotationDefinition", "CharacterOrbitDefinition",
            "TacticalSignal", "SceneComponent", "SceneTemplate", "CardTemplate", "WorkshopExamples"
        };
        private static readonly HashSet<string> DiskTypes = new HashSet<string>(StringComparer.Ordinal) {
            "File", "Directory", "FileStream", "FileInfo", "DirectoryInfo", "FileSystemWatcher",
            "DriveInfo", "RandomAccess", "FileSystemInfo"
        };
        private static readonly Regex PrivatePath = new Regex(@"(?:^|[\\/])Mods?Data(?:[\\/]|$)", RegexOptions.IgnoreCase);
        private static readonly Regex ProductKey = new Regex(@"^(?:Mods[/\\]|field:|tool:)?(Terrias|AuraTools)(?:$|[./\\_:]|Projection)", RegexOptions.IgnoreCase);
        private static readonly Regex ToolKey = new Regex(@"^(?:field:|tool:)(?!Core/|AuraTools/)[^:/\\]+[/\\]");
        private static readonly Regex ContentApi = new Regex(@"^Aura\.Core\.Api\.(Adventure|Combat|Companions|Content|Presentation|Rewards|Shop|Simulation|Workshop)(\.|$)");
        private static readonly HashSet<string> ToolActions = new HashSet<string>(StringComparer.Ordinal) {
            "IViewApi.RegisterView", "IViewApi.UpdateView", "IVisualPreferences.RegisterDressingRoom",
            "IChoiceApi.RegisterInspector", "IStartSelectionApi.RegisterRandomOption", "IConfiguredStartApi.RegisterProfile",
            "IConfiguredStartSupport.RegisterPreparation", "IRewardRefreshPolicy.RegisterRefreshLimit", "IAutoBattleApi.Register"
        };
        private static readonly HashSet<string> FileMethods = new[] { typeof(File), typeof(Directory) }
            .SelectMany(t => t.GetMethods()).Where(m => m.IsStatic).Select(m => m.Name).ToHashSet(StringComparer.Ordinal);

        // Bind ambiguous Register/Update calls to the actual contract. GUI, logging and local
        // editor helpers may use the same verb. Retain named checks on incomplete code.
        private static bool Publishes(SimpleNameSyntax name, SemanticModel model)
        {
            string id = name.Identifier.ValueText;
            if (!(Publication.Contains(id) ||
                id.StartsWith("Register",StringComparison.Ordinal) || id.StartsWith("Update",StringComparison.Ordinal))) return false;
            var info = model.GetSymbolInfo(name);
            if (info.Symbol != null)
                return info.Symbol is IMethodSymbol method && ContentApi.IsMatch(method.ContainingNamespace.ToDisplayString()) &&
                    !ToolActions.Contains(method.ContainingType.Name + "." + method.Name);
            if (!Publication.Contains(id)) return false;
            return info.CandidateSymbols.Any(s => s is IMethodSymbol) ||
                name.Parent is MemberAccessExpressionSyntax || name.Parent is MemberBindingExpressionSyntax ||
                name.Parent is InvocationExpressionSyntax;
        }

        // Bind the framework types even before a product build exists. A domain object called File,
        // an embedded resource stream and an in-memory writer are legal.
        private static bool IsDisk(ExpressionSyntax node, SemanticModel model)
        {
            var info = model.GetSymbolInfo(node);
            return info.Symbol != null ? IsDiskSymbol(info.Symbol) : info.CandidateSymbols.Any(IsDiskSymbol);
        }

        private static bool IsDiskSymbol(ISymbol symbol)
        {
            var type = symbol?.ContainingType;
            if (type?.ToDisplayString() == "System.Environment" && symbol.Name == "GetFolderPath") return true;
            if (type == null || type.ContainingNamespace?.ToDisplayString() != "System.IO") return false;
            if (DiskTypes.Contains(type.Name)) return true;
            if (type.Name == "Path") return symbol.Name == "GetTempFileName" || symbol.Name == "GetTempPath";
            if (type.Name != "StreamReader" && type.Name != "StreamWriter") return false;
            return symbol is IMethodSymbol method && method.MethodKind == MethodKind.Constructor &&
                   method.Parameters.Length > 0 && method.Parameters[0].Type.SpecialType == SpecialType.System_String;
        }

        private static SyntaxNode Site(SyntaxNode node)
        {
            return node.AncestorsAndSelf().FirstOrDefault(a => a.IsKind(SyntaxKind.EqualsExpression) ||
                a.IsKind(SyntaxKind.NotEqualsExpression) || a is InvocationExpressionSyntax ||
                a is BaseObjectCreationExpressionSyntax || a is StatementSyntax || a is SwitchExpressionArmSyntax ||
                a is ArrowExpressionClauseSyntax || a is EqualsValueClauseSyntax || a is MemberDeclarationSyntax) ?? node;
        }

        private static string TypeName(TypeSyntax type)
        {
            if (type is QualifiedNameSyntax q) return q.Right.Identifier.ValueText;
            if (type is SimpleNameSyntax name) return name.Identifier.ValueText;
            return "";
        }

        private static bool ProviderField(ExpressionSyntax expression)
        {
            if (expression is ParenthesizedExpressionSyntax group) return ProviderField(group.Expression);
            if (expression is MemberAccessExpressionSyntax access && access.Name.Identifier.ValueText == "Value")
                return ProviderField(access.Expression);
            var name = expression.GetLastToken().ValueText;
            return name.Equals("provider",StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("providerId",StringComparison.OrdinalIgnoreCase);
        }

        // Check direct provider dispatch even for a product that has never been installed.
        // A translated label or a comparison against another provider variable is not a fixed identity.
        private static bool ProviderComparison(SyntaxNode node)
        {
            while (node.Parent is ParenthesizedExpressionSyntax) node = node.Parent;
            if (node.Parent is BinaryExpressionSyntax comparison &&
                (comparison.IsKind(SyntaxKind.EqualsExpression) || comparison.IsKind(SyntaxKind.NotEqualsExpression)))
                return ProviderField(comparison.Left == node ? comparison.Right : comparison.Left);
            if (node.Parent is ArgumentSyntax arg && arg.Parent?.Parent is InvocationExpressionSyntax call &&
                call.Expression is MemberAccessExpressionSyntax equals && equals.Name.Identifier.ValueText == "Equals")
                return ProviderField(equals.Expression) || call.ArgumentList.Arguments.Any(a => a != arg && ProviderField(a.Expression));
            if (node.Parent is MemberAccessExpressionSyntax receiver && receiver.Name.Identifier.ValueText == "Equals" &&
                receiver.Parent is InvocationExpressionSyntax reverse)
                return reverse.ArgumentList.Arguments.Any(a => ProviderField(a.Expression));
            if (node.Parent is ConstantPatternSyntax constant)
            {
                PatternSyntax pattern = constant;
                while (pattern.Parent is PatternSyntax outer) pattern = outer;
                if (pattern.Parent is IsPatternExpressionSyntax test) return ProviderField(test.Expression);
                if (pattern.Parent is SwitchExpressionArmSyntax arm && arm.Parent is SwitchExpressionSyntax choice)
                    return ProviderField(choice.GoverningExpression);
                if (pattern.Parent is CasePatternSwitchLabelSyntax clause && clause.Parent?.Parent is SwitchStatementSyntax group)
                    return ProviderField(group.Expression);
            }
            if (node.Parent is CaseSwitchLabelSyntax label && label.Parent?.Parent is SwitchStatementSyntax statement)
                return ProviderField(statement.Expression);
            return false;
        }

        private static bool FixedProvider(SyntaxNode node, string role, string value) =>
            value != role && value is not ("Game" or "Core" or "Personal" or "Unknown") &&
            ProviderComparison(node) && Regex.IsMatch(value, @"^[A-Za-z][A-Za-z0-9._-]*$");

        // Avoid binding every runtime string concatenation in the host. Only expressions
        // assembled from literal parts or source constants can introduce a fixed key here.
        private static bool ConstantPart(ExpressionSyntax expression, HashSet<string> constants)
        {
            switch (expression) {
                case ParenthesizedExpressionSyntax group: return ConstantPart(group.Expression, constants);
                case BinaryExpressionSyntax sum when sum.IsKind(SyntaxKind.AddExpression):
                    return ConstantPart(sum.Left, constants) && ConstantPart(sum.Right, constants);
                case IdentifierNameSyntax name: return constants.Contains(name.Identifier.ValueText);
                case MemberAccessExpressionSyntax member: return constants.Contains(member.Name.Identifier.ValueText);
                default: return expression.IsKind(SyntaxKind.StringLiteralExpression);
            }
        }

        private static IEnumerable<OwnershipIssue> Inspect(string path, string role, SyntaxTree tree,
            SemanticModel model, HashSet<string> pins, HashSet<string> constants)
        {
            bool mod = role == "Terrias" || role == "AuraTools";
            foreach (var error in tree.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error))
                throw new InvalidDataException(path + " " + error);
            var seen = new HashSet<(string, int, int)>();
            foreach (var node in tree.GetRoot().DescendantNodes())
            {
                var site = node;
                string rule = null, detail = null;
                // Existing data-driven templates can grow without any change at the registration call.
                if (role == "AuraTools" && (node is MethodDeclarationSyntax || node is FieldDeclarationSyntax))
                {
                    string member = node is MethodDeclarationSyntax m ? m.Identifier.ValueText :
                        ((FieldDeclarationSyntax)node).Declaration.Variables.First().Identifier.ValueText;
                    if (pins.Contains(path + "#" + member))
                        yield return new OwnershipIssue(path, "ToolDeclaration", node, member);
                }
                if (node.IsKind(SyntaxKind.StringLiteralExpression) || node is InterpolatedStringTextSyntax ||
                    node.IsKind(SyntaxKind.AddExpression) && ConstantPart((ExpressionSyntax)node,constants))
                {
                    string value;
                    if (node.IsKind(SyntaxKind.AddExpression))
                    {
                        var constant = model.GetConstantValue(node);
                        if (!constant.HasValue) continue;
                        value = constant.Value as string;
                    }
                    else value = node.GetFirstToken().ValueText;
                    if (string.IsNullOrEmpty(value)) continue;
                    var match = ProductKey.Match(value);
                    if (match.Success && !match.Groups[1].Value.Equals(role, StringComparison.OrdinalIgnoreCase) ||
                        role == "AuraTools" && ToolKey.IsMatch(value) || FixedProvider(node,role,value))
                    {
                        rule = "ProviderKey";
                        detail = value;
                        site = Site(node);
                    }
                    if (mod && PrivatePath.IsMatch(value)) { rule = "ModDataPath"; detail = value; site = Site(node); }
                }
                else if (node is EnumMemberDeclarationSyntax item && role == "Core" && ProductKey.IsMatch(item.Identifier.ValueText))
                {
                    rule = "ProviderEnum"; detail = item.Identifier.ValueText;
                }
                else if (node is SimpleNameSyntax name)
                {
                    string id = name.Identifier.ValueText;
                    SyntaxNode reference = name.Parent is MemberAccessExpressionSyntax member && member.Name == name ? member : name;
                    if (constants.Contains(id) && ProviderComparison(reference) &&
                        model.GetConstantValue(reference) is { HasValue:true, Value:string key } && FixedProvider(reference,role,key))
                    {
                        rule = "ProviderKey"; detail = key; site = Site(reference);
                    }
                    if (role == "AuraTools" && Publishes(name,model))
                    {
                        rule = "ToolPublication"; detail = id; site = Site(node);
                    }
                    if (role == "Core" && id == "TryGetModOwnConfiguration")
                    {
                        rule = "PackageSetting"; detail = id; site = Site(node);
                    }
                }
                else if (node is BaseObjectCreationExpressionSyntax constructed && constructed.ArgumentList?.Arguments.Count == 1 &&
                    model.GetTypeInfo(constructed).Type?.ToDisplayString()=="Aura.Core.Api.Hosting.ProviderId" &&
                    model.GetConstantValue(constructed.ArgumentList.Arguments[0].Expression) is { HasValue:true, Value:string fixedId } &&
                    fixedId != role && fixedId is not ("Game" or "Core" or "Personal" or "Unknown"))
                {
                    rule = "ProviderKey"; detail = fixedId;
                }
                else if (role=="AuraTools" && node is ImplicitObjectCreationExpressionSyntax implicitObject &&
                    model.GetTypeInfo(implicitObject).ConvertedType is INamedTypeSymbol created && Definitions.Contains(created.Name))
                {
                    rule = "ToolDefinition"; detail = created.Name;
                }
                else if (node is ObjectCreationExpressionSyntax creation && role == "AuraTools" &&
                         Definitions.Contains(TypeName(creation.Type)))
                {
                    rule = "ToolDefinition"; detail = TypeName(creation.Type);
                }
                if (mod && node is ExpressionSyntax expr &&
                    (node is InvocationExpressionSyntax || node is BaseObjectCreationExpressionSyntax ||
                     node is IdentifierNameSyntax simple && !(node.Parent is MemberAccessExpressionSyntax) &&
                        !(node.Parent is InvocationExpressionSyntax) && FileMethods.Contains(simple.Identifier.ValueText) ||
                     node is MemberAccessExpressionSyntax access && !(access.Parent is InvocationExpressionSyntax call && call.Expression == access)) &&
                    IsDisk(expr, model))
                {
                    rule = "ModFileIO"; detail = node.ToString();
                }
                if (rule != null && seen.Add((rule, site.SpanStart, site.Span.Length)))
                    yield return new OwnershipIssue(path, rule, site, detail);
            }
        }

        public static OwnershipIssue[] Scan(string role, string[] names, string[] sources,
            string[] contracts = null, string[] declarations = null)
        {
            var pins = new HashSet<string>(declarations ?? Array.Empty<string>(), StringComparer.Ordinal);
            var symbols = new[] { "TRACE", "NETSTANDARD", "NETSTANDARD2_1", "NETSTANDARD2_1_OR_GREATER",
                "NETSTANDARD2_0_OR_GREATER", "NETSTANDARD1_6_OR_GREATER", "NETSTANDARD1_5_OR_GREATER",
                "NETSTANDARD1_4_OR_GREATER", "NETSTANDARD1_3_OR_GREATER", "NETSTANDARD1_2_OR_GREATER",
                "NETSTANDARD1_1_OR_GREATER", "NETSTANDARD1_0_OR_GREATER" };
            var references = new[] { typeof(object).Assembly, typeof(FileSystemWatcher).Assembly }
                .Distinct().Select(a => MetadataReference.CreateFromFile(a.Location)).ToArray();
            var results = new Dictionary<(string,string,int),OwnershipIssue>();
            var inputs = sources.Concat(contracts ?? Array.Empty<string>()).ToArray();
            foreach (string config in new[]{"RELEASE","DEBUG"})
            {
                var options = new CSharpParseOptions(LanguageVersion.CSharp10, preprocessorSymbols:symbols.Append(config));
                var trees = inputs.Select((text,i) => CSharpSyntaxTree.ParseText(text, options,
                    i < names.Length ? names[i] : "")).ToArray();
                var compilation = CSharpCompilation.Create("Audit", trees, references);
                var constants = trees.SelectMany(t => t.GetRoot().DescendantNodes().OfType<VariableDeclarationSyntax>())
                    .Where(v => v.Parent is FieldDeclarationSyntax f && f.Modifiers.Any(SyntaxKind.ConstKeyword) ||
                                v.Parent is LocalDeclarationStatementSyntax s && s.Modifiers.Any(SyntaxKind.ConstKeyword))
                    .SelectMany(v => v.Variables.Select(x => x.Identifier.ValueText)).ToHashSet(StringComparer.Ordinal);
                foreach (var tree in trees.Take(names.Length))
                    foreach (var issue in Inspect(tree.FilePath, role, tree, compilation.GetSemanticModel(tree), pins, constants))
                        results[(issue.Path,issue.Key,issue.Start)] = issue;
                if (!trees.Any(t => t.GetRoot().ContainsDirectives && t.GetRoot().DescendantTrivia()
                    .Any(a => a.IsKind(SyntaxKind.IfDirectiveTrivia)))) break;
            }
            return results.Values.ToArray();
        }
    }
}
