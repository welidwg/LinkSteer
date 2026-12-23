using System.Globalization;
using System.Resources;

namespace LinkSteer.App.Resources;

/// <summary>Localized string accessor (English default, plus French and Arabic).</summary>
public static class Strings
{
    private static readonly ResourceManager Rm =
        new("LinkSteer.App.Resources.Strings", typeof(Strings).Assembly);

    public static string Get(string key) =>
        Rm.GetString(key, CultureInfo.CurrentUICulture) ?? key;

    public static string AppTitle => Get(nameof(AppTitle));
    public static string ServiceConnected => Get(nameof(ServiceConnected));
    public static string ServiceDisconnected => Get(nameof(ServiceDisconnected));
    public static string GlobalRouting => Get(nameof(GlobalRouting));
    public static string StartWithWindows => Get(nameof(StartWithWindows));
    public static string PanicReset => Get(nameof(PanicReset));
    public static string ThemeToggle => Get(nameof(ThemeToggle));
    public static string TabRules => Get(nameof(TabRules));
    public static string TabAdapters => Get(nameof(TabAdapters));
    public static string TabTraffic => Get(nameof(TabTraffic));
    public static string AddRule => Get(nameof(AddRule));
    public static string RemoveRule => Get(nameof(RemoveRule));
    public static string BrowseExe => Get(nameof(BrowseExe));
    public static string RefreshApps => Get(nameof(RefreshApps));
    public static string IncludeChildren => Get(nameof(IncludeChildren));
    public static string FallbackDefault => Get(nameof(FallbackDefault));
    public static string FallbackBlock => Get(nameof(FallbackBlock));
    public static string ShowAllAdapters => Get(nameof(ShowAllAdapters));
    public static string SearchApps => Get(nameof(SearchApps));
    public static string Retry => Get(nameof(Retry));
    public static string DownUsingDefault => Get(nameof(DownUsingDefault));
    public static string DownBlocked => Get(nameof(DownBlocked));
    public static string ExportRules => Get(nameof(ExportRules));
    public static string ImportRules => Get(nameof(ImportRules));
    public static string ChildProcessesShort => Get(nameof(ChildProcessesShort));
}
