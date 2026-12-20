using UnityEngine;
using UnityEngine.UI;

namespace RiseOn.UI.Samples {
    public sealed class DemoPage : Page {
        [SerializeField] private Image tile;
        public bool HasTexture => tile != null && tile.sprite != null && tile.sprite.texture != null && tile.sprite.texture.width == 32;

        public override void SetupEditor() {
            base.SetupEditor();
            var child = transform.Find("Content/Tile");
            if (child != null) tile = child.GetComponent<Image>();
        }
    }
}