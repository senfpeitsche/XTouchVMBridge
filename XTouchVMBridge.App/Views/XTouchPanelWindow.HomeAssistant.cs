using System.Windows;
using System.Windows.Controls;
using XTouchVMBridge.App.Services;
using XTouchVMBridge.Core.Enums;
using XTouchVMBridge.Core.Models;

namespace XTouchVMBridge.App.Views;

/// <summary>
/// Entity search for the Home Assistant master-button actions.
/// </summary>
public partial class XTouchPanelWindow
{
    private List<HomeAssistantEntity>? _homeAssistantEntities;

    private void OnOpenHomeAssistantConfig(object sender, RoutedEventArgs e)
    {
        if (_config == null || _configService == null || _homeAssistantClient == null) return;

        var dialog = new HomeAssistantConfigDialog(_config, _configService, _homeAssistantClient) { Owner = this };
        dialog.ShowDialog();

        _homeAssistantEntities = null;
        if (MasterHaPanel.Visibility == Visibility.Visible)
            _ = LoadHomeAssistantEntitiesAsync();
    }

    private async Task LoadHomeAssistantEntitiesAsync()
    {
        if (_homeAssistantClient == null) return;

        if (_homeAssistantEntities == null)
        {
            MasterHaEntityList.ItemsSource = null;
            MasterHaStatusText.Text = LocalizationService.T("Lade Entitäten...", "Loading entities...");
            try
            {
                _homeAssistantEntities = await _homeAssistantClient.GetSwitchableEntitiesAsync();
            }
            catch (Exception ex)
            {
                MasterHaStatusText.Text = $"{LocalizationService.T("Fehler", "Error")}: {ex.Message}";
                return;
            }
        }

        FilterHomeAssistantEntities();
    }

    private void FilterHomeAssistantEntities()
    {
        if (_homeAssistantEntities == null) return;

        bool dimmableOnly = (MasterActionTypeCombo.SelectedItem as ComboBoxItem)?.Tag is MasterButtonActionType.HomeAssistantDim;
        var matches = _homeAssistantEntities
            .Where(entity => (!dimmableOnly || entity.IsDimmable) && entity.Matches(MasterHaSearchBox.Text))
            .ToList();

        MasterHaEntityList.ItemsSource = matches;
        MasterHaStatusText.Text = LocalizationService.T($"{matches.Count} Entitäten", $"{matches.Count} entities");
    }

    private void OnMasterHaSearchChanged(object sender, TextChangedEventArgs e) => FilterHomeAssistantEntities();

    private void OnMasterHaEntitySelected(object sender, SelectionChangedEventArgs e)
    {
        if (MasterHaEntityList.SelectedItem is HomeAssistantEntity entity)
            MasterHaEntityBox.Text = entity.EntityId;
    }

    // Home Assistant LEDs follow the entity state, so nothing else would clear them after a remap.
    private void TurnOffHomeAssistantLed(int noteNumber)
    {
        if (_config?.MasterButtonActions.TryGetValue(noteNumber, out var action) == true && action.IsHomeAssistantAction)
            _device?.SetMasterButtonLed(noteNumber, LedState.Off);
    }
}
