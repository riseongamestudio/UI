using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace RiseOn.UI {
    internal sealed partial class UIRoot {
        private sealed class HudRequest {
            internal Type type;
            internal HudSwitch mode;
            internal readonly UISession session = new();
            internal readonly CancellationTokenSource cancellation = new();
            internal bool committed;
        }

        private readonly Dictionary<UIElement, UIAssetLease> ownedElements = new();
        private readonly Dictionary<Type, Widget> widgets = new();
        private readonly Dictionary<Type, UniTask<Widget>> pendingWidgets = new();
        private readonly HashSet<UIElement> widgetOwners = new();
        private readonly HashSet<string> reportedWidgets = new();
        private readonly HashSet<Widget> visibleWidgets = new();
        private readonly Dictionary<Widget, UIElement> widgetAnchors = new();
        private Hud currentHud;
        private UISession hudSession;
        private bool hudVisible;
        private HudRequest pendingHud;
        private HudRequest activeHud;
        private bool switchingHud;

        internal UISession ShowHud(Type type, HudSwitch mode) {
            if (stopped) throw new ObjectDisposedException(nameof(UIRoot));
            if (mode is not (HudSwitch.Sequential or HudSwitch.Simultaneous or HudSwitch.Instant)) throw new ArgumentOutOfRangeException(nameof(mode));
            if (type is null || type.IsAbstract || !typeof(Hud).IsAssignableFrom(type)) throw new ArgumentException("Choose a concrete Hud type.", nameof(type));
            if (pendingHud?.type == type) return pendingHud.session;
            if (pendingHud is null && activeHud?.type == type && !activeHud.cancellation.IsCancellationRequested) return activeHud.session;
            if (!switchingHud && currentHud != null && currentHud.GetType() == type && hudVisible) return hudSession;
            var request = new HudRequest { type = type, mode = mode };
            EnqueueHud(request);
            return request.session;
        }

        internal void HideHud(bool instant) {
            if (stopped) return;
            EnqueueHud(new HudRequest { mode = instant ? HudSwitch.Instant : HudSwitch.Sequential });
        }

        private void EnqueueHud(HudRequest request) {
            var previous = pendingHud;
            pendingHud = request;
            var active = activeHud;
            if (previous is not null) {
                CompleteSuperseded(previous.session);
                previous.cancellation.Dispose();
            }
            if (active is not null) {
                active.session.TrySetShown(false);
                if (active == activeHud && !active.committed) active.cancellation.Cancel();
            }
            if (!switchingHud) RunHudQueueAsync(this).Forget(Debug.LogException);

            static async UniTask RunHudQueueAsync(UIRoot @this) {
                @this.switchingHud = true;
                try {
                    while (!@this.stopped && @this.pendingHud is not null) {
                        @this.activeHud = @this.pendingHud;
                        @this.pendingHud = null;
                        var request = @this.activeHud;
                        try { await ApplyHudAsync(@this, request); } catch (OperationCanceledException) { CompleteSuperseded(request.session); } catch (Exception ex) {
                            if (request.type is null) {
                                CompleteSuperseded(request.session);
                                Debug.LogException(ex);
                            } else if (@this.currentHud != null && @this.hudSession == request.session && ((IUIElement)@this.currentHud).State is UIElementState.Shown) {
                                Debug.LogException(ex);
                            } else request.session.Fail(ex);
                        } finally {
                            request.cancellation.Dispose();
                            @this.activeHud = null;
                        }
                    }
                } finally { @this.switchingHud = false; }
            }

            static async UniTask ApplyHudAsync(UIRoot @this, HudRequest request) {
                var instant = request.mode is HudSwitch.Instant || @this.InstantTransitions;
                if (request.type is null) {
                    request.committed = true;
                    @this.hudVisible = false;
                    @this.RefreshWidgets(instant);
                    if (@this.currentHud != null) {
                        var session = @this.hudSession;
                        var hidden = false;
                        session?.TrySetShown(false);
                        try { hidden = await TransitionOwnedAsync(@this.currentHud, false, instant); } finally { session?.TrySetHidden(hidden); }
                    }
                    request.session.TrySetShown(false);
                    request.session.TrySetHidden(true);
                    return;
                }

                var old = @this.currentHud;
                var oldSession = @this.hudSession;
                Hud next = null;
                var reuse = old != null && old.GetType() == request.type;
                try {
                    next = reuse ? old : (Hud)await @this.CreateOwnedAsync(request.type, @this.hud, request.cancellation.Token);
                    await @this.PrepareWidgetsAsync(next, request.cancellation.Token);
                    request.cancellation.Token.ThrowIfCancellationRequested();
                    if (@this.stopped) throw new OperationCanceledException();
                } catch {
                    if (!reuse && next != null) @this.DestroyOwned(next);
                    throw;
                }

                request.committed = true;
                try {
                    if (old != null && !reuse && request.mode is not HudSwitch.Simultaneous) {
                        @this.hudVisible = false;
                        @this.RefreshWidgets(instant);
                        try {
                            oldSession?.TrySetShown(false);
                            oldSession?.TrySetHidden(await TransitionOwnedAsync(old, false, instant));
                        } finally {
                            oldSession?.TrySetHidden(false);
                            @this.DestroyOwned(old);
                        }
                    }
                    if (@this.stopped) { if (next != null) @this.DestroyOwned(next); return; }
                    @this.currentHud = next;
                    @this.hudSession = request.session;
                    @this.hudVisible = true;
                    next.SetCovered(@this.openPanels.Exists(panel => panel is IPage));
                    @this.RefreshWidgets(instant);
                    var showing = ShowOwnedHudAsync(next, request.session, instant);
                    if (old != null && !reuse && request.mode is HudSwitch.Simultaneous) {
                        await UniTask.WhenAll(showing, RetireHudAsync(@this, old, oldSession, instant));
                    } else {
                        if (reuse) oldSession?.TrySetHidden(false);
                        await showing;
                    }
                } catch (Exception ex) {
                    var errors = new UIErrors();
                    errors.Add(ex);
                    if (next != null && next != @this.currentHud) {
                        try { @this.DestroyOwned(next); } catch (Exception cleanupError) { errors.Add(cleanupError); }
                    }
                    if (@this.currentHud == next && (next == null || ((IUIElement)next).State is UIElementState.Hidden)) {
                        @this.hudVisible = false;
                        try { @this.RefreshWidgets(instant); } catch (Exception cleanupError) { errors.Add(cleanupError); }
                    }
                    errors.ThrowIfAny();
                }

                static async UniTask ShowOwnedHudAsync(Hud hud, UISession session, bool instant) {
                    session.TrySetShown(await TransitionOwnedAsync(hud, true, instant));
                }

                static async UniTask RetireHudAsync(UIRoot root, Hud hud, UISession session, bool instant) {
                    try {
                        session?.TrySetShown(false);
                        session?.TrySetHidden(await TransitionOwnedAsync(hud, false, instant));
                    } finally {
                        session?.TrySetHidden(false);
                        root.DestroyOwned(hud);
                    }
                }
            }
        }

        private static void CompleteSuperseded(UISession session) {
            session.TrySetShown(false);
            session.TrySetHidden(false);
        }

        private static UniTask<bool> TransitionOwnedAsync(UIElement element, bool show, bool instant) {
            if (element == null) return UniTask.FromResult(false);
            var view = (IUIElement)element;
            if (!instant) return show ? view.ShowAsync() : view.HideAsync();
            if (show) view.ShowImmediate();
            else view.HideImmediate();
            return UniTask.FromResult(true);
        }

        private async UniTask<UIElement> CreateOwnedAsync(Type type, Canvas layer, CancellationToken token) {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, destroyCancellationToken);
            UIAssetLease lease = null;
            UIElement clone = null;
            UIElement[] clones = null;
            try {
                if (!prefabs.TryGetValue(type, out var prefab)) {
                    lease = await Catalog.LoadElementAsync(type, linked.Token);
                    prefab = lease.Prefab.GetComponent<UIElement>();
                }
                if (prefab == null || prefab.GetType() != type) throw new InvalidOperationException($"The registered prefab does not contain {type.FullName}.");
                if (layer == null || !layer.gameObject.activeInHierarchy) throw new InvalidOperationException("Keep the UI element layer and its ancestors active.");
                clones = await InstantiateAsync(prefab, new InstantiateParameters { parent = CreationStaging() });
                if (clones is null || clones.Length is 0) throw new OperationCanceledException(linked.Token);
                clone = clones[0];
                linked.Token.ThrowIfCancellationRequested();
                if (stopped) throw new OperationCanceledException(linked.Token);
                if (layer == null || !layer.gameObject.activeInHierarchy) throw new InvalidOperationException("Keep the UI element layer and its ancestors active.");
                clone.gameObject.SetActive(false);
                clone.transform.SetParent(layer.transform, false);
                clone.gameObject.SetActive(true);
                linked.Token.ThrowIfCancellationRequested();
                if (stopped || clone == null) throw new OperationCanceledException(linked.Token);
                if (!clone.gameObject.activeInHierarchy) throw new InvalidOperationException("UI element activation failed.");
                clone.ForceHidden();
                ownedElements.Add(clone, lease);
                clone.Destroyed += OwnedDestroyed;
                lease = null;
                return clone;
            } catch {
                if (clones is not null) foreach (var item in clones) if (item != null) Destroy(item.gameObject);
                lease?.Dispose();
                throw;
            }
        }

        private void OwnedDestroyed(UIElement element) {
            if (!ownedElements.Remove(element, out var lease)) return;
            widgetOwners.Remove(element);
            if (element is Widget widget) {
                widgets.Remove(element.GetType());
                visibleWidgets.Remove(widget);
                widgetAnchors.Remove(widget);
            }
            if (currentHud == element) {
                currentHud = null;
                hudVisible = false;
                if (hudSession is not null) CompleteSuperseded(hudSession);
            }
            lease?.Dispose();
            if (!stopped) RefreshWidgets();
        }

        private void DestroyOwned(UIElement element) {
            if (element == null) return;
            element.Destroyed -= OwnedDestroyed;
            var errors = new UIErrors();
            try { element.CancelTransition(); } catch (Exception ex) { errors.Add(ex); }
            try { OwnedDestroyed(element); } catch (Exception ex) { errors.Add(ex); } finally { if (element != null) Destroy(element.gameObject); }
            errors.ThrowIfAny();
        }

        internal async UniTask PrepareWidgetsAsync(UIElement owner, CancellationToken token) {
            widgetOwners.Add(owner);
            try {
                foreach (var type in WidgetTypes(owner)) {
                    if (widgets.ContainsKey(type)) continue;
                    if (!pendingWidgets.TryGetValue(type, out var pending)) {
                        pending = CreateWidgetAsync(this, type).Preserve();
                        pendingWidgets.Add(type, pending);
                    }
                    await pending.AttachExternalCancellation(token);
                    token.ThrowIfCancellationRequested();
                }
            } catch {
                widgetOwners.Remove(owner);
                RefreshWidgets();
                throw;
            }

            static async UniTask<Widget> CreateWidgetAsync(UIRoot root, Type type) {
                try {
                    var widget = (Widget)await root.CreateOwnedAsync(type, root.panel, root.destroyCancellationToken);
                    root.widgets.Add(type, widget);
                    root.RefreshWidgets();
                    return widget;
                } finally { root.pendingWidgets.Remove(type); }
            }
        }

        private IEnumerable<Type> WidgetTypes(UIElement owner) {
            var unique = new HashSet<Type>();
            foreach (var identity in owner.widgets) {
                var type = identity.Type;
                if (type is null || type.IsAbstract || !isRegistered(this, type)) {
                    var key = owner.GetType().FullName + ":" + identity;
                    if (reportedWidgets.Add(key)) Debug.LogWarning($"{owner.GetType().Name} declares a missing, null, or unregistered widget ({identity}); ignoring it.", owner);
                    continue;
                }
                if (unique.Add(type)) yield return type;
            }

            static bool isRegistered(UIRoot @this, Type type) {
                return @this.prefabs.ContainsKey(type) || @this.Catalog.Contains(type);
            }
        }

        private bool refreshingWidgets;
        private bool widgetsChanged;
        private bool widgetsInstant;

        internal void RefreshWidgets(bool instant = false) {
            if (stopped) return;
            widgetsInstant |= instant;
            if (refreshingWidgets) { widgetsChanged = true; return; }
            refreshingWidgets = true;
            try {
                do {
                    widgetsChanged = false;
                    var immediate = widgetsInstant;
                    widgetsInstant = false;
                    RefreshWidgetsCore(this, immediate);
                } while (widgetsChanged && !stopped);
            } finally { refreshingWidgets = false; }

            static void RefreshWidgetsCore(UIRoot @this, bool instant) {
                @this.widgetOwners.RemoveWhere(owner => owner == null || (owner is IPanel panel && !@this.livePanels.Contains(panel)));
                var desired = new Dictionary<Type, UIElement>();
                var hasPage = false;
                for (var i = @this.openPanels.Count - 1; i >= 0; i--) {
                    var host = (UIElement)@this.openPanels[i];
                    foreach (var type in @this.WidgetTypes(host)) desired.TryAdd(type, host);
                    if (host is IPage) { hasPage = true; break; }
                }
                if (!hasPage && @this.hudVisible && @this.currentHud != null) {
                    foreach (var type in @this.WidgetTypes(@this.currentHud)) desired.TryAdd(type, @this.currentHud);
                }
                var liveTypes = new HashSet<Type>();
                foreach (var host in @this.widgetOwners) foreach (var type in @this.WidgetTypes(host)) liveTypes.Add(type);
                var errors = new UIErrors();
                foreach (var pair in @this.widgets.ToArray()) {
                    var widget = pair.Value;
                    try {
                        if (!liveTypes.Contains(pair.Key)) { @this.DestroyOwned(widget); continue; }
                        if (desired.TryGetValue(pair.Key, out var anchor)) {
                            @this.widgetAnchors[widget] = anchor;
                            if (@this.visibleWidgets.Add(widget)) TransitionOwnedAsync(widget, true, instant || @this.InstantTransitions).Forget(Debug.LogException);
                        } else {
                            @this.widgetAnchors.Remove(widget);
                            if (@this.visibleWidgets.Remove(widget)) TransitionOwnedAsync(widget, false, instant || @this.InstantTransitions).Forget(Debug.LogException);
                        }
                    } catch (Exception ex) { errors.Add(ex); }
                }
                OrderWidgets(@this);
                errors.ThrowIfAny();
            }

            static void OrderWidgets(UIRoot @this) {
                var orderedPanels = @this.livePanels.Where(item => ((Component)item) != null).OrderBy(item => item.RectTF.GetSiblingIndex()).ToArray();
                var anchors = new Dictionary<Widget, UIElement>(@this.widgetAnchors);
                // Keep a shared widget above its closing declarer until Hidden, then lower it.
                foreach (var item in orderedPanels) {
                    if (@this.openPanels.Contains(item) || item.State is UIElementState.Hidden) continue;
                    foreach (var type in @this.WidgetTypes((UIElement)item)) {
                        if (!@this.widgets.TryGetValue(type, out var widget) || !anchors.TryGetValue(widget, out var anchor)) continue;
                        if (anchor is Hud || item.RectTF.GetSiblingIndex() > anchor.RectTF.GetSiblingIndex()) anchors[widget] = (UIElement)item;
                    }
                }
                var order = new List<Transform>();
                foreach (Transform child in @this.panel.transform) if (!anchors.Keys.Any(widget => widget.transform == child)) order.Add(child);
                foreach (var pair in anchors) {
                    var index = pair.Value is Hud ? 0 : order.IndexOf(pair.Value.transform) + 1;
                    // Keep widgets sharing an anchor in declaration order.
                    while (index < order.Count && anchors.Any(other => other.Key.transform == order[index] && other.Value == pair.Value)) index++;
                    order.Insert(index, pair.Key.transform);
                }
                for (var i = 0; i < order.Count; i++) order[i].SetSiblingIndex(i);
            }
        }
    }
}