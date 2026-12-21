using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using XTouchVMBridge.Core.Models;

namespace XTouchVMBridge.App.Services;

/// <summary>
/// Thin wrapper around the Home Assistant REST API. All methods throw on connection or HTTP errors.
/// </summary>
public class HomeAssistantClient
{
    private readonly XTouchVMBridgeConfig _config;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };

    public HomeAssistantClient(XTouchVMBridgeConfig config) => _config = config;

    public bool IsConfigured => _config.HomeAssistant.IsConfigured();

    /// <summary>Loads all switchable entities. Pass a config to test settings that are not saved yet.</summary>
    public async Task<List<HomeAssistantEntity>> GetSwitchableEntitiesAsync(HomeAssistantConfig? config = null)
    {
        using var response = await SendAsync(HttpMethod.Get, "/api/states", null, config);
        response.EnsureSuccessStatusCode();
        var states = await response.Content.ReadFromJsonAsync<JsonElement>();
        return states.EnumerateArray()
            .Select(HomeAssistantEntity.Parse)
            .Where(entity => entity.IsSwitchable)
            .OrderBy(entity => entity.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>Returns null when Home Assistant does not know the entity.</summary>
    public async Task<HomeAssistantEntity?> GetEntityAsync(string entityId)
    {
        using var response = await SendAsync(HttpMethod.Get, $"/api/states/{Uri.EscapeDataString(entityId)}");
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return HomeAssistantEntity.Parse(await response.Content.ReadFromJsonAsync<JsonElement>());
    }

    public Task ToggleAsync(string entityId) =>
        CallServiceAsync("homeassistant/toggle", new { entity_id = entityId });

    public Task TurnOnAsync(string entityId) =>
        CallServiceAsync("homeassistant/turn_on", new { entity_id = entityId });

    public Task TurnOffAsync(string entityId) =>
        CallServiceAsync("homeassistant/turn_off", new { entity_id = entityId });

    /// <summary>Home Assistant turns the light off at 0 percent.</summary>
    public Task SetBrightnessAsync(string entityId, int percent) =>
        CallServiceAsync("light/turn_on", new { entity_id = entityId, brightness_pct = percent });

    private async Task CallServiceAsync(string service, object data)
    {
        using var response = await SendAsync(HttpMethod.Post, $"/api/services/{service}", data);
        response.EnsureSuccessStatusCode();
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string path, object? body = null, HomeAssistantConfig? config = null)
    {
        config ??= _config.HomeAssistant;
        if (!config.IsConfigured())
            throw new InvalidOperationException(LocalizationService.T(
                "Home Assistant ist nicht konfiguriert.", "Home Assistant is not configured."));

        using var request = new HttpRequestMessage(method, config.Url + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.AccessToken);
        if (body != null)
            request.Content = JsonContent.Create(body);
        return await _http.SendAsync(request);
    }
}
