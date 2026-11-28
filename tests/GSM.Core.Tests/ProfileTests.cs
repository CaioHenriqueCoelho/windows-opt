using GSM.Core.Execution;
using GSM.Core.Installation;
using GSM.Core.Profiles;
using GSM.Core.Tweaks;
using Microsoft.Extensions.Logging.Abstractions;

namespace GSM.Core.Tests;

public sealed class ProfileTests : IDisposable
{
    private static readonly IReadOnlyList<CatalogApp> Apps = AppCatalog.Load();
    private static readonly IReadOnlyList<Tweak> Tweaks = TweakCatalog.Build(new ProcessRunner(NullLogger<ProcessRunner>.Instance));
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"gsm-profiles-{Guid.NewGuid():N}");
    private ProfileStore Store() => new(Apps, Tweaks, NullLogger<ProfileStore>.Instance, _dir);

    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    [Fact]
    public void Builtins_are_valid_and_extreme_keeps_advanced_opt_in()
    {
        foreach (var p in BuiltInProfiles.All) ProfileValidator.Validate(p, Apps, Tweaks);
        var extreme = BuiltInProfiles.All.Single(p => p.Name == "Extreme");
        Assert.Contains("advanced.hvci-off", extreme.OptInTweaks);
        Assert.DoesNotContain(BuiltInProfiles.All.SelectMany(p => p.Tweaks), t => t.StartsWith("advanced."));
    }

    [Fact]
    public void Save_list_duplicate_delete_round_trip()
    {
        var s = Store();
        s.Save(new() { Name = "Meu PC", Apps = ["steam", "discord", "steam"], Tweaks = ["gaming.game-mode"], Dns = "cloudflare" });
        var loaded = s.List().Single();
        Assert.Equal(["steam", "discord"], loaded.Apps); // de-duplicated
        Assert.Equal("cloudflare", loaded.Dns);

        var copy = s.Duplicate(loaded);
        Assert.Equal("Meu PC (cópia)", copy.Name);
        Assert.Equal("Meu PC (cópia 2)", s.Duplicate(loaded).Name);
        Assert.Equal(3, s.List().Count);
        s.Delete("Meu PC");
        Assert.Equal(2, s.List().Count);
    }

    [Theory]
    [InlineData("""{"schemaVersion":1,"name":"x","apps":["evil-app"]}""")]
    [InlineData("""{"schemaVersion":1,"name":"x","tweaks":["info.services"]}""")]   // informational: not applicable
    [InlineData("""{"schemaVersion":1,"name":"x","dns":"9.9.9.9"}""")]
    [InlineData("""{"schemaVersion":2,"name":"x"}""")]
    [InlineData("""{"schemaVersion":1,"name":""}""")]
    public void Import_rejects_invalid_profiles(string json)
    {
        var f = Path.GetTempFileName();
        File.WriteAllText(f, json);
        Assert.Throws<InvalidDataException>(() => Store().Import(f));
        File.Delete(f);
    }

    [Fact]
    public void Import_drops_unknown_fields_such_as_secrets()
    {
        var f = Path.GetTempFileName();
        File.WriteAllText(f, """{"schemaVersion":1,"name":"Amigo","apps":["steam"],"steamPassword":"hunter2","token":"abc"}""");
        Store().Import(f);
        var saved = File.ReadAllText(Directory.GetFiles(_dir).Single());
        Assert.DoesNotContain("hunter2", saved);
        Assert.DoesNotContain("token", saved);
        File.Delete(f);
    }

    [Fact]
    public void Profile_names_cannot_escape_the_folder()
    {
        Store().Save(new() { Name = @"..\..\Windows\evil" });
        Assert.Single(Directory.GetFiles(_dir)); // written inside the profiles folder
    }
}
