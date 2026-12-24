using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Myonic.Core.Async;
using Myonic.Core.Models;
using Myonic.Core.Repositories;

namespace Myonic.ViewModels;

public partial class WelcomeViewModel : ObservableObject
{
    public const string OnboardingCompletedPrefKey = "onboarding_completed_v1";

    private readonly IUserProfileRepository _userProfileRepo;
    private readonly AsyncExecutionGate _saveGate = new();
    private bool _checkedExistingProfile;

    public WelcomeViewModel(IUserProfileRepository userProfileRepo)
    {
        _userProfileRepo = userProfileRepo;
    }

    public event Action? OnboardingCompleted;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private bool _hasError;

    [ObservableProperty]
    private string _errorMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotSaving))]
    private bool _isSaving;

    public bool IsNotSaving => !IsSaving;

    partial void OnNameChanged(string value)
    {
        if (HasError && !string.IsNullOrWhiteSpace(value))
        {
            HasError = false;
            ErrorMessage = string.Empty;
        }
    }

    public async Task CheckExistingProfileAsync()
    {
        if (_checkedExistingProfile) return;
        _checkedExistingProfile = true;

        try
        {
            var profile = await _userProfileRepo.GetAsync();
            if (!string.IsNullOrWhiteSpace(profile.Name))
            {
                MarkCompleted();
                OnboardingCompleted?.Invoke();
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[WelcomeViewModel] CheckExistingProfileAsync error: {ex}");
        }
    }

    [RelayCommand]
    public Task ContinueAsync()
    {
        return _saveGate.TryRunAsync(async () =>
        {
            var trimmed = (Name ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(trimmed))
            {
                HasError = true;
                ErrorMessage = "Введите ваше имя, чтобы продолжить.";
                return;
            }

            if (trimmed.Length > 100)
            {
                HasError = true;
                ErrorMessage = "Имя не должно превышать 100 символов.";
                return;
            }

            IsSaving = true;
            HasError = false;
            ErrorMessage = string.Empty;

            try
            {
                var existing = await _userProfileRepo.GetAsync();
                existing.Name = trimmed;
                await _userProfileRepo.SaveAsync(existing);

                MarkCompleted();
                OnboardingCompleted?.Invoke();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[WelcomeViewModel] ContinueAsync error: {ex}");
                HasError = true;
                ErrorMessage = $"Не удалось сохранить имя: {ex.Message}";
            }
            finally
            {
                IsSaving = false;
            }
        });
    }

    public static bool IsCompleted()
    {
        try
        {
            return Preferences.Default.Get(OnboardingCompletedPrefKey, false);
        }
        catch
        {
            return false;
        }
    }

    public static void MarkCompleted()
    {
        try
        {
            Preferences.Default.Set(OnboardingCompletedPrefKey, true);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[WelcomeViewModel] MarkCompleted error: {ex}");
        }
    }
}
