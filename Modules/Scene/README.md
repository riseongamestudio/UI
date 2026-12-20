# Scene module

The optional Scene module ships inside `com.riseon.ui`; it has no separate package or release. Installing `com.riseon.scene` 4.0.0 enables its runtime/Editor asmdef gates in major 4. UI does not declare a Scene dependency. An empty mapping leaves the module idle. Without Scene, the UI section remains visible but disabled and offers Install. UI draws its own `DrawSceneChoice`; the HUD bridge is optional and UI core does not reference Scene.

Each settings row stores a scene GUID, preload groups, and an optional `SerType<Hud>`. Missing groups remain until Remove missing group is explicitly chosen. Duplicate, disabled, or missing scenes and an unregistered HUD are blocking issues. None leaves the current HUD unchanged.

The module registers hooks once at AfterAssembliesLoaded and resets registration/leases at SubsystemRegistration, including with Domain Reload off. Every operation has an input lease; Prepare acquires groups before activation. Cover's Covered closes panels instantly; Continuous never invents Covered. Ended transfers acquisitions to the exact destination scene handle when that destination has been accepted, or releases them otherwise. SourceUnloaded releases only the exact source instance; reloading the same SceneId does not confuse it with the new scene.

Cleanup continues after errors and propagates an aggregate. If presentation fails after activation while the destination remains loaded, its lease stays with that scene. The module does not issue Scene requests from hooks, touch destination objects before activation, or preload already-loaded scenes at startup. Boot uses hooks when Scene emits them.

After a successful transition, the HUD mapping calls ShowHud with Sequential at TransitionEnded. Errors and cancellation do not show a new HUD. HUD retains its own UI lifetime and is not hidden/destroyed when scene/group preloads release. The project creates its EventSystem and input module. See DemoSceneStep for calling SceneSdk.Load outside hooks.
