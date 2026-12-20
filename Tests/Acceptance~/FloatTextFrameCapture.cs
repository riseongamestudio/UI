using System;
using System.IO;
using TMPro;
using UnityEngine;

namespace RiseOn.UI.Acceptance {
    // Included in the Android acceptance player only. Keep the sample's effect and timing unchanged.
    public sealed class FloatTextFrameCapture : MonoBehaviour {
        private void OnEnable() { Application.logMessageReceived += Stage; }
        private void OnDisable() { Application.logMessageReceived -= Stage; }

        private async void Stage(string message, string stack, LogType type) {
            if (type is not LogType.Log || message is not "UI_DEMO_STAGE float-text") return;
            Application.logMessageReceived -= Stage;
            var ct = destroyCancellationToken;
            try {
                // The marker is emitted directly after ShowFloatText when this unqueued view is live.
                do {
                    await Awaitable.EndOfFrameAsync(ct);
                    var view = Array.Find(FindObjectsByType<TextMeshProUGUI>(FindObjectsSortMode.None), item =>
                        item.gameObject.name is "FloatText" && item.text is "+25");
                    if (view == null) throw new InvalidOperationException("The +25 view expired or was never presented.");
                    if (view.canvasRenderer.cull || view.GetComponent<CanvasGroup>().alpha < .85f || view.textInfo.characterCount is not 3) continue;

                    var bounds = view.textBounds;
                    var min = RectTransformUtility.WorldToScreenPoint(null, view.rectTransform.TransformPoint(bounds.min));
                    var max = RectTransformUtility.WorldToScreenPoint(null, view.rectTransform.TransformPoint(bounds.max));
                    var image = ScreenCapture.CaptureScreenshotAsTexture();
                    try {
                        var png = image.EncodeToPNG();
                        if (png == null || png.Length is 0) throw new IOException("Could not encode the rendered FloatText frame.");
                        var basePath = Path.Combine(Application.persistentDataPath, "ui-float-frame");
                        File.WriteAllBytes(basePath + ".png", png);
                        File.WriteAllText(basePath + ".json", JsonUtility.ToJson(new Frame {
                            frame = Time.frameCount,
                            width = image.width,
                            height = image.height,
                            screenBounds = Rect.MinMaxRect(min.x, min.y, max.x, max.y)
                        }));
                        Debug.Log("UI_ACCEPTANCE_FLOAT_FRAME " + Time.frameCount);
                    } finally { Destroy(image); }
                    return;
                } while (true);
            } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            } catch (Exception error) {
                Debug.LogError("UI_ACCEPTANCE_FLOAT_FRAME_MISSING " + error);
            }
        }

        [Serializable]
        private sealed class Frame {
            public int frame;
            public int width;
            public int height;
            public Rect screenBounds;
        }
    }
}