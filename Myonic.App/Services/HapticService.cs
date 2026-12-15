using Microsoft.Maui.Devices;

namespace Myonic.Services;

public class HapticService : IHapticService
{
    public void TriggerClick()
    {
        if (!Preferences.Get("sound_vibration_enabled", true)) return;

        try
        {
            HapticFeedback.Default.Perform(HapticFeedbackType.Click);
        }
        catch (Exception ex)
        {
            // Fallback for platforms or devices without haptics
            System.Diagnostics.Debug.WriteLine($"[HapticService] TriggerClick fallback: {ex.Message}");
        }
    }

    public void TriggerSuccess()
    {
        if (!Preferences.Get("sound_vibration_enabled", true)) return;

        try
        {
            HapticFeedback.Default.Perform(HapticFeedbackType.LongPress);
        }
        catch (Exception ex)
        {
            // Fallback for platforms or devices without haptics
            System.Diagnostics.Debug.WriteLine($"[HapticService] TriggerClick fallback: {ex.Message}");
        }
    }
}
