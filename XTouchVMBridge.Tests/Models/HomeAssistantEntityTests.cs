using System.Text.Json;
using XTouchVMBridge.Core.Models;

namespace XTouchVMBridge.Tests.Models;

public class HomeAssistantEntityTests
{
    private static HomeAssistantEntity Parse(string json) =>
        HomeAssistantEntity.Parse(JsonDocument.Parse(json).RootElement);

    [Fact]
    public void Parse_DimmableLight()
    {
        var entity = Parse("""
            {"entity_id":"light.sofa","state":"on","attributes":{"friendly_name":"Sofa Lampe","supported_color_modes":["color_temp"],"brightness":128}}
            """);

        Assert.Equal("Sofa Lampe", entity.Name);
        Assert.True(entity.IsOn);
        Assert.True(entity.IsSwitchable);
        Assert.True(entity.IsDimmable);
        Assert.Equal(50, entity.BrightnessPercent);
    }

    [Fact]
    public void Parse_LightThatIsOff_HasZeroBrightness()
    {
        var entity = Parse("""
            {"entity_id":"light.sofa","state":"off","attributes":{"supported_color_modes":["brightness"],"brightness":null}}
            """);

        Assert.True(entity.IsDimmable);
        Assert.False(entity.IsOn);
        Assert.Equal(0, entity.BrightnessPercent);
        Assert.Equal("light.sofa", entity.Name);
    }

    [Theory]
    [InlineData("light.flur", true)]
    [InlineData("input_boolean.gast", true)]
    [InlineData("sensor.temperatur", false)]
    public void Parse_OnOffEntity_IsNotDimmable(string entityId, bool switchable)
    {
        var entity = Parse($$$"""
            {"entity_id":"{{{entityId}}}","state":"on","attributes":{"supported_color_modes":["onoff"]}}
            """);

        Assert.False(entity.IsDimmable);
        Assert.Equal(switchable, entity.IsSwitchable);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("lampe SOFA", true)]
    [InlineData("light.so", true)]
    [InlineData("sofa küche", false)]
    public void Matches_FindsAllWordsInNameOrId(string search, bool expected)
    {
        var entity = new HomeAssistantEntity("light.sofa", "Sofa Lampe", "on", true, 50);
        Assert.Equal(expected, entity.Matches(search));
    }

    [Theory]
    [InlineData(" homeassistant.local:8123/ ", "http://homeassistant.local:8123")]
    [InlineData("https://ha.example.org", "https://ha.example.org")]
    [InlineData("", "")]
    public void Config_Normalize_CleansUrl(string input, string expected)
    {
        var config = new HomeAssistantConfig { Url = input, AccessToken = " abc\n" };
        config.Normalize();

        Assert.Equal(expected, config.Url);
        Assert.Equal("abc", config.AccessToken);
    }
}
