using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace RiseOn.UI.Editor.Tests {
    public sealed class UICatalogAvailabilityTests {
        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator AddRemainsVisibleAndDisabledWhenNoElementCanBeRegistered() {
            RiseOn.UI.Tests.UITestLane.RequireGraphics();
            var settings = ScriptableObject.CreateInstance<UISettings>();
            UISettingsDrawProbe window = null;
            try {
                foreach (var guid in UICatalogEditor.Unregistered(settings).Select(choice => choice.Value).ToArray()) {
                    var panel = UICatalogEditor.Panel(guid);
                    var type = panel.GetType();
                    settings.catalog.Add(new UISettings.Element { guid = guid, typeName = type.FullName, assemblyName = type.Assembly.GetName().Name });
                }
                Assert.That(UICatalogEditor.Unregistered(settings), Is.Empty);
                UISettingsValidation.Invalidate();
                window = ScriptableObject.CreateInstance<UISettingsDrawProbe>();
                window.settings = settings;
                window.position = new Rect(60, 60, 390, 1000);
                window.ShowUtility();
                yield return UISettingsDrawProbe.RepaintWindow(window, () => window.repaintCount);
                window.Draw();
                Assert.That(window.controls, Contains.Key("Add element"));
                var add = window.controls["Add element"];
                Assert.That(add.Rect.width, Is.GreaterThan(0));
                Assert.That(add.Enabled, Is.False);
                var catalogCount = settings.catalog.Count;
                var windows = Resources.FindObjectsOfTypeAll<EditorWindow>().Length;
                UISettingsDrawProbe.ClickWindow(window, add.Rect.center + window.contentOffset);
                yield return UISettingsDrawProbe.EditorUpdate();
                Assert.That(Resources.FindObjectsOfTypeAll<EditorWindow>().Length, Is.EqualTo(windows));
                Assert.That(settings.catalog.Count, Is.EqualTo(catalogCount));
            } finally {
                if (window != null) window.Close();
                Object.DestroyImmediate(settings);
                UISettingsValidation.Invalidate();
            }
        }
    }
}