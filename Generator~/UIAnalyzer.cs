using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace RiseOn.UI.Generator {
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class UIAnalyzer : DiagnosticAnalyzer {
        private const string Help = "https://github.com/riseongamestudio/UI/blob/v1.0.0/Generator~/README.md#";
        private static readonly DiagnosticDescriptor creation = new(
            "RISEONUI101", "Create UI elements through UISdk",
            "{0} bypasses UI ownership; use {1}", "RiseOn.UI", DiagnosticSeverity.Warning, true,
            helpLinkUri: Help + "riseonui101");
        private static readonly DiagnosticDescriptor ownership = new(
            "RISEONUI102", "Release or transfer the created UI element",
            "Dispose the element from {0}, use a using declaration, or transfer its ownership",
            "RiseOn.UI", DiagnosticSeverity.Warning, true, helpLinkUri: Help + "riseonui102");
        private static readonly DiagnosticDescriptor transition = new(
            "RISEONUI103", "Allow the hide transition to finish before Dispose",
            "Dispose cuts the hide transition; await Hidden first if the transition should finish.",
            "RiseOn.UI", DiagnosticSeverity.Info, true, helpLinkUri: Help + "riseonui103");

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(creation, ownership, transition);

        public override void Initialize(AnalysisContext context) {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            context.RegisterCompilationStartAction(start => {
                // Exact assembly identities, never a consumer namespace/prefix exemption.
                if (start.Compilation.AssemblyName is "RiseOn.UI" or "RiseOn.UI.Editor" or "RiseOn.UI.Requirements" or "RiseOn.UI.Tests" or "RiseOn.UI.Editor.Tests"
                    or "RiseOn.UI.Scene" or "RiseOn.UI.Scene.Editor" or "RiseOn.UI.Scene.Tests" or "RiseOn.UI.Scene.Editor.Tests") return;
                var sdk = start.Compilation.GetTypeByMetadataName("RiseOn.UI.UISdk");
                if (sdk == null || sdk.ContainingAssembly.Name != "RiseOn.UI") return;
                var types = new ElementTypes(start.Compilation);
                var unityObject = start.Compilation.GetTypeByMetadataName("UnityEngine.Object");
                var addressables = start.Compilation.GetTypeByMetadataName("UnityEngine.AddressableAssets.Addressables");
                var disposeContract = start.Compilation.GetTypeByMetadataName("System.IDisposable")?.GetMembers("Dispose").OfType<IMethodSymbol>().SingleOrDefault();
                start.RegisterOperationAction(action => {
                    var call = (IInvocationOperation)action.Operation;
                    var method = call.TargetMethod;
                    if (Same(method.ContainingType, unityObject) && method.Name is "Instantiate" or "InstantiateAsync") {
                        // Only the original parameter identifies the prefab; positions/parents do not.
                        var original = call.Arguments.FirstOrDefault(a => a.Parameter?.Ordinal == 0)?.Value;
                        var element = PrefabType(original, types);
                        if (element != null) ReportCreation(action, call, types.Replacement(element));
                    } else if (Same(method.ContainingType, addressables) && method.Name is "InstantiateAsync" or "LoadAssetAsync") {
                        var element = method.TypeArguments.FirstOrDefault(types.IsElement)
                            ?? call.Arguments.Select(a => PrefabType(a.Value, types)).FirstOrDefault(t => t != null);
                        if (element != null) ReportCreation(action, call, types.Replacement(element));
                    }
                    if (Disposes(call, call.Instance?.Type, disposeContract) && types.IsOwned(call.Instance?.Type)) CheckTransition(action, call, types);
                }, OperationKind.Invocation);
                start.RegisterOperationAction(action => {
                    var awaited = (IAwaitOperation)action.Operation;
                    if (!IsCreate(awaited.Operation, sdk)) return;
                    var owner = awaited.SemanticModel.GetEnclosingSymbol(awaited.Syntax.SpanStart, action.CancellationToken);
                    CheckOwnership(action, awaited, Graph(awaited, owner, action.CancellationToken), unityObject, disposeContract);
                }, OperationKind.Await);
            });

            static ITypeSymbol PrefabType(IOperation value, ElementTypes types) {
                if (value == null) return null;
                value = Unwrap(value);
                if (types.IsElement(value.Type)) return value.Type;
                // A statically typed element's gameObject/transform is provable without asset inspection.
                if (value is IPropertyReferenceOperation property && property.Property.Name is "gameObject" or "transform"
                    && property.Property.ContainingNamespace.ToDisplayString() == "UnityEngine" && types.IsElement(property.Instance?.Type)) return property.Instance.Type;
                return null;
            }

            static void ReportCreation(OperationAnalysisContext context, IInvocationOperation call, string replacement) { context.ReportDiagnostic(Diagnostic.Create(creation, call.Syntax.GetLocation(), call.TargetMethod.ContainingType.Name + "." + call.TargetMethod.Name, replacement)); }

            static bool IsCreate(IOperation value, INamedTypeSymbol sdk) {
                return Unwrap(value) is IInvocationOperation call && Same(call.TargetMethod.ContainingType, sdk)
                && call.TargetMethod.Name is "CreateAsync" or "CreateToastAsync" or "CreateBusyIndicatorAsync";
            }

            static ControlFlowGraph Graph(IOperation body, ISymbol owner, System.Threading.CancellationToken token) {
                var root = body;
                while (root.Parent != null) root = root.Parent;
                ControlFlowGraph graph;
                if (root is IMethodBodyOperation method) graph = ControlFlowGraph.Create(method, token);
                else if (root is IConstructorBodyOperation constructor) graph = ControlFlowGraph.Create(constructor, token);
                else if (root is IBlockOperation block) graph = ControlFlowGraph.Create(block, token);
                else if (root is IFieldInitializerOperation field) graph = ControlFlowGraph.Create(field, token);
                else if (root is IPropertyInitializerOperation property) graph = ControlFlowGraph.Create(property, token);
                else return null;
                if (owner is IMethodSymbol owningMethod && owningMethod.MethodKind is not (MethodKind.LocalFunction or MethodKind.AnonymousFunction)) return graph;
                return Find(graph);

                ControlFlowGraph Find(ControlFlowGraph candidate) {
                    foreach (var local in candidate.LocalFunctions) {
                        var nested = candidate.GetLocalFunctionControlFlowGraph(local, token);
                        if (Same(local, owner)) return nested;
                        var found = Find(nested);
                        if (found != null) return found;
                    }
                    foreach (var op in candidate.Blocks.SelectMany(b => b.Operations.Concat(b.BranchValue == null ? Enumerable.Empty<IOperation>() : new[] { b.BranchValue })).SelectMany(All).OfType<IFlowAnonymousFunctionOperation>()) {
                        var nested = candidate.GetAnonymousFunctionControlFlowGraph(op, token);
                        if (Same(op.Symbol, owner)) return nested;
                        var found = Find(nested);
                        if (found != null) return found;
                    }
                    return null;
                }
            }

            static void CheckOwnership(OperationAnalysisContext context, IAwaitOperation awaited, ControlFlowGraph graph,
                INamedTypeSymbol unityObject, IMethodSymbol disposeContract) {
                if (graph == null) return;
                var original = graph.OriginalOperation is IAnonymousFunctionOperation anonymous ? anonymous.Body
                    : graph.OriginalOperation is ILocalFunctionOperation function ? function.Body : graph.OriginalOperation;
                var value = (IOperation)awaited;
                while (value.Parent is IConversionOperation or IParenthesizedOperation) value = value.Parent;
                var initialLocal = value.Parent switch {
                    IVariableInitializerOperation initializer when initializer.Parent is IVariableDeclaratorOperation declarator => declarator.Symbol,
                    ISimpleAssignmentOperation assignment when UnwrapOwner(assignment.Target) is ILocalReferenceOperation target => target.Local,
                    _ => null
                };
                // Ownership captured by a closure may be consumed later, outside this CFG.
                if (initialLocal != null && All(original).Any(op => (op is IAnonymousFunctionOperation or ILocalFunctionOperation)
                    && All(op).OfType<ILocalReferenceOperation>().Any(reference => Same(reference.Local, initialLocal)))) return;

                var operations = graph.Blocks.SelectMany(Operations).ToArray();
                var slots = operations.OfType<ILocalReferenceOperation>().Select(reference => (ISymbol)reference.Local)
                    .Concat(operations.OfType<IDeclarationPatternOperation>().Select(pattern => pattern.DeclaredSymbol))
                    .Concat(operations.OfType<IRecursivePatternOperation>().Select(pattern => pattern.DeclaredSymbol))
                    .Where(symbol => symbol != null).Distinct(SymbolEqualityComparer.Default)
                    .Select((symbol, index) => (symbol, index)).ToDictionary(pair => pair.symbol, pair => pair.index, SymbolEqualityComparer.Default);
                var captures = operations.OfType<IFlowCaptureOperation>().Select(capture => capture.Id)
                    .Concat(operations.OfType<IFlowCaptureReferenceOperation>().Select(capture => capture.Id)).Distinct()
                    .Select((capture, index) => (capture, index: index + slots.Count)).ToDictionary(pair => pair.capture, pair => pair.index);
                var empty = ImmutableHashSet<string>.Empty;
                var ownerPath = empty.Add("");
                var entry = ImmutableDictionary<int, ImmutableHashSet<string>>.Empty;
                foreach (var state in Follow(graph.Blocks[0], false, entry, null)) {
                    if (!state.Live) continue;
                    context.ReportDiagnostic(Diagnostic.Create(ownership, awaited.Syntax.GetLocation(),
                        ((IInvocationOperation)Unwrap(awaited.Operation)).TargetMethod.Name));
                    return;
                }

                IEnumerable<(bool Live, ImmutableDictionary<int, ImmutableHashSet<string>> Values)> Follow(BasicBlock start, bool live,
                    ImmutableDictionary<int, ImmutableHashSet<string>> values, ControlFlowRegion cleanup) {
                    var pending = new Queue<(BasicBlock Block, bool Live, ImmutableDictionary<int, ImmutableHashSet<string>> Values)>();
                    var seen = new HashSet<(int Block, bool Live, string Values)>();
                    pending.Enqueue((start, live, values));
                    while (pending.Count > 0) {
                        context.CancellationToken.ThrowIfCancellationRequested();
                        var item = pending.Dequeue();
                        if (!item.Block.IsReachable || !seen.Add((item.Block.Ordinal, item.Live, string.Join(";", item.Values.OrderBy(pair => pair.Key)
                            .Select(pair => pair.Key + ":" + string.Join(",", pair.Value.OrderBy(path => path, StringComparer.Ordinal))))))) continue;
                        var owned = item.Live;
                        var bindings = item.Values;
                        foreach (var op in Operations(item.Block)) {
                            if (op is IAwaitOperation acq && acq.Syntax == awaited.Syntax) {
                                owned = true;
                                bindings = entry;
                            }
                            if (!owned) continue;
                            switch (op) {
                                case IFlowCaptureOperation capture:
                                    Bind(captures[capture.Id], Value(capture.Value, bindings), ref bindings);
                                    break;
                                case IInvocationOperation call:
                                    if (Disposes(call, awaited.Type, disposeContract) && Value(call.Instance, bindings).Contains("")) owned = false;
                                    break;
                                case IArgumentOperation argument:
                                    // Passing the tracked value transfers ownership regardless of
                                    // the callee's spelling. Only disposal of the tracked receiver
                                    // requires the IDisposable symbol check above.
                                    if (Value(argument.Value, bindings).Count > 0) owned = false;
                                    break;
                                case ISimpleAssignmentOperation store:
                                    Assign(store.Target, Value(store.Value, bindings), ref bindings, ref owned);
                                    break;
                                case IDeconstructionAssignmentOperation deconstruction:
                                    Assign(deconstruction.Target, Value(deconstruction.Value, bindings), ref bindings, ref owned);
                                    break;
                            }
                        }
                        if (item.Block.Kind is BasicBlockKind.Exit) { yield return (owned, bindings); continue; }
                        foreach (var edge in new[] { item.Block.FallThroughSuccessor, item.Block.ConditionalSuccessor }) {
                            if (edge == null) continue;
                            var branchTrue = ReferenceEquals(edge, item.Block.ConditionalSuccessor) == (item.Block.ConditionKind is ControlFlowConditionKind.WhenTrue);
                            var nextOwned = owned;
                            var nextBindings = bindings;
                            if (item.Block.ConditionKind is not ControlFlowConditionKind.None) {
                                if (item.Block.BranchValue?.ConstantValue is { HasValue: true, Value: bool constant } && branchTrue != constant) continue;
                                var condition = UnwrapOwner(item.Block.BranchValue);
                                var outcome = branchTrue;
                                while (condition is IUnaryOperation { OperatorKind: UnaryOperatorKind.Not, OperatorMethod: null } unary) {
                                    condition = UnwrapOwner(unary.Operand);
                                    outcome = !outcome;
                                }
                                (bool Null, bool? NonNull)? match = null;
                                if (condition is IIsNullOperation test && IsOwner(test.Operand, bindings)) match = (true, false);
                                if (condition is IIsTypeOperation typeTest && IsOwner(typeTest.ValueOperand, bindings))
                                    match = (typeTest.IsNegated, context.Compilation.ClassifyCommonConversion(awaited.Type, typeTest.TypeOperand).IsImplicit ? !typeTest.IsNegated : (bool?)null);
                                if (condition is IBinaryOperation binary && binary.OperatorKind is BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals
                                    && (binary.OperatorMethod == null || Same(binary.OperatorMethod.ContainingType, unityObject))
                                    && (IsOwner(binary.LeftOperand, bindings) && IsNull(binary.RightOperand)
                                        || IsOwner(binary.RightOperand, bindings) && IsNull(binary.LeftOperand))) {
                                    var equal = binary.OperatorKind is BinaryOperatorKind.Equals;
                                    match = (equal, !equal);
                                }
                                if (condition is IConversionOperation conversion && conversion.OperatorMethod?.Name == "op_Implicit"
                                    && Same(conversion.OperatorMethod.ContainingType, unityObject) && conversion.Type.SpecialType is SpecialType.System_Boolean
                                    && IsOwner(conversion.Operand, bindings)) match = (false, true);
                                if (condition is IUnaryOperation unityNot && unityNot.OperatorMethod?.Name == "op_LogicalNot"
                                    && Same(unityNot.OperatorMethod.ContainingType, unityObject) && IsOwner(unityNot.Operand, bindings)) match = (true, false);
                                if (condition is IIsPatternOperation pattern && IsOwner(pattern.Value, bindings)) {
                                    match = PatternMatch(pattern.Pattern, awaited.Type, context.Compilation);
                                    PatternAliases(pattern.Pattern, outcome, ref nextBindings);
                                }
                                if (match is { } result && result.NonNull is bool nonNull && nonNull != outcome) {
                                    if (result.Null != outcome) continue;
                                    nextOwned = false;
                                }
                            }
                            if (edge.Semantics is ControlFlowBranchSemantics.Return && Value(item.Block.BranchValue, bindings).Count > 0) nextOwned = false;
                            IEnumerable<(bool Live, ImmutableDictionary<int, ImmutableHashSet<string>> Values)> states = new[] { (nextOwned, nextBindings) };
                            foreach (var region in edge.FinallyRegions)
                                states = states.SelectMany(state => Follow(graph.Blocks[region.FirstBlockOrdinal], state.Live, state.Values, region));
                            foreach (var state in states) {
                                if (edge.Destination != null) pending.Enqueue((edge.Destination, state.Live, state.Values));
                                else if (edge.Semantics is ControlFlowBranchSemantics.StructuredExceptionHandling && cleanup != null
                                    || edge.Semantics is ControlFlowBranchSemantics.Throw or ControlFlowBranchSemantics.Rethrow)
                                    yield return state;
                            }
                        }
                    }
                }

                ImmutableHashSet<string> Value(IOperation operation, ImmutableDictionary<int, ImmutableHashSet<string>> values) {
                    switch (UnwrapOwner(operation)) {
                        case ILocalReferenceOperation reference:
                            return values.TryGetValue(slots[reference.Local], out var local) ? local : empty;
                        case IFlowCaptureReferenceOperation reference:
                            return values.TryGetValue(captures[reference.Id], out var capture) ? capture : empty;
                        case IAwaitOperation acquire when acquire.Syntax == awaited.Syntax:
                            return ownerPath;
                        case ITupleOperation tuple:
                            var result = empty;
                            for (var i = 0; i < tuple.Elements.Length; ++i) {
                                var segment = i + ".";
                                result = result.Union(Value(tuple.Elements[i], values).Select(path => segment + path));
                            }
                            return result;
                        case IFieldReferenceOperation field when field.Field.CorrespondingTupleField is { } corresponding:
                            var fields = field.Field.ContainingType.TupleElements;
                            for (var i = 0; i < fields.Length; ++i) {
                                if (Same(fields[i].CorrespondingTupleField, corresponding)) return At(Value(field.Instance, values), i);
                            }
                            break;
                    }
                    return empty;
                }

                void Assign(IOperation target, ImmutableHashSet<string> paths, ref ImmutableDictionary<int, ImmutableHashSet<string>> bindings, ref bool live) {
                    switch (UnwrapOwner(target)) {
                        case IDeclarationExpressionOperation declaration:
                            Assign(declaration.Expression, paths, ref bindings, ref live);
                            break;
                        case ILocalReferenceOperation local:
                            Bind(slots[local.Local], paths, ref bindings);
                            break;
                        case ITupleOperation tuple:
                            for (var i = 0; i < tuple.Elements.Length; ++i) Assign(tuple.Elements[i], At(paths, i), ref bindings, ref live);
                            break;
                        case IFieldReferenceOperation:
                        case IPropertyReferenceOperation:
                        case IArrayElementReferenceOperation:
                            if (paths.Count > 0) live = false;
                            break;
                    }
                }

                bool IsOwner(IOperation operation, ImmutableDictionary<int, ImmutableHashSet<string>> values) => Value(operation, values).Contains("");

                void PatternAliases(IPatternOperation pattern, bool outcome, ref ImmutableDictionary<int, ImmutableHashSet<string>> bindings) {
                    if (pattern is INegatedPatternOperation negated) { PatternAliases(negated.Pattern, !outcome, ref bindings); return; }
                    if (pattern is IBinaryPatternOperation binary && binary.OperatorKind is BinaryOperatorKind.And && outcome) {
                        PatternAliases(binary.LeftPattern, true, ref bindings);
                        PatternAliases(binary.RightPattern, true, ref bindings);
                        return;
                    }
                    var declared = pattern switch {
                        IDeclarationPatternOperation declaration => declaration.DeclaredSymbol,
                        IRecursivePatternOperation recursive => recursive.DeclaredSymbol,
                        _ => null
                    };
                    if (outcome && declared != null) Bind(slots[declared], ownerPath, ref bindings);
                }

                static IEnumerable<IOperation> Operations(BasicBlock block) =>
                    block.Operations.SelectMany(Walk).Concat(block.BranchValue == null ? Enumerable.Empty<IOperation>() : Walk(block.BranchValue));

                static bool IsNull(IOperation operation) => operation.ConstantValue is { HasValue: true, Value: null };

                static ImmutableHashSet<string> At(ImmutableHashSet<string> paths, int slot) {
                    var prefix = slot + ".";
                    return paths.Where(path => path.StartsWith(prefix, StringComparison.Ordinal)).Select(path => path.Substring(prefix.Length)).ToImmutableHashSet();
                }

                static void Bind(int slot, ImmutableHashSet<string> paths, ref ImmutableDictionary<int, ImmutableHashSet<string>> bindings) {
                    bindings = paths.Count is 0 ? bindings.Remove(slot) : bindings.SetItem(slot, paths);
                }

                static (bool Null, bool? NonNull) PatternMatch(IPatternOperation pattern, ITypeSymbol actualType, Compilation compilation) {
                    if (pattern is INegatedPatternOperation negated) {
                        var nested = PatternMatch(negated.Pattern, actualType, compilation);
                        return (!nested.Null, nested.NonNull is bool nonNull ? !nonNull : (bool?)null);
                    }
                    if (pattern is IConstantPatternOperation constant && constant.Value.ConstantValue is { HasValue: true, Value: null }) return (true, false);
                    if (pattern is IDiscardPatternOperation) return (true, true);
                    if (pattern is IDeclarationPatternOperation declaration) {
                        var covers = declaration.MatchesNull || compilation.ClassifyCommonConversion(actualType, declaration.MatchedType).IsImplicit;
                        return (declaration.MatchesNull, covers ? true : (bool?)null);
                    }
                    if (pattern is ITypePatternOperation type) return (false, compilation.ClassifyCommonConversion(actualType, type.MatchedType).IsImplicit ? true : (bool?)null);
                    if (pattern is IRecursivePatternOperation recursive) return (false,
                        recursive.DeconstructionSubpatterns.Length is 0 && recursive.PropertySubpatterns.Length is 0
                            && (recursive.MatchedType == null || compilation.ClassifyCommonConversion(actualType, recursive.MatchedType).IsImplicit) ? true : (bool?)null);
                    if (pattern is IBinaryPatternOperation binary) {
                        var left = PatternMatch(binary.LeftPattern, actualType, compilation);
                        var right = PatternMatch(binary.RightPattern, actualType, compilation);
                        if (binary.OperatorKind is BinaryOperatorKind.And) return (left.Null && right.Null,
                            left.NonNull is false || right.NonNull is false ? false : left.NonNull is true && right.NonNull is true ? true : (bool?)null);
                        if (binary.OperatorKind is BinaryOperatorKind.Or) return (left.Null || right.Null,
                            left.NonNull is true || right.NonNull is true ? true : left.NonNull is false && right.NonNull is false ? false : (bool?)null);
                    }
                    return (false, null);
                }
            }

            static bool Disposes(IInvocationOperation call, ITypeSymbol owner, IMethodSymbol contract) {
                var method = call.TargetMethod;
                if (call.Instance == null || method.IsStatic || method.Arity != 0 || method.Parameters.Length != 0 || method.Name != "Dispose") return false;
                if (Same(method, contract)) return true;
                if (contract == null || owner is not INamedTypeSymbol named) return false;
                var implementation = named.FindImplementationForInterfaceMember(contract) as IMethodSymbol;
                if (implementation == null) return false;
                if (method.ContainingType.TypeKind is TypeKind.Interface)
                    return Same(named.FindImplementationForInterfaceMember(method), implementation);
                for (var current = implementation; current != null; current = current.OverriddenMethod)
                    if (Same(current.OriginalDefinition, method.OriginalDefinition)) return true;
                return false;
            }

            static IOperation UnwrapOwner(IOperation value) {
                while (value is IConversionOperation cast && cast.OperatorMethod == null
                    && (!cast.IsTryCast || cast.Conversion.IsImplicit) || value is IParenthesizedOperation) {
                    value = value is IConversionOperation conversion ? conversion.Operand : ((IParenthesizedOperation)value).Operand;
                }
                return value;
            }

            static void CheckTransition(OperationAnalysisContext context, IInvocationOperation dispose, ElementTypes types) {
                if (dispose.Instance == null || Receiver(dispose.Instance) is not ISymbol receiver) return;
                if (dispose.Syntax.Parent is not ExpressionStatementSyntax statement || statement.Parent is not BlockSyntax block) return;
                var index = block.Statements.IndexOf(statement);
                if (index < 1 || block.Statements[index - 1] is not ExpressionStatementSyntax previous) return;
                var model = dispose.SemanticModel;
                if (model.GetOperation(previous.Expression, context.CancellationToken) is not IInvocationOperation close
                    || close.TargetMethod.Name is not ("Close" or "Hide") || close.Instance == null
                    || !Same(Receiver(close.Instance), receiver) || !types.IsOwned(close.TargetMethod.ContainingType)) return;
                if (close.Arguments.Any(a => a.Parameter?.Name == "instant" && a.Value.ConstantValue.HasValue && Equals(a.Value.ConstantValue.Value, true))) return;
                var comments = previous.GetLeadingTrivia().Concat(previous.GetTrailingTrivia()).Concat(statement.GetLeadingTrivia()).Concat(statement.GetTrailingTrivia());
                if (comments.Any(t => (t.IsKind(SyntaxKind.SingleLineCommentTrivia) || t.IsKind(SyntaxKind.MultiLineCommentTrivia))
                    && t.ToString().IndexOf("riseon-ui: instant-dispose", StringComparison.OrdinalIgnoreCase) >= 0)) return;
                context.ReportDiagnostic(Diagnostic.Create(transition, dispose.Syntax.GetLocation()));

                static ISymbol Receiver(IOperation value) {
                    return Unwrap(value) switch {
                        ILocalReferenceOperation local => local.Local,
                        IParameterReferenceOperation parameter => parameter.Parameter,
                        _ => null // Mutable fields/properties and aliases are intentionally not guessed.
                    };
                }
            }

            static IOperation Unwrap(IOperation value) {
                while (value is IConversionOperation cast && cast.IsImplicit || value is IParenthesizedOperation) {
                    value = value is IConversionOperation conversion ? conversion.Operand : ((IParenthesizedOperation)value).Operand;
                }
                return value;
            }
        }

        private static bool Same(ISymbol left, ISymbol right) => left != null && right != null && SymbolEqualityComparer.Default.Equals(left, right);

        // ChildOperations and CFG are public Roslyn APIs. Nested bodies own their analysis.
        private static IEnumerable<IOperation> Walk(IOperation operation) {
            if (operation is IAnonymousFunctionOperation or ILocalFunctionOperation) yield break;
            foreach (var child in operation.ChildOperations) foreach (var nested in Walk(child)) yield return nested;
            yield return operation;
        }
        private static IEnumerable<IOperation> All(IOperation operation) {
            yield return operation;
            foreach (var child in operation.ChildOperations) foreach (var nested in All(child)) yield return nested;
        }

        private sealed class ElementTypes {
            private readonly INamedTypeSymbol panel, hud, widget, toast, busyIndicator;
            internal ElementTypes(Compilation compilation) {
                panel = compilation.GetTypeByMetadataName("RiseOn.UI.IPanel");
                hud = compilation.GetTypeByMetadataName("RiseOn.UI.Hud");
                widget = compilation.GetTypeByMetadataName("RiseOn.UI.Widget");
                toast = compilation.GetTypeByMetadataName("RiseOn.UI.Toast");
                busyIndicator = compilation.GetTypeByMetadataName("RiseOn.UI.BusyIndicator");
            }
            private static bool Is(ITypeSymbol type, INamedTypeSymbol expected, HashSet<ITypeSymbol> visited = null) {
                if (type == null || expected == null) return false;
                if (Same(type, expected) || type.AllInterfaces.Any(i => Same(i, expected))) return true;
                if (type is ITypeParameterSymbol parameter) {
                    visited ??= new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
                    if (!visited.Add(type)) return false;
                    if (parameter.ConstraintTypes.Any(t => Is(t, expected, visited))) return true;
                }
                for (var current = type.BaseType; current != null; current = current.BaseType) if (Same(current, expected)) return true;
                return false;
            }
            internal bool IsOwned(ITypeSymbol type) => Is(type, panel) || Is(type, toast) || Is(type, busyIndicator);
            internal bool IsElement(ITypeSymbol type) => IsOwned(type) || Is(type, hud) || Is(type, widget);
            internal string Replacement(ITypeSymbol type) => Is(type, toast) ? "UISdk.CreateToastAsync<TToast>()" : Is(type, busyIndicator) ? "UISdk.CreateBusyIndicatorAsync<TBusyIndicator>()"
                : Is(type, hud) ? "UISdk.ShowHud<THud>()" : Is(type, widget) ? "Widget declarations on panels or Hud" : "UISdk.CreateAsync<TPanel>()";
        }
    }
}