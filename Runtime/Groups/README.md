# Preload groups

[Package overview](../../README.md)

A group is a potentially overlapping set of catalog prefabs for a use case. Create groups and select members in UI settings, then Apply to generate UIGroup. Numeric identities survive renaming; do not reuse a removed number for a different meaning. Preview/Refactor updates callers by symbol rather than arbitrary text replacement.

`LoadGroupAsync(group, token)` returns an IDisposable UIGroupHandle. It retains preloads until Dispose; each clone retains its own lease. Releasing a group while a panel remains alive does not destroy its texture or dependencies. Repeated handle Dispose is safe; cancellation before handoff reclaims the acquisition.

This example accepts a configured group value and uses the registered sample DemoPage:

```csharp
using Cysharp.Threading.Tasks;
using RiseOn.UI;
using RiseOn.UI.Samples;

public static class GroupExample {
    public static async UniTask ShowAsync(UIGroup group) {
        using var preload = await UISdk.LoadGroupAsync(group);
        using var page = await UISdk.CreateAsync<DemoPage>();
        var session = page.Open();
        await session.Shown;
        preload.Dispose();
        page.Close();
        await session.Hidden;
    }
}
```
