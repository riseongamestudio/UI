using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace RiseOn.UI.Editor.Tests {
    public sealed class SampleFloatTextReadabilityTests {
        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void PopupHeadingKeepsBrightTextMeshProLettering() {
            var root = UnityEditor.PackageManager.PackageInfo.FindForPackageName("com.riseon.ui").resolvedPath;
            var text = File.ReadAllText(Path.Combine(root, "Samples~/GettingStarted/Prefabs/ResultPopup.prefab"));
            var heading = Regex.Split(text, @"(?m)^--- !u!").Single(value => value.Contains("  m_text: Accept this result?"));
            var match = Regex.Match(heading, @"m_fontColor: \{r: ([0-9.]+), g: ([0-9.]+), b: ([0-9.]+), a: ([0-9.]+)\}");
            Assert.That(match.Success, Is.True, "The heading must explicitly configure the TMP text color, independently of Graphic.color.");
            var channels = Enumerable.Range(1, 4).Select(index => float.Parse(match.Groups[index].Value, CultureInfo.InvariantCulture)).ToArray();
            Assert.That(channels.Min(), Is.GreaterThanOrEqualTo(.95f), "The popup heading needs bright neutral TMP lettering against its dark frame.");
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void FloatTextExampleKeepsNeutralBrightLettering() {
            var asset = Source("Samples~/GettingStarted/DemoFloatText.asset");
            var match = Regex.Match(asset, @"color: \{r: ([0-9.]+), g: ([0-9.]+), b: ([0-9.]+), a: ([0-9.]+)\}");
            Assert.That(match.Success, Is.True);
            var channels = Enumerable.Range(1, 4).Select(index => float.Parse(match.Groups[index].Value, CultureInfo.InvariantCulture)).ToArray();
            Assert.That(channels.Min(), Is.GreaterThanOrEqualTo(.95f), "The sample's bright neutral letters must stay distinct from the yellow tile hue.");
            Assert.That(Source("Samples~/GettingStarted/DemoFloatText.cs"), Does.Contain("color = Color.white"), "Newly created sample styles need the same appearance as the shipped example.");

            static string Source(string path) {
                var root = UnityEditor.PackageManager.PackageInfo.FindForPackageName("com.riseon.ui").resolvedPath;
                return File.ReadAllText(Path.Combine(root, path));
            }
        }
    }
}