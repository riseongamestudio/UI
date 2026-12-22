using Sirenix.OdinInspector;
using System;
using System.IO;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace RiseOn.UI.Samples {
    /// <summary>Runs against registered sample prefabs; the caller owns every Create result.</summary>
    [HideMonoScript]
    public sealed class UIDemo : MonoBehaviour {
        public DemoFloatText FloatText;
        public UIGroup Group;
        public bool AutoRun = true;
        private readonly UniTaskCompletionSource completion = new();
        public UniTask Completion => completion.Task;
        public DemoResult Result { get; private set; }

        private void Start() {
            if (AutoRun) RunAsync().Forget(Debug.LogException);
        }

        public async UniTask RunAsync() {
            Result = new DemoResult();
            try {
                using UIGroupHandle? group = (int)Group == 0 ? null : await UISdk.LoadGroupAsync(Group, destroyCancellationToken);
                using var page = await UISdk.CreateAsync<DemoPage>(destroyCancellationToken);
                var pageSession = page.Open();
                Require(await pageSession.Shown, "Page entrance");
                Require(UISdk.IsOpen<DemoPage>() && UISdk.Top == (IPanel)page, "Page stack");
                group?.Dispose();
                await UniTask.NextFrame(destroyCancellationToken);
                Result.groupReleasedWithLiveClone = group != null;
                Require(page.HasTexture, "Texture after group release");
                Result.textureAfterGroupRelease = true;
                await ShowStageAsync(this, "page");

                Require(await UISdk.ShowHud<DemoHud>().Shown, "HUD entrance");
                var reads = DemoWallet.ViewReads;
                DemoWallet.Add(25);
                Require(DemoWallet.ViewReads > reads, "Serialized Widget reads its source");
                Result.widgetReads = DemoWallet.ViewReads;
                using (var popup = await UISdk.CreateAsync<ResultPopup>(destroyCancellationToken)) {
                    var session = popup.Open();
                    Require(await session.Shown, "Popup entrance");
                    await ShowStageAsync(this, "popup");
                    popup.Accept();
                    Require(await session.Result, "Typed popup result");
                    Require(await session.Hidden, "Element exit");
                }
                Result.popupResult = true;
                Require(await UISdk.ShowHud<AlternateHud>(HudSwitch.Simultaneous).Shown, "Simultaneous HUD switch");
                var hud = UISdk.ShowHud<DemoHud>(HudSwitch.Sequential);
                Require(await hud.Shown, "Sequential HUD switch");
                using (var block = UISdk.BlockInput()) {
                    Require(UISdk.IsInputBlocked, "Input lease");
                    await UISdk.BackAsync();
                    Require(UISdk.Top == (IPanel)page, "Blocked Back");
                }
                using (var busy = await UISdk.CreateBusyIndicatorAsync<SimpleBusyIndicator>(destroyCancellationToken)) {
                    var session = busy.Show();
                    Require(UISdk.IsInputBlocked, "BusyIndicator input");
                    Require(await session.Shown, "Element entrance");
                    await ShowStageAsync(this, "busy-indicator");
                    busy.Hide();
                    Require(await session.Hidden, "Element exit");
                }
                using (var toast = await UISdk.CreateToastAsync<SimpleToast>(destroyCancellationToken)) {
                    toast.Title = "Ready";
                    toast.Body = "Page, result, HUD, Widget, BusyIndicator and FloatText.";
                    var session = toast.Show(token: destroyCancellationToken);
                    Require(await session.Shown, "Element entrance");
                    await ShowStageAsync(this, "toast");
                    var text = UISdk.ShowFloatText("+25", FloatTextPosition.Screen(new Vector2(Screen.width * .5f, Screen.height * .72f)), FloatText.Style, FloatTextLayer.High);
                    await ShowStageAsync(this, "float-text");
                    await text.Completion;
                    toast.Hide();
                    Require(await session.Hidden, "Element exit");
                }
                UISdk.ClearToasts();
                UISdk.ClearFloatTexts();
                Require(UISdk.CloseAll(), "Close stack");
                Require(await pageSession.Hidden, "Page exit");
                UISdk.HideHud();
                Require(await hud.Hidden, "HUD exit");
                Result.passed = true;
                completion.TrySetResult();
            } catch (Exception error) {
                Result.error = error.ToString();
                completion.TrySetException(error);
                throw;
            } finally { SaveResult(); }

            static void Require(bool condition, string stage) {
                if (!condition) throw new InvalidOperationException("UI sample failed: " + stage);
            }

            static async UniTask ShowStageAsync(UIDemo @this, string stage) {
                Debug.Log("UI_DEMO_STAGE " + stage);
                // Leave each state visible long enough to inspect the sample on a device.
                await UniTask.Delay(1500, ignoreTimeScale: true, cancellationToken: @this.destroyCancellationToken);
            }
        }

        public void SaveResult() {
            Result.screenWidth = Screen.width;
            Result.screenHeight = Screen.height;
            Result.safeArea = Screen.safeArea;
            Result.graphicsApi = SystemInfo.graphicsDeviceType.ToString();
            var json = JsonUtility.ToJson(Result, true);
            var editor = Application.platform is RuntimePlatform.WindowsEditor or RuntimePlatform.OSXEditor or RuntimePlatform.LinuxEditor;
            var directory = editor ? Path.GetFullPath(Path.Combine(Application.dataPath, "../Temp")) : Application.persistentDataPath;
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "ui-demo-result.json"), json);
            Debug.Log("UI_DEMO_RESULT " + json);
        }

        [Serializable]
        public sealed class DemoResult {
            public bool passed;
            public bool popupResult;
            public bool groupReleasedWithLiveClone;
            public bool textureAfterGroupRelease;
            public int widgetReads;
            public bool sceneChanged;
            public string error;
            public int screenWidth;
            public int screenHeight;
            public Rect safeArea;
            public string graphicsApi;
        }
    }
}