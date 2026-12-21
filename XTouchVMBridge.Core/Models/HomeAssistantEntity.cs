using System.Text.Json;

namespace XTouchVMBridge.Core.Models;

public record HomeAssistantEntity(string EntityId, string Name, string State, bool IsDimmable, int BrightnessPercent)
{
    private static readonly string[] SwitchableDomains =
        { "light", "switch", "input_boolean", "fan", "automation", "group", "humidifier", "siren", "remote" };

    public bool IsOn => State == "on";

    public bool IsSwitchable => SwitchableDomains.Contains(EntityId.Split('.')[0]);

    public bool Matches(string search) =>
        search.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word =>
            Name.Contains(word, StringComparison.OrdinalIgnoreCase) ||
            EntityId.Contains(word, StringComparison.OrdinalIgnoreCase));

    /// <summary>Parses one state object as returned by the Home Assistant endpoint /api/states.</summary>
    public static HomeAssistantEntity Parse(JsonElement json)
    {
        string entityId = json.GetProperty("entity_id").GetString() ?? "";
        string state = json.GetProperty("state").GetString() ?? "";
        string name = entityId;
        bool dimmable = false;
        int brightness = 0;

        if (json.TryGetProperty("attributes", out var attributes))
        {
            if (attributes.TryGetProperty("friendly_name", out var friendly) && friendly.ValueKind == JsonValueKind.String)
                name = friendly.GetString()!;

            dimmable = entityId.StartsWith("light.") &&
                       attributes.TryGetProperty("supported_color_modes", out var modes) &&
                       modes.ValueKind == JsonValueKind.Array &&
                       modes.EnumerateArray().Any(mode => mode.GetString() is not ("onoff" or "unknown"));

            // Home Assistant reports brightness as 0-255 and as null while the light is off.
            if (attributes.TryGetProperty("brightness", out var value) && value.ValueKind == JsonValueKind.Number)
                brightness = (int)Math.Round(value.GetDouble() / 255 * 100);
        }

        return new HomeAssistantEntity(entityId, name, state, dimmable, brightness);
    }

    public override string ToString() => $"{Name}  [{EntityId}]";
}
