using GSM.Core.Apps;
using GSM.Core.Execution;
using GSM.Core.Installation;
using GSM.Core.Profiles;
using GSM.Core.Tweaks;
using Microsoft.Extensions.Logging.Abstractions;

namespace GSM.Core.Tests;

public class AppsTests
{
    private static AppxPackage Pkg(string name, string sig = "Store") =>
        new(name, $"{name}_1.0.0.0_x64__8wekyb3d8bbwe", $"{name}_8wekyb3d8bbwe", "1.0.0.0", $@"C:\Program Files\WindowsApps\{name}_1.0.0.0_x64__8wekyb3d8bbwe", sig);

    [Fact]
    public void Catalog_is_unique_and_never_lists_protected_packages()
    {
        var names = BuiltInAppCatalog.Apps.Select(a => a.Name).ToList();
        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.DoesNotContain(names, BuiltInAppCatalog.IsProtected);
        Assert.Equal(AppAdvice.KeepForGaming, BuiltInAppCatalog.Find("Microsoft.XboxIdentityProvider")!.Advice);
        Assert.Equal(AppAdvice.SafeToRemove, BuiltInAppCatalog.Find("king.com.CandyCrushSaga")!.Advice); // prefix entry
    }

    [Theory]
    [InlineData("Microsoft.BingWeather", "Store", true)]
    [InlineData("SomeVendor.SomeStoreApp", "Store", true)]        // unclassified Store app: offered
    [InlineData("Claude", "Developer", false)]                    // sideloaded desktop app packaged as AppX
    [InlineData("Microsoft.MicrosoftEdge.Stable", "Developer", false)]
    [InlineData("Microsoft.WindowsStore", "Store", false)]
    [InlineData("Microsoft.DesktopAppInstaller", "Store", false)] // ships WinGet
    [InlineData("Microsoft.Winget.Source", "Store", false)]
    [InlineData("Microsoft.HEIFImageExtension", "Store", false)]   // codec
    [InlineData("Microsoft.VP9VideoExtensions", "Store", false)]
    [InlineData("Microsoft.LanguageExperiencePackpt-BR", "Store", false)]
    [InlineData("NVIDIACorp.NVIDIAControlPanel", "Store", false)]
    [InlineData("Microsoft.GamingServices", "Store", false)]
    public void Offered_apps(string name, string signature, bool offered) =>
        Assert.Equal(offered, BuiltInAppCatalog.IsOffered(Pkg(name, signature)));

    [Fact]
    public void Parses_powershell_json_array_and_single_object()
    {
        const string one = """{"Name":"Microsoft.BingWeather","PackageFullName":"Microsoft.BingWeather_4.53.0_x64__8wekyb3d8bbwe","PackageFamilyName":"Microsoft.BingWeather_8wekyb3d8bbwe","Version":"4.53.0","InstallLocation":"C:\\Program Files\\WindowsApps\\x","SignatureKind":"Store"}""";
        Assert.Equal("Microsoft.BingWeather_8wekyb3d8bbwe", AppxService.ParseList(one).Single().FamilyName);
        Assert.Equal(2, AppxService.ParseList($"[{one},{one}]").Count);
        Assert.Empty(AppxService.ParseList(""));
    }

    [Fact]
    public void Arguments_are_validated_before_anything_runs()
    {
        var svc = new AppxService(new ProcessRunner(NullLogger<ProcessRunner>.Instance));
        Assert.Throws<ArgumentException>(() => svc.Remove("x'; Remove-Item C:\\ -Recurse; '"));
        Assert.Throws<ArgumentException>(() => svc.Register(@"C:\Users\Public\evil"));                           // outside WindowsApps
        Assert.Throws<ArgumentException>(() => svc.Register(@"C:\Program Files\WindowsApps\a'; calc; '"));       // quote injection
        Assert.Throws<ArgumentException>(() => svc.Register(@"C:\Program Files\WindowsApps\..\..\Windows\System32"));
    }

    [Fact]
    public void Factory_restores_appx_targets_only_with_valid_family_names()
    {
        var runner = new ProcessRunner(NullLogger<ProcessRunner>.Instance);
        Assert.IsType<AppxSetting>(SettingFactory.FromTarget("appx:Microsoft.BingWeather_8wekyb3d8bbwe", runner));
        Assert.Throws<FormatException>(() => SettingFactory.FromTarget("appx:a; whoami", runner));
    }

    [Fact]
    public void Profiles_accept_only_catalog_apps_to_remove()
    {
        var tweaks = TweakCatalog.Build(new ProcessRunner(NullLogger<ProcessRunner>.Instance));
        var ok = ProfileValidator.Validate(new SetupProfile { Name = "x", RemoveApps = ["Microsoft.BingWeather", "Microsoft.BingWeather"] }, AppCatalog.Load(), tweaks);
        Assert.Equal(["Microsoft.BingWeather"], ok.RemoveApps);
        Assert.Throws<InvalidDataException>(() => ProfileValidator.Validate(
            new SetupProfile { Name = "x", RemoveApps = ["Microsoft.WindowsStore"] }, AppCatalog.Load(), tweaks));
    }
}
