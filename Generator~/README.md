# Analyzers

[Package overview](../README.md)

`Runtime/Generator/RiseOnUIGenerator.dll` contains two group generators, three ownership analyzers, and a limited code fix. The RoslynAnalyzer label enables discovery; the DLL is excluded from runtime platforms. No extra runtime DLL is needed. The analyzer uses resolved symbols, ignores generated code, and exempts only this package's runtime/Editor/test assemblies, including Scene. A consumer merely named with the RiseOn.UI prefix is not exempt.

| Code | Default severity | Meaning |
|---|---|---|
| RISEONUI101 | Warning | Create catalog elements through UI APIs to preserve resource ownership |
| RISEONUI102 | Warning | Release or transfer ownership of a local receiving an awaited Create result |
| RISEONUI103 | Info | Dispose immediately after Close/Hide cuts off the hide transition |

## RISEONUI101

This reports `UnityEngine.Object.Instantiate` when the original's static type implements IPanel or derives from Hud, Widget, Toast, or BusyIndicator. Generic constraints and direct prefab.gameObject/prefab.transform access from such receivers are included. Type-erasing casts, GameObject/Component values of unknown origin, asset keys, and alias provenance are not inferred.

`Addressables.LoadAssetAsync<T>` for an element T and `Addressables.InstantiateAsync` with a resolved element argument also report. A string/address/GUID alone cannot identify the type; Unity's nongeneric InstantiateAsync has no element type argument to inspect.

Use UISdk.CreateAsync, CreateToastAsync, CreateBusyIndicatorAsync, or ShowHud; Widgets are declared on their owners. There is no code fix because the analyzer cannot choose registration, asynchronous signatures, or lifetime for the caller.

## RISEONUI102

Callers own awaited Create results from the three APIs above. Public IOperation/control-flow graphs follow locals through modeled branches, loops, returns, and explicit throws. A diagnostic reports when an exit retains ownership or a result is discarded. Dispose, using, return, field/property/array storage, argument passing, Collection.Add, and indexer assignment count as release/transfer. Passing the tracked value as an argument transfers ownership regardless of the callee's name, including Dispose helpers. Disposal of the tracked receiver requires the actual IDisposable symbol; `p.Dispose(int)` does not release it. ShowHud sessions and ShowFloatText handles are outside this rule.

This analysis is lighter than CA2000, but tracks aliases, tuple/deconstruction, and finally regions along execution paths represented by the CFG. Aliases no longer erase provenance. Proven transfer in branches/finally is counted; a conditional finally with a path retaining ownership reports RISEONUI102. Remaining limits are closures, implicit exception exits, interprocedural flow, and awaitable wrappers. In particular, **a closure capture through a deconstructed tuple is not yet recognized as an ownership transfer** (R4-1, accepted known false positive). Nested async lambdas/local functions have separate CFGs, but complex captures, unrepresented exits, and callees that merely borrow arguments remain limitations.

The IDE code fix adds using only to an awaited single-variable declaration that is the last statement in its block and whose static type implements IDisposable. There is no Fix All. Other declarations, discards, and complex lifetimes require caller changes. An IPanel constraint alone does not guarantee IDisposable, so no automatic fix is offered.

## RISEONUI103

Adjacent Close()/Hide() then Dispose() statements on the same local/parameter report that Dispose cuts off the hide transition. Keep the Open/Show session and await Hidden before Dispose when the exit should be visible. Hidden belongs to the session.

Intervening statements/awaits, different receivers, mutable fields/properties, and Close with instant: true are outside this narrow rule. An adjacent `// riseon-ui: instant-dispose` comment records intentional immediate disposal. No code fix can select the session or animation intent.

An intentional suppression, compiled independently:

```csharp
using RiseOn.UI;
public static class ImmediateDisposalExample {
    public static void Finish(Popup panel) {
#pragma warning disable RISEONUI103
        panel.Close();
        panel.Dispose();
#pragma warning restore RISEONUI103
    }
}
```

## Configuration

IDE/build hosts supporting .editorconfig can set severity:

```ini
[*.cs]
dotnet_diagnostic.RISEONUI102.severity = none
```

Unity 6000.7.0f1 used for verification does not automatically forward a fixture's .editorconfig. Use pragma or an `<AssemblyName>.ruleset` beside the asmdef:

```xml
<RuleSet Name="UI analyzer settings" ToolsVersion="15.0">
  <Rules AnalyzerId="RiseOnUIGenerator" RuleNamespace="RiseOn.UI.Generator">
    <Rule Id="RISEONUI102" Action="None" />
  </Rules>
</RuleSet>
```

The shipped severity of RISEONUI103 remains Info. Do not disable every rule for all consumers merely to hide ownership errors.

## Build and verification

Maintainers restore locked packages for RiseOnUIGenerator.csproj and Tests/AnalyzerChecks.csproj. `build.sh` uses the Unity 6000.7.0f1 compiler, netstandard 2.0, and Roslyn 4.3.0; NUGET/NUGET_PACKAGES select the restored cache. The build packages analyzer, code fix, and generators into one deterministic DLL and preserves its .meta GUID. Workspaces/Composition serve only the IDE fix and are not copied into runtime.

Console checks need SDK 8.0.428. Pass the XML path and optional shipped DLL path to check that exact binary. Use temporary DOTNET_CLI_HOME/cache and process-local DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=false, DOTNET_GENERATE_ASPNET_CERTIFICATE=false, DOTNET_NOLOGO=1, and DOTNET_CLI_TELEMETRY_OPTOUT=1. Build from two independent source directories and compare SHA-256 for determinism.
