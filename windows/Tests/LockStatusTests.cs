using System.Text.Json;

namespace KeepTomorrow.Tests;

/// <summary>The status the app gets from the service.</summary>
public class LockStatusTests
{
    [Fact]
    public void SaysWhichCategoriesHaveAList()
    {
        var json = JsonSerializer.Serialize(new LockStatus(false) { Available = [] }, Protocol.Json);
        Assert.Empty(JsonSerializer.Deserialize<LockStatus>(json, Protocol.Json)!.Available);
        Assert.Equal(Enum.GetValues<Category>(), JsonSerializer.Deserialize<LockStatus>("""{"locked":false}""", Protocol.Json)!.Available); // As before.
    }

    [Fact]
    public void IgnoresSwitchedOnCategoriesWithoutAList()
    {
        var status = new LockStatus(true, Categories: [Category.Crypto, Category.Skins]) { Available = [Category.Trading, Category.Skins] };
        Assert.Equal([Category.Skins], status.On());
        Assert.Empty((status with { Available = [] }).On());
    }

    [Fact]
    public void CarriesRestrictionLevelAndDefaultsOlderPayloadsToStrict()
    {
        var light = JsonSerializer.Serialize(new LockStatus(true, Level: RestrictionLevel.Light), Protocol.Json);
        Assert.Equal(RestrictionLevel.Light, JsonSerializer.Deserialize<LockStatus>(light, Protocol.Json)!.Level);
        Assert.Equal(RestrictionLevel.Strict, JsonSerializer.Deserialize<LockStatus>("""{"locked":true}""", Protocol.Json)!.Level);
    }
}
