using UnityEngine;

namespace RiseOn.UI {
    /// <summary>A screen point or a live projection. Destroying a referenced object ends the text, including queued text.</summary>
    public readonly struct FloatTextPosition {
        private enum Kind { Screen, Anchor, World, Follow }
        private readonly Kind kind;
        private readonly Vector3 point;
        private readonly Vector2 normalized;
        private readonly RectTransform rect;
        private readonly Transform target;
        private readonly Camera camera;

        private FloatTextPosition(Kind kind, Vector3 point, Vector2 normalized = default,
            RectTransform rect = null, Transform target = null, Camera camera = null) {
            this.kind = kind;
            this.point = point;
            this.normalized = normalized;
            this.rect = rect;
            this.target = target;
            this.camera = camera;
        }

        public static FloatTextPosition Screen(Vector2 point) => new(Kind.Screen, point);
        public static FloatTextPosition Anchor(RectTransform rect, Vector2 normalized) => new(Kind.Anchor, default, normalized, rect);
        public static FloatTextPosition World(Vector3 point, Camera camera) => new(Kind.World, point, camera: camera);
        public static FloatTextPosition Follow(Transform target, Camera camera, Vector3 offset) => new(Kind.Follow, offset, target: target, camera: camera);

        internal bool IsAlive => kind switch {
            Kind.Anchor => rect != null,
            Kind.World => camera != null,
            Kind.Follow => target != null && camera != null,
            _ => true
        };

        internal bool TryScreenPoint(out Vector2 screen) {
            screen = default;
            if (!IsAlive) return false;
            switch (kind) {
                case Kind.Screen: screen = point; break;
                case Kind.Anchor:
                    var bounds = rect.rect;
                    var world = rect.TransformPoint(new Vector3(bounds.xMin + bounds.width * normalized.x,
                        bounds.yMin + bounds.height * normalized.y));
                    var canvas = rect.GetComponentInParent<Canvas>();
                    screen = RectTransformUtility.WorldToScreenPoint(canvas != null && canvas.rootCanvas.renderMode is not RenderMode.ScreenSpaceOverlay
                        ? canvas.rootCanvas.worldCamera : null, world);
                    break;
                case Kind.World: screen = camera.WorldToScreenPoint(point); break;
                case Kind.Follow: screen = camera.WorldToScreenPoint(target.position + point); break;
            }
            return true;
        }
    }
}