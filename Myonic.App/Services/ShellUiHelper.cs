using System.Diagnostics;
using Myonic.Core.Async;

namespace Myonic.Services;

/// <summary>
/// Centralized safe wrappers for Shell navigation and alert dialogs with null-safety,
/// exception logging, and non-reentrant execution guards.
/// </summary>
public static class ShellUiHelper
{
    public static async Task SafeGoToAsync(
        string route,
        IDictionary<string, object>? parameters = null,
        AsyncExecutionGate? gate = null,
        string? context = null)
    {
        if (string.IsNullOrWhiteSpace(route)) return;

        Func<Task> navigateAction = async () =>
        {
            var shell = Shell.Current;
            if (shell == null) return;

            try
            {
                if (parameters != null)
                {
                    await shell.GoToAsync(route, parameters);
                }
                else
                {
                    await shell.GoToAsync(route);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Navigation:{context ?? route}] Failed: {ex}");
                await SafeDisplayAlertAsync("Ошибка навигации", $"Не удалось открыть экран: {ex.Message}");
            }
        };

        if (gate != null)
        {
            await gate.TryRunAsync(navigateAction);
        }
        else
        {
            await navigateAction();
        }
    }

    public static async Task SafeDisplayAlertAsync(string title, string message, string cancel = "OK")
    {
        var shell = Shell.Current;
        if (shell == null) return;

        try
        {
            await shell.DisplayAlertAsync(title, message, cancel);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[ShellUiHelper] DisplayAlertAsync failed: {ex}");
        }
    }

    public static async Task<bool> SafeDisplayConfirmAsync(string title, string message, string accept, string cancel)
    {
        var shell = Shell.Current;
        if (shell == null) return false;

        try
        {
            return await shell.DisplayAlertAsync(title, message, accept, cancel);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[ShellUiHelper] DisplayConfirm failed: {ex}");
            return false;
        }
    }

    public static async Task<string?> SafeDisplayPromptAsync(
        string title,
        string message,
        string accept = "OK",
        string cancel = "Отмена",
        string? initialValue = null,
        int maxLength = -1,
        Keyboard? keyboard = null)
    {
        var shell = Shell.Current;
        if (shell == null) return null;

        try
        {
            return await shell.DisplayPromptAsync(
                title,
                message,
                accept,
                cancel,
                initialValue: initialValue,
                maxLength: maxLength,
                keyboard: keyboard ?? Keyboard.Default);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[ShellUiHelper] DisplayPromptAsync failed: {ex}");
            return null;
        }
    }

    public static async Task<string?> SafeDisplayActionSheetAsync(
        string title,
        string cancel,
        string? destruction,
        params string[] buttons)
    {
        var shell = Shell.Current;
        if (shell == null) return null;

        try
        {
            return await shell.DisplayActionSheetAsync(title, cancel, destruction, buttons);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[ShellUiHelper] DisplayActionSheetAsync failed: {ex}");
            return null;
        }
    }

    public static string FormatLoadErrorMessage(Exception ex, string defaultMessage = "Не удалось загрузить данные.")
    {
        return ex switch
        {
            TimeoutException => "Превышено время ожидания ответа. Попробуйте снова.",
            IOException => "Ошибка чтения данных с устройства.",
            _ when !string.IsNullOrWhiteSpace(ex.Message) => $"{defaultMessage} ({ex.Message})",
            _ => defaultMessage
        };
    }
}
