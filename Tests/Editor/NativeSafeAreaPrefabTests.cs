using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor.PackageManager;

namespace RiseOn.UI.Editor.Tests {
    public sealed class NativeSafeAreaPrefabTests {
        private const string NativeGuid = "a6db4464bd7104c4dbef4aa949a06e0a";

        [TestCase("Runtime/Resources/RiseOnUIRoot.prefab", 15, 0)]
        [TestCase("Samples~/GettingStarted/Prefabs/AlternateHud.prefab", 1, 1)]
        [TestCase("Samples~/GettingStarted/Prefabs/CurrencyWidget.prefab", 1, 1)]
        [TestCase("Samples~/GettingStarted/Prefabs/DemoHud.prefab", 1, 1)]
        [TestCase("Samples~/GettingStarted/Prefabs/DemoPage.prefab", 15, 1)]
        [TestCase("Samples~/GettingStarted/Prefabs/ResultPopup.prefab", 15, 1)]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public void AuthoredNativeSafeAreaHasPreservedPolicyAndFullScreenAncestry(string relative, int edges, int enabled) {
            // Samples~ assets are not imported until installed; inspect their shipped YAML as well.
            var package = PackageInfo.FindForAssetPath("Packages/com.riseon.ui/package.json");
            Assert.That(package, Is.Not.Null);
            var yaml = File.ReadAllText(Path.Combine(package.resolvedPath, relative)).Replace("\r\n", "\n");
            Assert.That(yaml, Does.Not.Contain("f09399c65df34a1680137cb4e348d3e0"));
            Assert.That(yaml, Does.Not.Contain("RiseOn.Core.UI.SafeArea"));
            var blocks = Regex.Matches(yaml, @"--- !u!(\d+) &(-?\d+)\n(.*?)(?=--- !u!|\z)", RegexOptions.Singleline)
                .Cast<Match>().ToDictionary(m => m.Groups[2].Value, m => (Type: m.Groups[1].Value, Body: m.Groups[3].Value));
            var safe = blocks.Values.Where(b => b.Type == "114" && b.Body.Contains("guid: " + NativeGuid)).ToArray();
            Assert.That(safe.Length, Is.EqualTo(1), "Each supplied layer owns one safe-area policy; never nest native insets.");
            var body = safe[0].Body;
            Assert.That(body, Does.Contain("m_EditorClassIdentifier: UnityEngine.UI::UnityEngine.UI.SafeArea"));
            Assert.That(body, Does.Contain("  m_ReferenceOrientation: 0\n"));
            Assert.That(body, Does.Contain("  m_Edges: " + edges + "\n"));
            Assert.That(body, Does.Contain("  m_Alignment: 0\n"));
            Assert.That(body, Does.Contain("  m_Enabled: " + enabled + "\n"));
            var gameObject = Regex.Match(body, @"m_GameObject: \{fileID: (-?\d+)\}").Groups[1].Value;
            var rects = blocks.Where(p => p.Value.Type == "224").ToDictionary(p => p.Key, p => p.Value.Body);
            var rectId = rects.Single(p => p.Value.Contains("  m_GameObject: {fileID: " + gameObject + "}")).Key;
            var visited = new HashSet<string>();
            while (rectId != "0") {
                Assert.That(visited.Add(rectId), Is.True, "Prefab hierarchy must not cycle.");
                Assert.That(rects.ContainsKey(rectId), Is.True);
                var rect = rects[rectId];
                Assert.That(rect, Does.Contain("  m_LocalScale: {x: 1, y: 1, z: 1}\n"));
                Assert.That(rect, Does.Contain("  m_AnchorMin: {x: 0, y: 0}\n"));
                Assert.That(rect, Does.Contain("  m_AnchorMax: {x: 1, y: 1}\n"));
                Assert.That(rect, Does.Contain("  m_AnchoredPosition: {x: 0, y: 0}\n"));
                Assert.That(rect, Does.Contain("  m_SizeDelta: {x: 0, y: 0}\n"));
                rectId = Regex.Match(rect, @"m_Father: \{fileID: (-?\d+)\}").Groups[1].Value;
            }
            Assert.That(visited.Count, Is.GreaterThan(1), "SafeArea must be separate from the animated UIElement root.");
        }
    }
}