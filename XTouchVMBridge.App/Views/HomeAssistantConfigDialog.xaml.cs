using System.Windows;
using XTouchVMBridge.App.Services;
using XTouchVMBridge.Core.Interfaces;
using XTouchVMBridge.Core.Models;

namespace XTouchVMBridge.App.Views;

public partial class HomeAssistantConfigDialog : Window
{
    private readonly XTouchVMBridgeConfig _config;
    private readonly IConfigurationService _configService;
    private readonly HomeAssistantClient _client;

    public HomeAssistantConfigDialog(XTouchVMBridgeConfig config, IConfigurationService configService, HomeAssistantClient client)
    {
        InitializeComponent();
        Icon = AppIconFactory.CreateWindowIcon();
        LocalizationService.LocalizeWindow(this);
        _config = config;
        _configService = configService;
        _client = client;

        UrlBox.Text = config.HomeAssistant.Url;
        TokenBox.Password = config.HomeAssistant.AccessToken;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Close();

    private void OnSave(object sender, RoutedEventArgs e)
    {
        _config.HomeAssistant = BuildConfigFromForm();
        _configService.Save(_config);
        Close();
    }

    private async void OnTestConnection(object sender, RoutedEventArgs e)
    {
        StatusText.Text = LocalizationService.T("Teste Verbindung...", "Testing connection...");
        try
        {
            var entities = await _client.GetSwitchableEntitiesAsync(BuildConfigFromForm());
            StatusText.Text = LocalizationService.T(
                $"Verbunden, {entities.Count} schaltbare Entitäten gefunden.",
                $"Connected, {entities.Count} switchable entities found.");
        }
        catch (Exception ex)
        {
            StatusText.Text = $"{LocalizationService.T("Fehler", "Error")}: {ex.Message}";
        }
    }

    private HomeAssistantConfig BuildConfigFromForm()
    {
        var config = new HomeAssistantConfig { Url = UrlBox.Text, AccessToken = TokenBox.Password };
        config.Normalize();
        return config;
    }
}
