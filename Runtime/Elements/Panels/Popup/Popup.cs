namespace RiseOn.UI {
    public abstract class Popup<TResult> : Panel<TResult>, IPopup { }

    public abstract class Popup : Popup<Unit> { }
}