using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using RiseOn.UI.Generator;

internal static class Program {
    private static readonly MetadataReference[] framework = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p)).ToArray();
    private static readonly List<XElement> results = new();
    private static MetadataReference unity, addressables, pack;
    private static DiagnosticAnalyzer analyzer = new UIAnalyzer();
    private static CodeFixProvider codeFix = new UIOwnershipCodeFix();
    private const string Imports = "using System; using System.Collections.Generic; using System.Threading.Tasks; using RiseOn.UI; using UnityEngine; using UnityEngine.AddressableAssets; ";
    private const string Types = "class P : Popup { public object DismissResult; public string name; public P Member; } class DerivedP : P {} class T : Toast {} class B : BusyIndicator {} class H : Hud {} class W : Widget {} ";
    private static async Task<int> Main(string[] args) {
        var total = Stopwatch.StartNew();
        if (args.Length > 1) {
            var shipped = System.Reflection.Assembly.LoadFrom(Path.GetFullPath(args[1]));
            analyzer = (DiagnosticAnalyzer)Activator.CreateInstance(shipped.GetType("RiseOn.UI.Generator.UIAnalyzer"));
            codeFix = (CodeFixProvider)Activator.CreateInstance(shipped.GetType("RiseOn.UI.Generator.UIOwnershipCodeFix"));
        }
        unity = Reference("UnityEngine.CoreModule", @"
namespace UnityEngine {
 public class Object { public static T Instantiate<T>(T original) where T:Object => original; public static Object Instantiate(Object original, object parent) => original; public static T Instantiate<T>(T original, object position, object rotation) where T:Object => original;
 public static System.Threading.Tasks.Task<T[]> InstantiateAsync<T>(T original, object parent = null) where T:Object => null;
 public static implicit operator bool(Object value) => value is not null;
 public static bool operator !(Object value) => value is null;
 public static bool operator ==(Object left, Object right) => ReferenceEquals(left, right);
 public static bool operator !=(Object left, Object right) => !ReferenceEquals(left, right);
 public override bool Equals(object value) => ReferenceEquals(this, value);
 public override int GetHashCode() => base.GetHashCode(); }
 public class GameObject : Object {} public class Transform : Component {}
 public class Component : Object { public GameObject gameObject => null; public Transform transform => null; }
}");
        addressables = Reference("Unity.Addressables", @"
namespace UnityEngine.AddressableAssets { public static class Addressables {
 public static System.Threading.Tasks.Task<T> LoadAssetAsync<T>(object key) => null;
 public static System.Threading.Tasks.Task<UnityEngine.GameObject> InstantiateAsync(object key) => null;
} }", unity);
        pack = Reference("RiseOn.UI", @"
namespace RiseOn.UI {
 public interface IPanel { void Close(); void Close(bool instant); void Dispose(); }
 public class Popup : UnityEngine.Component, IPanel, System.IDisposable { public void Close() {} public void Close(bool instant) {} public void Dispose() {} public UISession Open() => null; }
 public class Hud : UnityEngine.Component {} public class Widget : UnityEngine.Component {}
 public class Toast : UnityEngine.Component, System.IDisposable { public void Hide() {} public void Dispose() {} public UISession Show() => null; }
 public class BusyIndicator : UnityEngine.Component, System.IDisposable { public void Hide() {} public void Dispose() {} public UISession Show() => null; }
 public class UISession { public System.Threading.Tasks.Task<bool> Hidden => null; }
 public struct FloatTextHandle {}
 public static class UISdk {
 public static System.Threading.Tasks.Task<T> CreateAsync<T>() where T:UnityEngine.Component,IPanel => null;
 public static System.Threading.Tasks.Task<T> CreateToastAsync<T>() where T:Toast => null;
 public static System.Threading.Tasks.Task<T> CreateBusyIndicatorAsync<T>() where T:BusyIndicator => null;
 public static UISession ShowHud<T>() where T:Hud => null;
 public static FloatTextHandle ShowFloatText() => default;
 }
}", unity);

        await Case("typed instantiate", "void M(P p) { UnityEngine.Object.Instantiate(p); }", "RISEONUI101");
        await Case("all element kinds", "void M(H h,W w,T t,B b) { UnityEngine.Object.Instantiate(h); UnityEngine.Object.Instantiate(w); UnityEngine.Object.Instantiate(t); UnityEngine.Object.Instantiate(b); }", "RISEONUI101", 4);
        await Case("non generic overload", "void M(P p) { UnityEngine.Object.Instantiate(p, null); }", "RISEONUI101");
        await Case("position overload", "void M(P p) { UnityEngine.Object.Instantiate(p, null, null); }", "RISEONUI101");
        await Case("static prefab gameObject", "void M(P p) { UnityEngine.Object.Instantiate(p.gameObject); }", "RISEONUI101");
        await Case("static prefab transform", "void M(P p) { UnityEngine.Object.Instantiate(p.transform); }", "RISEONUI101");
        await Case("explicit cast erases type", "void M(P p) { UnityEngine.Object.Instantiate((UnityEngine.Object)p); }");
        await Case("unknown prefab not guessed", "void M(GameObject p, Component c) { UnityEngine.Object.Instantiate(p); UnityEngine.Object.Instantiate(c); }");
        await Case("ordinary object", "void M(UnityEngine.Object p) { UnityEngine.Object.Instantiate(p); }");
        await Case("generic constraint", "void M<U>(U p) where U:Popup { UnityEngine.Object.Instantiate(p); }", "RISEONUI101");
        await Case("invalid circular constraints do not crash", "void M<U,V>(U p) where U:UnityEngine.Object,V where V:U { UnityEngine.Object.Instantiate(p); }", invalid: true);
        await Case("addressable typed asset", "void M() { Addressables.LoadAssetAsync<P>(\"p\"); }", "RISEONUI101");
        await Case("addressable typed key", "void M(P p) { Addressables.InstantiateAsync(p); }", "RISEONUI101");
        await Case("addressable unknown key", "void M() { Addressables.InstantiateAsync(\"p\"); Addressables.LoadAssetAsync<GameObject>(\"p\"); }");
        await Case("consumer prefix is not exempt", "void M(P p) { UnityEngine.Object.Instantiate(p); }", "RISEONUI101", assembly: "RiseOn.UI.Consumer");
        foreach (var name in new[] { "RiseOn.UI", "RiseOn.UI.Editor", "RiseOn.UI.Requirements", "RiseOn.UI.Tests", "RiseOn.UI.Editor.Tests", "RiseOn.UI.Scene", "RiseOn.UI.Scene.Editor", "RiseOn.UI.Scene.Tests", "RiseOn.UI.Scene.Editor.Tests" })
            await Case("exempt " + name, "void M(P p) { UnityEngine.Object.Instantiate(p); }", assembly: name);
        await Case("pragma", "void M(P p) {\n#pragma warning disable RISEONUI101\nUnityEngine.Object.Instantiate(p);\n#pragma warning restore RISEONUI101\n}");
        await Case("sdk method lookalike", "class Other { public static Task<P> CreateAsync() => null; } async Task M() { var p = await Other.CreateAsync(); }");
        await Case("leaked panel", "async Task M() { var p = await UISdk.CreateAsync<P>(); }", "RISEONUI102");
        await Case("leaked toast", "async Task M() { var p = await UISdk.CreateToastAsync<T>(); }", "RISEONUI102");
        await Case("leaked BusyIndicator", "async Task M() { var p = await UISdk.CreateBusyIndicatorAsync<B>(); }", "RISEONUI102");
        await Case("discarded await", "async Task M() { await UISdk.CreateAsync<P>(); }", "RISEONUI102");
        await Case("explicit discard", "async Task M() { _ = await UISdk.CreateAsync<P>(); }", "RISEONUI102");
        await Case("assignment leak", "async Task M() { P p; p = await UISdk.CreateAsync<P>(); }", "RISEONUI102");
        await Case("dispose", "async Task M() { var p = await UISdk.CreateAsync<P>(); p.Dispose(); }");
        await Case("static disposer named Dispose transfers ownership", "void Dispose(P value) { value.Dispose(); } async Task M() { var p = await UISdk.CreateAsync<P>(); Dispose(p); }");
        await Case("instance disposer named Dispose transfers ownership", "class Sink { public void Dispose(P value) { value.Dispose(); } } async Task M() { var p = await UISdk.CreateAsync<P>(); new Sink().Dispose(p); }");
        await Case("null guard dispose", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p != null) p.Dispose(); }");
        await Case("pattern guard dispose", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p is not null) p.Dispose(); }");
        await Case("exact declaration alias", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p is P owned) owned.Dispose(); }");
        await Case("recursive declaration alias", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p is {} owned) owned.Dispose(); }");
        await Case("object type guard", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p is object) p.Dispose(); }");
        await Case("type guard", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p is P) p.Dispose(); }");
        await Case("recursive nonnull guard", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p is {}) p.Dispose(); }");
        await Case("base declaration alias", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p is Popup owned) owned.Dispose(); }");
        await Case("negated declaration early return", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p is not P owned) return; owned.Dispose(); }");
        await Case("negated recursive early return", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p is not {} owned) return; owned.Dispose(); }");
        await Case("switch exact alias", "async Task M() { var p = await UISdk.CreateAsync<P>(); switch (p) { case P owned: owned.Dispose(); break; } }");
        await Case("switch object alias conversion", "async Task M() { var p = await UISdk.CreateAsync<P>(); switch (p) { case object owned: ((P)owned).Dispose(); break; } }");
        await Case("switch recursive alias", "async Task M() { var p = await UISdk.CreateAsync<P>(); switch (p) { case {} owned: owned.Dispose(); break; } }");
        await Case("switch null then alias", "async Task M() { var p = await UISdk.CreateAsync<P>(); switch (p) { case null: break; case P owned: owned.Dispose(); break; } }");
        await Case("recursive constrained cleanup all branches", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p is { Member: null } owned) owned.Dispose(); else p.Dispose(); }");
        await Case("subtype cleanup all branches", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p is DerivedP owned) owned.Dispose(); else p.Dispose(); }");
        await Case("explicit reference conversion null guard", "async Task M() { var p = await UISdk.CreateAsync<P>(); if ((Popup)p == null) return; p.Dispose(); }");
        await Case("member equality is not owner null", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p.DismissResult == null) return; p.Dispose(); }", "RISEONUI102");
        await Case("member constant pattern is not owner null", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p.name is null) return; p.Dispose(); }", "RISEONUI102");
        await Case("member recursive pattern is not owner null", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p.Member is {}) return; p.Dispose(); }", "RISEONUI102");
        await Case("member declaration alias is not owner", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p.Member is P owned) owned.Dispose(); }", "RISEONUI102");
        await Case("member disposal is not owner disposal", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p.Member != null) p.Member.Dispose(); }", "RISEONUI102");
        await Case("member alias is not ownership transfer", "async Task M() { var p = await UISdk.CreateAsync<P>(); var member = p.Member; member?.Dispose(); }", "RISEONUI102");
        await Case("subtype guard does not exhaust owner", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p is DerivedP owned) owned.Dispose(); }", "RISEONUI102");
        await Case("subtype early return does not exhaust owner", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p is not DerivedP owned) return; owned.Dispose(); }", "RISEONUI102");
        await Case("recursive constrained guard does not exhaust owner", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p is { Member: null } owned) owned.Dispose(); }", "RISEONUI102");
        await Case("switch subtype does not exhaust owner", "async Task M() { var p = await UISdk.CreateAsync<P>(); switch (p) { case DerivedP owned: owned.Dispose(); break; } }", "RISEONUI102");
        await Case("switch guard does not exhaust owner", "async Task M() { var p = await UISdk.CreateAsync<P>(); switch (p) { case P owned when owned.Member == null: owned.Dispose(); break; } }", "RISEONUI102");
        await Case("narrowing as null is not owner null", "async Task M() { var p = await UISdk.CreateAsync<P>(); if ((p as DerivedP) == null) return; p.Dispose(); }", "RISEONUI102");
        await Case("member argument is not ownership transfer", "void Own(P value) {} async Task M() { var p = await UISdk.CreateAsync<P>(); Own(p.Member); }", "RISEONUI102");
        await Case("var alias", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p is var owned) owned.Dispose(); }");
        await Case("and pattern alias", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p is P and {} owned) owned.Dispose(); }");
        await Case("or pattern exhaustive", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p is null or P) p.Dispose(); }");
        await Case("negated or cleanup", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p is not (null or DerivedP)) { p.Dispose(); return; } p.Dispose(); }");
        await Case("member recursive false edge", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p.Member is {}) p.Dispose(); }", "RISEONUI102");
        await Case("member type false edge", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p.Member is object) p.Dispose(); }", "RISEONUI102");
        await Case("member negated guard", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p.Member is not null) p.Dispose(); }", "RISEONUI102");
        await Case("subtype without designation", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p is DerivedP) p.Dispose(); }", "RISEONUI102");
        await Case("safe as conversion null guard", "async Task M() { var p = await UISdk.CreateAsync<P>(); if ((p as Popup) == null) return; p.Dispose(); }");
        await Case("reassigned pattern alias is not owner", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p is P owned) { owned = new P(); owned.Dispose(); } }", "RISEONUI102");
        await Case("interface conversion pattern alias", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p is object owned) ((IDisposable)owned).Dispose(); }");
        await Case("switch base alias", "async Task M() { var p = await UISdk.CreateAsync<P>(); switch (p) { case Popup owned: owned.Dispose(); break; } }");
        await Case("switch property constraint does not exhaust owner", "async Task M() { var p = await UISdk.CreateAsync<P>(); switch (p) { case { Member: null } owned: owned.Dispose(); break; } }", "RISEONUI102");
        await Case("undisposed local alias", "async Task M() { var p = await UISdk.CreateAsync<P>(); var alias = p; }", "RISEONUI102");
        await Case("conditional access without cleanup", "async Task M() { var p = await UISdk.CreateAsync<P>(); p?.Open(); }", "RISEONUI102");
        await Case("partial conditional access cleanup", "async Task M(bool b) { var p = await UISdk.CreateAsync<P>(); if (b) p?.Dispose(); }", "RISEONUI102");
        await Case("member return is not owner transfer", "async Task<P> M() { var p = await UISdk.CreateAsync<P>(); return p.Member; }", "RISEONUI102");
        await Case("constant true dispose", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (true) p.Dispose(); }");
        await Case("constant false leak", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (false) p.Dispose(); }", "RISEONUI102");
        await Case("null early return", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p is null) return; p.Dispose(); }");
        await Case("using declaration", "async Task M() { using var p = await UISdk.CreateAsync<P>(); }");
        await Case("using statement", "async Task M() { using (var p = await UISdk.CreateAsync<P>()) {} }");
        await Case("using existing local", "async Task M() { var p = await UISdk.CreateAsync<P>(); using (p) {} }");
        await Case("unrelated using body does not dispose owner", "async Task M(System.IO.Stream stream) { using (stream) { var p = await UISdk.CreateAsync<P>(); } }", "RISEONUI102");
        await Case("using only on one branch leaks", "async Task M(bool enabled) { var p = await UISdk.CreateAsync<P>(); if (enabled) using (p) {} }", "RISEONUI102");
        await Case("using an alias releases its owner", "async Task M() { var p = await UISdk.CreateAsync<P>(); var alias = p; using (alias) {} }");
        await Case("using or else disposal releases every branch", "async Task M(bool enabled) { var p = await UISdk.CreateAsync<P>(); if (enabled) using (p) {} else p.Dispose(); }");
        await Case("conditional finally is not unconditional disposal", "async Task M(bool enabled) { var p = await UISdk.CreateAsync<P>(); try { p.Open(); } finally { if (enabled) p.Dispose(); } }", "RISEONUI102");
        await Case("finally cleanup on early return", "async Task M(bool enabled) { var p = await UISdk.CreateAsync<P>(); try { if (enabled) return; p.Open(); } finally { p.Dispose(); } }");
        await Case("dispose overload does not release", "class D : P { public void Dispose(int value) {} } async Task M() { var p = await UISdk.CreateAsync<D>(); p.Dispose(0); }", "RISEONUI102");
        await Case("hidden parameterless dispose is not the interface implementation", "class D : P { public new void Dispose() {} } async Task M() { var p = await UISdk.CreateAsync<D>(); p.Dispose(); }", "RISEONUI102");
        await Case("hidden dispose does not affect interface implementation", "class D : P { public new void Dispose() {} } async Task M() { var p = await UISdk.CreateAsync<D>(); ((IDisposable)p).Dispose(); }");
        await Case("Unity object implicit bool guard", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p) p.Dispose(); }");
        await Case("Unity object false guard", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (!p) return; p.Dispose(); }");
        await Case("Unity bool alias guard", "async Task M() { var p = await UISdk.CreateAsync<P>(); var alias=p; if (alias) alias.Dispose(); }");
        await Case("Unity bool inverse leaves live owner", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (!p) p.Dispose(); }", "RISEONUI102");
        await Case("Unity equals null guard", "async Task M() { var p = await UISdk.CreateAsync<P>(); if (p == null) return; p.Dispose(); }");
        await Case("user overload equality is not a null guard", "class D : P { public static bool operator ==(D x,D y) => true; public static bool operator !=(D x,D y) => false; } async Task M() { var p = await UISdk.CreateAsync<D>(); if (p == null) return; p.Dispose(); }", "RISEONUI102");
        await Case("overloaded equality does not obscure an exact pattern", "class D : P { public static bool operator ==(D x,D y) => true; public static bool operator !=(D x,D y) => false; } async Task M() { var p = await UISdk.CreateAsync<D>(); if (p is not null) p.Dispose(); }");
        await Case("user bool conversion is not a null guard", "class D : P { public static implicit operator bool(D x) => false; } async Task M() { var p = await UISdk.CreateAsync<D>(); if (p) p.Dispose(); }", "RISEONUI102");
        await Case("deconstructed owner leak", "async Task M() { var (p, _) = (await UISdk.CreateAsync<P>(), 0); }", "RISEONUI102");
        await Case("deconstructed owner dispose", "async Task M() { var (_, p) = (0, await UISdk.CreateAsync<P>()); p.Dispose(); }");
        await Case("deconstructed discard leaks", "async Task M() { var (_, other) = (await UISdk.CreateAsync<P>(), 0); }", "RISEONUI102");
        await Case("nested tuple assignment transfers to proper local", "async Task M() { var ((x, p), y) = ((0, await UISdk.CreateAsync<P>()), 1); p.Dispose(); }");
        await Case("existing tuple local is deconstructed", "async Task M() { var pair = (0, await UISdk.CreateAsync<P>()); var (_, p) = pair; p.Dispose(); }");
        await Case("returned tuple transfers", "async Task<(int, P)> M() { var p = await UISdk.CreateAsync<P>(); return (0, p); }");
        await Case("direct returned tuple transfers", "async Task<(P, int)> M() { return (await UISdk.CreateAsync<P>(), 0); }");
        await Case("tuple other element is not a transfer", "async Task<P> M(P other) { var pair = (other, await UISdk.CreateAsync<P>()); return pair.Item1; }", "RISEONUI102");
        await Case("typed Unity async instantiate", "void M(P p) { UnityEngine.Object.InstantiateAsync(p); }", "RISEONUI101");
        await Case("Unity async original gameObject", "void M(P p) { UnityEngine.Object.InstantiateAsync(p.gameObject); }", "RISEONUI101");
        await Case("Unity async parent is not the original", "void M(GameObject original, P p) { UnityEngine.Object.InstantiateAsync(parent: p, original: original); }");
        await Case("null conditional dispose", "async Task M() { var p = await UISdk.CreateAsync<P>(); p?.Dispose(); }");
        await Case("return transfers", "async Task<P> M() { var p = await UISdk.CreateAsync<P>(); return p; }");
        await Case("direct return transfers", "async Task<P> M() { return await UISdk.CreateAsync<P>(); }");
        await Case("field transfers", "P saved; async Task M() { var p = await UISdk.CreateAsync<P>(); saved = p; }");
        await Case("property transfers", "P Saved { get; set; } async Task M() { var p = await UISdk.CreateAsync<P>(); Saved = p; }");
        await Case("direct field transfers", "P saved; async Task M() { saved = await UISdk.CreateAsync<P>(); }");
        await Case("array transfers", "P[] saved = new P[1]; async Task M() { var p = await UISdk.CreateAsync<P>(); saved[0] = p; }");
        await Case("collection transfers", "List<P> saved = new(); async Task M() { var p = await UISdk.CreateAsync<P>(); saved.Add(p); }");
        await Case("argument transfers", "void Own(P p) {} async Task M() { var p = await UISdk.CreateAsync<P>(); Own(p); }");
        await Case("try finally cleanup", "async Task M() { var p = await UISdk.CreateAsync<P>(); try { p.Open(); } finally { p.Dispose(); } }");
        await Case("async lambda leak", "Func<Task> f = async () => { var p = await UISdk.CreateAsync<P>(); };", "RISEONUI102");
        await Case("async lambda dispose", "Func<Task> f = async () => { var p = await UISdk.CreateAsync<P>(); p.Dispose(); };");
        await Case("local function leak", "void M() { async Task Inner() { var p = await UISdk.CreateAsync<P>(); } }", "RISEONUI102");
        await Case("local function dispose", "void M() { async Task Inner() { var p = await UISdk.CreateAsync<P>(); p.Dispose(); } }");
        await Case("nested lambda leak", "void M() { Func<Task> f = async () => { Func<Task> g = async () => { var p = await UISdk.CreateAsync<P>(); }; await Task.Yield(); }; }", "RISEONUI102");
        await Case("captured owner", "async Task M() { var p = await UISdk.CreateAsync<P>(); Action release = () => p.Dispose(); }");
        await Case("alias uncertain", "async Task M() { var p = await UISdk.CreateAsync<P>(); var alias = p; alias.Dispose(); }");
        await Case("partial dispose", "async Task M(bool b) { var p = await UISdk.CreateAsync<P>(); if (b) p.Dispose(); }", "RISEONUI102");
        await Case("both branches dispose", "async Task M(bool b) { var p = await UISdk.CreateAsync<P>(); if (b) p.Dispose(); else p.Dispose(); }");
        await Case("early return", "async Task M(bool b) { var p = await UISdk.CreateAsync<P>(); if (b) return; p.Dispose(); }", "RISEONUI102");
        await Case("conditional transfer", "void Own(P p) {} async Task M(bool b) { var p = await UISdk.CreateAsync<P>(); if (b) Own(p); }", "RISEONUI102");
        await Case("branch creation", "async Task M(bool b) { if (b) { var p = await UISdk.CreateAsync<P>(); } }", "RISEONUI102");
        await Case("throw exit", "async Task M(bool b) { var p = await UISdk.CreateAsync<P>(); if (b) throw new Exception(); p.Dispose(); }", "RISEONUI102");
        await Case("loop cleanup", "async Task M(bool b) { while(b) { var p = await UISdk.CreateAsync<P>(); p.Dispose(); } }");
        await Case("ignored HUD and FloatText", "void M() { UISdk.ShowHud<H>(); UISdk.ShowFloatText(); }");
        await Case("close dispose info", "void M(P p) { p.Close(); p.Dispose(); }", "RISEONUI103");
        await Case("toast hide dispose info", "void M(T p) { p.Hide(); p.Dispose(); }", "RISEONUI103");
        await Case("BusyIndicator hide dispose info", "void M(B p) { p.Hide(); p.Dispose(); }", "RISEONUI103");
        await Case("await session Hidden", "async Task M(P p) { var session = p.Open(); p.Close(); await session.Hidden; p.Dispose(); }");
        await Case("instant true", "void M(P p) { p.Close(instant:true); p.Dispose(); }");
        await Case("instant positional", "void M(P p) { p.Close(true); p.Dispose(); }");
        await Case("instant false", "void M(P p) { p.Close(false); p.Dispose(); }", "RISEONUI103");
        await Case("intent comment", "void M(P p) { p.Close(); // riseon-ui: instant-dispose\np.Dispose(); }");
        await Case("different receiver", "void M(P p,P q) { p.Close(); q.Dispose(); }");
        await Case("intervening call uncertain", "void M(P p) { p.Close(); Console.WriteLine(); p.Dispose(); }");
        await Case("non UI Dispose", "class Other : IDisposable { public void Close() {} public void Dispose() {} } void M(Other p) { p.Close(); p.Dispose(); }");
        await Case("nested close dispose", "void M(P p) { void Inner() { p.Close(); p.Dispose(); } }", "RISEONUI103");
        await Case("lambda close dispose", "void M(P p) { Action f = () => { p.Close(); p.Dispose(); }; }", "RISEONUI103");
        await Case("generated ignored", "void M(P p) { UnityEngine.Object.Instantiate(p); }", generated: true);
        await FixCase("using code fix", "async Task M() { var p = await UISdk.CreateAsync<P>(); }", true);
        await FixCase("discard has no safe fix", "async Task M() { _ = await UISdk.CreateAsync<P>(); }", false);
        await FixCase("later transition needs lifetime decision", "async Task M() { var p = await UISdk.CreateAsync<P>(); p.Close(); }", false);
        await FixCase("generic IPanel does not guarantee IDisposable", "async Task M<U>() where U:Component,IPanel { var p = await UISdk.CreateAsync<U>(); }", false);
        await FixCase("IPanel local does not guarantee IDisposable", "async Task M() { IPanel p = await UISdk.CreateAsync<P>(); }", false);
        foreach (var descriptor in analyzer.SupportedDiagnostics) {
            var name = "help link " + descriptor.Id;
            var expected = "https://github.com/riseongamestudio/UI/blob/v1.0.0/Generator~/README.md#" + descriptor.Id.ToLowerInvariant();
            var passed = descriptor.HelpLinkUri == expected;
            results.Add(new XElement("test-case", new XAttribute("name", name), new XAttribute("result", passed ? "Passed" : "Failed"),
                passed ? null : new XElement("failure", "Expected " + expected + "; actual " + descriptor.HelpLinkUri)));
            Console.WriteLine((passed ? "PASS " : "FAIL ") + name);
        }
        TimingCases();
        SerializedHandleCases();
        NamingCases();
        GeneratorCase();
        var failed = results.Count(r => (string)r.Attribute("result") == "Failed");
        Console.WriteLine($"UI analyzer checks: {results.Count - failed}/{results.Count} passed in {total.Elapsed.TotalSeconds:F3}s");
        if (args.Length > 0) new XDocument(new XElement("test-run", new XAttribute("total", results.Count), new XAttribute("passed", results.Count - failed), new XAttribute("failed", failed), new XAttribute("duration", total.Elapsed.TotalSeconds), results)).Save(args[0]);
        return failed == 0 ? 0 : 1;

        static void TimingCases() {
            var root = Environment.GetEnvironmentVariable("RISEON_UI_TEST_ROOT");
            if (root == null) {
                var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
                while (directory != null && !File.Exists(Path.Combine(directory.FullName, "package.json"))) directory = directory.Parent;
                root = directory?.FullName ?? throw new DirectoryNotFoundException("Run analyzer checks inside the UI package or set RISEON_UI_TEST_ROOT.");
            }
            foreach (var path in Directory.EnumerateFiles(Path.Combine(root, "Tests"), "*.cs", SearchOption.AllDirectories))
                Check("state-driven test " + Path.GetRelativePath(root, path), TimingViolations(File.ReadAllText(path)).ToArray());
            foreach (var path in Directory.EnumerateFiles(Path.Combine(root, "Samples~"), "*.cs", SearchOption.AllDirectories)
                .Where(path => path.Replace('\\', '/').Split('/').Any(part => part is "Tests")))
                Check("state-driven sample test " + Path.GetRelativePath(root, path), TimingViolations(File.ReadAllText(path)).ToArray());
            foreach (var source in new[] {
                "new CancellationTokenSource(10000)", "new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(1))",
                "new CancellationTokenSource(delay: value)", "c.CancelAfter(100)", "await t.Timeout(TimeSpan.FromSeconds(1))",
                "new TimeoutController()", "await UniTask.Delay(30)", "await Task.Delay(30)", "new WaitForSeconds(1)",
                "new WaitForSecondsRealtime(1)", "await UniTask.DelayFrame(2)"
            }) Check("timing policy rejects " + source, TimingViolations("class C { void M() { " + source + "; } }").Any() ? Array.Empty<string>() : new[] { "Missed timed operation" });
            Check("timing policy rejects timed synchronous signal wait", TimingViolations("class C { void M() { changed.Wait(10000); } }").Any() ? Array.Empty<string>() : new[] { "Missed timed signal wait" });
            Check("timing policy accepts synchronous event completion", TimingViolations("class C { void M() { changed.Wait(); } }").ToArray());
            Check("timing policy rejects implicit coroutine timeout", TimingViolations("class C { [UnityTest] public IEnumerator Test() { yield return Event(); } }").Any() ? Array.Empty<string>() : new[] { "Missed inherited UnityTest timeout" });
            Check("timing policy accepts disabled coroutine timeout", TimingViolations("class C { [UnityTest, Timeout(int.MaxValue)] public IEnumerator Test() { yield return Event(); } }").ToArray());
            Check("timing policy rejects non-method timeout", TimingViolations("[Timeout(int.MaxValue)] class C { [UnityTest] public IEnumerator Test() { yield return Event(); } }").Any() ? Array.Empty<string>() : new[] { "Unity applies method context changes explicitly" });
            foreach (var attribute in new[] { "Test", "TestCase(1)", "TestCaseSource(nameof(Cases))", "Theory", "NUnit.Framework.TestAttribute" }) {
                Check("timing policy rejects implicit timeout for " + attribute, TimingViolations("class C { [" + attribute + "] public void Test() { AssertState(); } }").Any() ? Array.Empty<string>() : new[] { "Missed synchronous framework timeout" });
                Check("timing policy accepts disabled timeout for " + attribute, TimingViolations("class C { [" + attribute + ", NUnit.Framework.Timeout(int.MaxValue)] public void Test() { AssertState(); } }").ToArray());
            }
            Check("timing policy rejects aliased test timeout", TimingViolations("using Check = NUnit.Framework.TestAttribute; class C { [Check] public void Test() { AssertState(); } }").Any() ? Array.Empty<string>() : new[] { "Missed aliased test attribute" });
            Check("timing policy accepts explicit cancellation and event wait", TimingViolations("class C { void M() { using var c = new CancellationTokenSource(); c.Cancel(); await UniTask.WaitUntil(() => ready); } }").ToArray());

            static void Check(string name, string[] failures) {
                results.Add(new XElement("test-case", new XAttribute("name", name), new XAttribute("result", failures.Length == 0 ? "Passed" : "Failed"),
                    failures.Length == 0 ? null : new XElement("failure", string.Join("\n", failures))));
                Console.WriteLine((failures.Length == 0 ? "PASS " : "FAIL ") + name);
            }
        }

        static IEnumerable<string> TimingViolations(string source) {
            var tree = CSharpSyntaxTree.ParseText(source);
        foreach (var error in tree.GetDiagnostics().Where(diagnostic => diagnostic.Severity is DiagnosticSeverity.Error)) yield return error.ToString();
        var root = tree.GetRoot();
            var aliases = root.DescendantNodes().OfType<UsingDirectiveSyntax>().Where(node => node.Alias != null)
                .ToDictionary(node => node.Alias.Name.Identifier.ValueText, node => node.Name.ToString());
            foreach (var creation in root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()) {
                var type = creation.Type.ToString();
                if (aliases.TryGetValue(type, out var target)) type = target;
                if ((type.EndsWith("CancellationTokenSource", StringComparison.Ordinal) && creation.ArgumentList?.Arguments.Count > 0)
                    || type.EndsWith("TimeoutController", StringComparison.Ordinal) || type.EndsWith("WaitForSeconds", StringComparison.Ordinal)
                    || type.EndsWith("WaitForSecondsRealtime", StringComparison.Ordinal)) yield return creation.ToString();
            }
            foreach (var creation in root.DescendantNodes().OfType<ImplicitObjectCreationExpressionSyntax>()) {
                var declaration = creation.Ancestors().OfType<VariableDeclarationSyntax>().FirstOrDefault();
                var type = declaration?.Type.ToString() ?? "";
                if (aliases.TryGetValue(type, out var target)) type = target;
                if (type.EndsWith("CancellationTokenSource", StringComparison.Ordinal) && creation.ArgumentList.Arguments.Count > 0) yield return creation.ToString();
            }
            foreach (var call in root.DescendantNodes().OfType<InvocationExpressionSyntax>()) {
                var name = call.Expression switch { MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText, MemberBindingExpressionSyntax member => member.Name.Identifier.ValueText, IdentifierNameSyntax identifier => identifier.Identifier.ValueText, _ => "" };
                if (name is "CancelAfter" or "Timeout" or "TimeoutWithoutException" or "Delay" or "DelayFrame" or "WaitForSeconds" or "WaitForSecondsRealtime") yield return call.ToString();
                if (name is "Wait" or "WaitOne" or "WaitAll" or "WaitAny" or "WaitAsync" && call.ArgumentList.Arguments.Any(argument =>
                    argument.Expression is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.NumericLiteralExpression)
                    || argument.Expression.ToString().Contains("TimeSpan."))) yield return call.ToString();
            }
            foreach (var method in root.DescendantNodes().OfType<MethodDeclarationSyntax>()) {
                var attributes = method.AttributeLists.SelectMany(list => list.Attributes).ToArray();
                if (!attributes.Any(attribute => Name(attribute) is "UnityTest" or "Test" or "TestCase" or "TestCaseSource" or "Theory")) continue;
                if (!attributes.Any(attribute => Name(attribute) is "Timeout"
                    && attribute.ArgumentList?.Arguments.ToString() is "int.MaxValue"))
                    yield return method.Identifier.ValueText + " inherits the Unity test wall-clock timeout; the process runner must own the hard deadline.";

                string Name(AttributeSyntax attribute) {
                    var name = attribute.Name.ToString();
                    if (aliases.TryGetValue(name, out var target)) name = target;
                    name = name.Split('.').Last();
                    return name.EndsWith("Attribute", StringComparison.Ordinal) ? name.Substring(0, name.Length - "Attribute".Length) : name;
                }
            }
            foreach (var attribute in root.DescendantNodes().OfType<AttributeSyntax>())
                if (attribute.Name.ToString() is "Timeout" or "TimeoutAttribute" && attribute.ArgumentList?.Arguments.ToString() is not "int.MaxValue") yield return attribute.ToString();
            // Propagate clock-derived locals so an intermediate variable cannot hide a timed assertion/branch.
            var clocks = new HashSet<string>();
            var changed = true;
            while (changed) {
                changed = false;
                foreach (var variable in root.DescendantNodes().OfType<VariableDeclaratorSyntax>())
                    if (variable.Initializer != null && UsesClock(variable.Initializer.Value, clocks)) changed |= clocks.Add(variable.Identifier.ValueText);
                foreach (var assignment in root.DescendantNodes().OfType<AssignmentExpressionSyntax>())
                    if (assignment.Left is IdentifierNameSyntax local && UsesClock(assignment.Right, clocks)) changed |= clocks.Add(local.Identifier.ValueText);
            }
            foreach (var expression in root.DescendantNodes().OfType<ExpressionSyntax>().Where(node => node.Parent is IfStatementSyntax or WhileStatementSyntax or DoStatementSyntax or ForStatementSyntax
                || node is InvocationExpressionSyntax call && call.Expression.ToString().StartsWith("Assert.", StringComparison.Ordinal)))
                if (UsesClock(expression, clocks)) yield return expression.ToString();

            static bool UsesClock(SyntaxNode node, HashSet<string> clocks) => node.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>().Any(identifier => clocks.Contains(identifier.Identifier.ValueText)
                || identifier.Identifier.ValueText is "Stopwatch" or "Elapsed" or "ElapsedMilliseconds" or "ElapsedTicks" or "ElapsedSeconds" or "realtimeSinceStartup" or "realtimeSinceStartupAsDouble" or "timeSinceStartup" or "frameCount" or "UtcNow" or "Now")
                || node.DescendantNodesAndSelf().OfType<MemberAccessExpressionSyntax>().Any(member => member.Expression.ToString() is "Time" or "UnityEngine.Time" && member.Name.Identifier.ValueText is not "timeScale");
        }


        static void SerializedHandleCases() {
            var root = Environment.GetEnvironmentVariable("RISEON_UI_TEST_ROOT");
            if (root == null) {
                var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
                while (directory != null && !File.Exists(Path.Combine(directory.FullName, "package.json"))) directory = directory.Parent;
                root = directory?.FullName ?? throw new DirectoryNotFoundException("UI package root is missing.");
            }
            foreach (var path in Directory.EnumerateFiles(Path.Combine(root, "Editor"), "*.cs", SearchOption.AllDirectories)
                .Concat(Directory.EnumerateFiles(Path.Combine(root, "Modules"), "*.cs", SearchOption.AllDirectories).Where(path => path.Replace('\\', '/').Contains("/Editor/")))) {
                var syntax = CSharpSyntaxTree.ParseText(File.ReadAllText(path)).GetRoot();
                var failures = new List<string>();
                foreach (var acquisition in syntax.DescendantNodes().Where(node => node is ObjectCreationExpressionSyntax creation && creation.Type.ToString() is "SerializedObject"
                    || node is InvocationExpressionSyntax call && call.Expression is MemberAccessExpressionSyntax member && member.Name.Identifier.ValueText is "FindProperty" or "FindPropertyRelative" or "GetIterator" or "GetArrayElementAtIndex")) {
                    var scope = acquisition.Ancestors().OfType<LocalDeclarationStatementSyntax>().FirstOrDefault();
                    if (scope != null && !scope.UsingKeyword.IsKind(SyntaxKind.None)) continue;
                    // Two explicit owner transfers: the page's input stream and the rollback dictionary.
                    if (acquisition is ObjectCreationExpressionSyntax && acquisition.Parent is AssignmentExpressionSyntax assignment && assignment.Left.ToString() is "inputSettings"
                        && syntax.DescendantNodes().OfType<MethodDeclarationSyntax>().Any(method => method.Identifier.ValueText is "ReleaseInput" && method.ToString().Contains("inputSettings?.Dispose()"))) continue;
                    if (acquisition is ObjectCreationExpressionSyntax && acquisition.Parent is ArgumentSyntax argument && argument.Parent?.Parent is InvocationExpressionSyntax add && add.Expression.ToString() is "snapshots.Add"
                        && add.Ancestors().OfType<TryStatementSyntax>().Any() && syntax.ToString().Contains("foreach (var snapshot in snapshots.Values) snapshot.Dispose();")) continue;
                    if (acquisition.Parent is AssignmentExpressionSyntax transfer && transfer.Left is IdentifierNameSyntax field
                        && acquisition.Ancestors().OfType<ClassDeclarationSyntax>().FirstOrDefault() is { } owner
                        && owner.BaseList?.Types.Any(type => type.Type.ToString() is "IDisposable") is true
                        && owner.Members.OfType<MethodDeclarationSyntax>().Any(method => method.Identifier.ValueText is "Dispose" && method.ToString().Contains(field.Identifier.ValueText + ".Dispose()"))) continue;
                    failures.Add(acquisition.GetLocation().GetLineSpan().StartLinePosition.Line + 1 + ": " + acquisition);
                }
                var name = "scoped serialized handles " + Path.GetRelativePath(root, path);
                results.Add(new XElement("test-case", new XAttribute("name", name), new XAttribute("result", failures.Count == 0 ? "Passed" : "Failed"),
                    failures.Count == 0 ? null : new XElement("failure", string.Join("\n", failures))));
                Console.WriteLine((failures.Count == 0 ? "PASS " : "FAIL ") + name);
            }
        }

        static void NamingCases() {
            var root = Environment.GetEnvironmentVariable("RISEON_UI_TEST_ROOT");
            if (root == null) {
                var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
                while (directory != null && !File.Exists(Path.Combine(directory.FullName, "package.json"))) directory = directory.Parent;
                root = directory?.FullName ?? throw new DirectoryNotFoundException("Run analyzer checks inside the UI package or set RISEON_UI_TEST_ROOT.");
            }
            var failures = new List<string>();
            foreach (var folder in new[] { "Runtime", "Editor", "Modules", "Tests", "Samples~", "Generator~" })
                foreach (var file in Directory.EnumerateFiles(Path.Combine(root, folder), "*.cs", SearchOption.AllDirectories)) {
                    var relative = Path.GetRelativePath(root, file);
                    if (relative.Split(Path.DirectorySeparatorChar).Any(part => part is "obj" or "bin")) continue;
                    failures.AddRange(Violations(File.ReadAllText(file)).Select(error => relative + ":" + error));
                }
            Record("package const and private/internal field naming", failures);
            var invalid = Violations("class C { internal static readonly int BadField; private int bad_field; void M() { const int badConst = 0; } }").ToList();
            Record("naming policy rejects PascalCase private fields, underscores and camelCase local consts",
                invalid.Count is 3 ? new List<string>() : new List<string> { $"Expected 3 violations, saw {invalid.Count}" });
            Record("naming policy accepts PascalCase consts and camelCase fields",
                Violations("class C { internal const int FieldConstant = 1; private int goodField; void M() { const int LocalConstant = 0; } }").ToList());

            static IEnumerable<string> Violations(string source) {
                var syntax = CSharpSyntaxTree.ParseText(source);
                foreach (var node in syntax.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>()) {
                    var owner = node.Parent.Parent;
                    var constant = owner is LocalDeclarationStatementSyntax local && local.Modifiers.Any(SyntaxKind.ConstKeyword)
                        || owner is FieldDeclarationSyntax field && field.Modifiers.Any(SyntaxKind.ConstKeyword);
                    var restrictedField = owner is FieldDeclarationSyntax instanceField
                        && !instanceField.Modifiers.Any(SyntaxKind.PublicKeyword)
                        && (!instanceField.Modifiers.Any(SyntaxKind.ProtectedKeyword) || instanceField.Modifiers.Any(SyntaxKind.InternalKeyword)
                            || instanceField.Modifiers.Any(SyntaxKind.PrivateKeyword));
                    var name = node.Identifier.ValueText;
                    if ((!constant && !restrictedField) || name.Length is 0) continue;
                    if (name.Contains('_') || (constant ? !char.IsUpper(name[0]) : !char.IsLower(name[0])))
                        yield return $"{node.GetLocation().GetLineSpan().StartLinePosition.Line + 1}: {name}";
                }
            }

            static void Record(string name, List<string> errors) {
                results.Add(new XElement("test-case", new XAttribute("name", name), new XAttribute("result", errors.Count is 0 ? "Passed" : "Failed"),
                    errors.Count is 0 ? null : new XElement("failure", string.Join("\n", errors))));
                Console.WriteLine((errors.Count is 0 ? "PASS " : "FAIL ") + name);
            }
        }

        static async Task Case(string name, string members, string id = null, int count = 1, string assembly = "Consumer", bool generated = false, bool invalid = false) {
            try {
                var tree = CSharpSyntaxTree.ParseText((generated ? "// <auto-generated/>\n" : "") + Imports + Types + "class Consumer { " + members + " }", path: generated ? "Consumer.g.cs" : "Consumer.cs");
                var compilation = CSharpCompilation.Create(assembly, new[] { tree }, framework.Concat(new[] { unity, addressables, pack }), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
                var errors = compilation.GetDiagnostics().Where(d => d.Severity is DiagnosticSeverity.Error).ToArray();
                if (invalid ? errors.Length == 0 : errors.Length > 0) throw new Exception("Unexpected compiler result: " + string.Join("\n", errors.Select(d => d.ToString())));
                var diagnostics = await compilation.WithAnalyzers(ImmutableArray.Create(analyzer)).GetAnalyzerDiagnosticsAsync();
                var expected = id == null ? 0 : count;
                if (diagnostics.Length != expected || diagnostics.Any(d => d.Id != id || d.Severity != (id == "RISEONUI103" ? DiagnosticSeverity.Info : DiagnosticSeverity.Warning)))
                    throw new Exception("Expected " + expected + " " + id + "; got " + string.Join("\n", diagnostics));
                results.Add(new XElement("test-case", new XAttribute("name", name), new XAttribute("result", "Passed")));
                Console.WriteLine("PASS " + name);
            } catch (Exception error) {
                results.Add(new XElement("test-case", new XAttribute("name", name), new XAttribute("result", "Failed"), new XElement("failure", error.ToString())));
                Console.WriteLine("FAIL " + name + ": " + error);
            }
        }

        static async Task FixCase(string name, string members, bool expectFix) {
            try {
                using var workspace = new AdhocWorkspace();
                var project = workspace.AddProject("FixConsumer", LanguageNames.CSharp).WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)).WithMetadataReferences(framework.Concat(new[] { unity, addressables, pack }));
                var document = project.AddDocument("Consumer.cs", Imports + Types + "class Consumer { " + members + " }");
                var compilation = await document.Project.GetCompilationAsync();
                var diagnostics = await compilation.WithAnalyzers(ImmutableArray.Create(analyzer)).GetAnalyzerDiagnosticsAsync();
                var diagnostic = diagnostics.Single(d => d.Id == "RISEONUI102");
                var fixes = new List<CodeAction>();
                await codeFix.RegisterCodeFixesAsync(new CodeFixContext(document, diagnostic, (fix, _) => fixes.Add(fix), default));
                if (fixes.Count != (expectFix ? 1 : 0)) throw new Exception("Unexpected fix count " + fixes.Count);
                if (expectFix) {
                    var operation = (await fixes[0].GetOperationsAsync(default)).OfType<ApplyChangesOperation>().Single();
                    var updated = await operation.ChangedSolution.GetDocument(document.Id).Project.GetCompilationAsync();
                    if (updated.GetDiagnostics().Any(d => d.Severity is DiagnosticSeverity.Error)) throw new Exception("Fix does not compile");
                    if ((await updated.WithAnalyzers(ImmutableArray.Create(analyzer)).GetAnalyzerDiagnosticsAsync()).Any()) throw new Exception("Fix did not release ownership");
                }
                results.Add(new XElement("test-case", new XAttribute("name", name), new XAttribute("result", "Passed")));
                Console.WriteLine("PASS " + name);
            } catch (Exception error) {
                results.Add(new XElement("test-case", new XAttribute("name", name), new XAttribute("result", "Failed"), new XElement("failure", error.ToString())));
                Console.WriteLine("FAIL " + name + ": " + error);
            }
        }

        static void GeneratorCase() {
            const string Name = "existing generator declarations";
            try {
                var compilation = CSharpCompilation.Create("RiseOn.UI", references: framework, options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
                GeneratorDriver driver = CSharpGeneratorDriver.Create(new RiseOnUIGenerator());
                driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var updated, out var diagnostics);
                if (diagnostics.Any() || updated.GetDiagnostics().Any(d => d.Severity is DiagnosticSeverity.Error) || driver.GetRunResult().GeneratedTrees.Length != 2) throw new Exception("UIGroup/FloatTextGroup generation failed");
                results.Add(new XElement("test-case", new XAttribute("name", Name), new XAttribute("result", "Passed")));
                Console.WriteLine("PASS " + Name);
            } catch (Exception error) {
                results.Add(new XElement("test-case", new XAttribute("name", Name), new XAttribute("result", "Failed"), new XElement("failure", error.ToString())));
                Console.WriteLine("FAIL " + Name + ": " + error);
            }
        }

        static MetadataReference Reference(string name, string source, params MetadataReference[] refs) {
            var compilation = CSharpCompilation.Create(name, new[] { CSharpSyntaxTree.ParseText(source) }, framework.Concat(refs), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var stream = new MemoryStream();
            var result = compilation.Emit(stream);
            if (!result.Success) throw new Exception(string.Join("\n", result.Diagnostics));
            return MetadataReference.CreateFromImage(stream.ToArray());
        }
    }
}