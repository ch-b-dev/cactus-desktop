using Cactus.Core;

namespace Cactus.Desktop.ViewModels;

/// <summary>Always the page of the selected tab, so the toolbar doesn't have to know about tabs.</summary>
public sealed class CurrentPage : IBrowserPage
{
    private IBrowserPage? page;

    public string Url => page?.Url ?? "";
    public string Title => page?.Title ?? "";
    public bool IsLoading => page?.IsLoading ?? false;
    public bool IsShown => page?.IsShown ?? false;
    public PageProblem? Problem => page?.Problem;
    public bool LoadFailed => page?.LoadFailed ?? false;
    public bool WantsFullScreen => page?.WantsFullScreen ?? false;
    public bool HasArticle => page?.HasArticle ?? false;
    public bool CanGoBack => page?.CanGoBack ?? false;
    public bool CanGoForward => page?.CanGoForward ?? false;
    public int BlockedCount => page?.BlockedCount ?? 0;
    public PermissionQuestion? Question => page?.Question;
    public string? InsecureUrl => page?.InsecureUrl;

    public double Zoom
    {
        get => page?.Zoom ?? 1;
        set
        {
            if (page is not null) page.Zoom = value;
        }
    }

    public event EventHandler? Changed;
    public event EventHandler<PageProblem>? Failed;
    public event EventHandler<string>? PopupBlocked;
    public event EventHandler? InsecureFound;

    /// <summary>Another tab was selected.</summary>
    public event EventHandler? Switched;

    public void SwitchTo(IBrowserPage? next)
    {
        if (next == page) return;
        if (page is not null)
        {
            page.Changed -= OnChanged;
            page.Failed -= OnFailed;
            page.PopupBlocked -= OnPopupBlocked;
            page.InsecureFound -= OnInsecureFound;
        }
        page = next;
        if (page is not null)
        {
            page.Changed += OnChanged;
            page.Failed += OnFailed;
            page.PopupBlocked += OnPopupBlocked;
            page.InsecureFound += OnInsecureFound;
        }
        Switched?.Invoke(this, EventArgs.Empty);
    }

    public bool Navigate(string url) => page?.Navigate(url) ?? false;
    public void GoBack() => page?.GoBack();
    public void GoForward() => page?.GoForward();
    public void Reload() => page?.Reload();
    public void Stop() => page?.Stop();
    public void OpenInsecure() => page?.OpenInsecure();

    private void OnChanged(object? sender, EventArgs e) => Changed?.Invoke(this, e);
    private void OnFailed(object? sender, PageProblem problem) => Failed?.Invoke(this, problem);
    private void OnPopupBlocked(object? sender, string url) => PopupBlocked?.Invoke(this, url);
    private void OnInsecureFound(object? sender, EventArgs e) => InsecureFound?.Invoke(this, e);
}
