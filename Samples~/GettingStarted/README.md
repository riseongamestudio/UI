# Getting Started

[Package overview](../../README.md)

Import **Getting Started** from Package Manager. It contains a root variant, DemoPage, ResultPopup (bool), two HUDs, CurrencyWidget, SimpleToast, SimpleBusyIndicator, DemoFloatText style, SampleTile, and two scenes. Import adds sample assets only; it never writes the project's catalog, Addressables entries, or preload groups.

1. In a test project, import TMP Essential Resources and set Active Input Handling to Input System. Enable Render outside safe area on Android.
2. Open **RiseOn/UI** and create UI settings/resource configuration when Issues requests it. Under **Elements > Add**, register CurrencyWidget, DemoPage, ResultPopup, DemoHud, AlternateHud, SimpleToast, and SimpleBusyIndicator from the sample `Prefabs` folder. If another concrete SimpleToast/BusyIndicator is already registered, use that catalog or a clean project; do not move game entries/groups to install the sample.
3. Select `DemoRoot.prefab` for Root. Create a uniquely named group, such as UIExample, select sample elements, and Apply. The sample never selects or adopts an existing group automatically.
4. Open `Demo.unity`, select `UI Demo`, and assign the new Group in UIDemo. The demo includes its EventSystem/input module. Play runs the automatic scenario. `ui-demo-result.json` is written under the project's Temp directory in the Editor or Application.persistentDataPath on a device, with the UI_DEMO_RESULT log marker. Group = 0 skips preloading; assign a group to check release while a clone remains alive.
5. For button interaction, disable AutoRun and create/open DemoPage from a caller. OpenPanelButton opens ResultPopup; Accept returns true and Cancel/Back return false. Page/HUD declare CurrencyWidget by SerType; the Widget reads DemoWallet and unsubscribes when disabled.

The demo exercises Page, Popup results, HUD Sequential/Simultaneous, input lease/Back, BusyIndicator, Toast, and FloatText. It releases preload while a Page lives and checks its texture. The caller disposes every Create result after Hidden. HUD/Widget belong to the package. CurrencyWidget is requested only through a serialized declaration so stripping validation is meaningful.

`UnityEngine.UI.SafeArea` comes from uGUI: Page content contains the buttons; the Popup outer frame uses all four edges; HUD/Widget use only Top. Backgrounds/dim stay outside the safe container. The root ToastLayer already insets Toasts. Do not add SafeArea to dim or inset Toasts twice.

Scene is optional. Add Demo and Destination to Build Profiles and Apply scene catalog in Scene settings. Add DemoSceneStep to the same UI Demo object; assign the UIDemo component on that object to Demo, and select Destination with the SceneId picker. In UI's Scene section, map Destination to the sample group and optional HUD. Destination contains only a background; DemoSceneStep retains the source EventSystem root through the transition. It waits for the UI demo before calling SceneSdk.Load; JSON adds sceneChanged. The sample module has a separate asmdef gate and does not make the base sample depend on Scene.
