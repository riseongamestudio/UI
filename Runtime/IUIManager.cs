using System.Threading;
using Cysharp.Threading.Tasks;
using RiseOn.Utils;
using UnityEngine;

namespace RiseOn.UI {
    public interface IUIManager : ISingleton<IUIManager> {
        bool InstantTransitions { get; set; }

        UniTask<TPanel> CreateAsync<TPanel>(CancellationToken ct = default) where TPanel : Component, IPanel;
        UniTask BackAsync();

        protected internal PanelSession<TResult> Open<TResult>(Panel<TResult> panel, bool instant);
        protected internal void Close<TResult>(Panel<TResult> panel, TResult result, bool instant);
        protected internal void Destroy(IPanel panel);
        protected internal UniTask BackAsync(IPanel panel);
    }
}