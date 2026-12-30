using System.Runtime.InteropServices;
using Cactus.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cactus.Desktop.ViewModels;

public sealed record SwitchOption(string Name, bool IsOn);

public sealed record PermissionRow(SavedPermission Saved)
{
    public string Site => Uri.TryCreate(Saved.Origin, UriKind.Absolute, out var uri) ? uri.Authority : Saved.Origin;
    public string Name => SitePermissionText.Name(Saved.Permission);
    public string State => Saved.IsAllowed ? "Allowed" : "Blocked";

    /// <summary>What screen readers say.</summary>
    public override string ToString() => $"{Site}, {Name}, {State}";
}

/// <summary>The part of the settings about encryption, permissions, cookies and what sites saved.</summary>
/// <param name="reload">Shows the page as it is without its data.</param>
public sealed partial class SecurityViewModel(SettingsService settings, ISiteData siteData, bool isPrivate, Action reload) : ObservableObject
{
    public IReadOnlyList<SwitchOption> HttpsOptions { get; } = [new("On", true), new("Off", false)];
    public IReadOnlyList<SwitchOption> TrackingOptions { get; } = [new("Standard", false), new("Strict", true)];

    public SwitchOption? Https
    {
        get => HttpsOptions.First(option => option.IsOn == settings.Current.HttpsFirst);
        set
        {
            if (value is not null) settings.Update(current => current with { HttpsFirst = value.IsOn });
        }
    }

    public SwitchOption? Tracking
    {
        get => TrackingOptions.First(option => option.IsOn == settings.Current.StrictTracking);
        set
        {
            if (value is not null) settings.Update(current => current with { StrictTracking = value.IsOn });
        }
    }

    /// <summary>Private windows have data of their own.</summary>
    public string DataText => isPrivate
        ? "This only touches the private windows. Their data is deleted anyway when the last one closes."
        : "Cookies keep you signed in. Without them, you have to sign in again.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPermissions))]
    public partial IReadOnlyList<PermissionRow> Permissions { get; private set; } = [];

    public bool HasPermissions => Permissions.Count > 0;

    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    public void Refresh()
    {
        OnPropertyChanged(nameof(Https));
        OnPropertyChanged(nameof(Tracking));
    }

    /// <summary>The engine keeps the permissions, so they are only asked for when somebody can see them.</summary>
    public async Task ShowAsync()
    {
        Status = "";
        await LoadPermissionsAsync();
    }

    [RelayCommand]
    private async Task ForgetPermissionAsync(PermissionRow row)
    {
        await TryAsync(() => siteData.ForgetPermissionAsync(row.Saved));
        await LoadPermissionsAsync();
    }

    public Task ClearGoogleAsync() => ClearAsync(siteData.ClearGoogleAsync, "Signed out of Google on this PC, and deleted what its sites saved.");

    public Task ClearAllAsync() => ClearAsync(siteData.ClearAllAsync, "Deleted all cookies and site data.");

    /// <summary>False if the engine isn't running any more.</summary>
    internal static async Task<bool> TryAsync(Func<Task> action)
    {
        try
        {
            await action();
            return true;
        }
        catch (Exception e) when (e is COMException or InvalidOperationException)
        {
            return false;
        }
    }

    private async Task ClearAsync(Func<Task> clear, string done)
    {
        Status = "Deleting…";
        var worked = await TryAsync(clear);
        Status = worked ? done : "Cactus couldn't delete the data. Close Cactus, open it again and try once more.";
        if (worked) reload();
    }

    private Task LoadPermissionsAsync() => TryAsync(async () => Permissions =
    [
        .. (await siteData.GetPermissionsAsync()).Select(saved => new PermissionRow(saved)).OrderBy(row => row.Site).ThenBy(row => row.Name)
    ]);
}
