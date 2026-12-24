using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Myonic.Core.Async;
using Myonic.Core.Formatting;
using Myonic.Core.Models;
using Myonic.Core.Repositories;
using Myonic.Core.Time;
using Myonic.Pages;
using Myonic.Services;

namespace Myonic.ViewModels;

public partial class ProfileEditViewModel : ObservableObject
{
    private readonly IUserProfileRepository _profileRepo;
    private readonly IBodyMeasurementRepository? _bodyMeasurementRepo;
    private readonly AsyncExecutionGate _saveGate = new();
    private readonly AsyncExecutionGate _navigationGate = new();
    private double? _initialLatestWeight;

    public ProfileEditViewModel(
        IUserProfileRepository profileRepo,
        IBodyMeasurementRepository? bodyMeasurementRepo = null)
    {
        _profileRepo = profileRepo;
        _bodyMeasurementRepo = bodyMeasurementRepo;
    }

    public DateTime MinBirthDate { get; } = new(UserProfile.MinBirthYear, 1, 1);
    public DateTime MaxBirthDate => DateTime.Today;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private bool _hasBirthDate;

    [ObservableProperty]
    private DateTime _birthDate = new(2000, 1, 1);

    [ObservableProperty]
    private string _heightText = string.Empty;

    [ObservableProperty]
    private string _currentWeightText = string.Empty;

    [ObservableProperty]
    private string _weightHistoryHint = "Вес сохраняется в общую историю замеров.";

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _hasLoadError;

    [ObservableProperty]
    private string _loadErrorMessage = string.Empty;

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsLoading = true;
        HasLoadError = false;
        LoadErrorMessage = string.Empty;
        try
        {
            var profileTask = _profileRepo.GetAsync();
            var latestMeasurementTask = _bodyMeasurementRepo?.GetLatestAsync() ?? Task.FromResult<BodyMeasurement?>(null);
            await Task.WhenAll(profileTask, latestMeasurementTask);

            var profile = await profileTask;
            Name = profile.Name;
            if (profile.BirthDate.HasValue)
            {
                HasBirthDate = true;
                var normalized = DateTimeNormalization.NormalizeCalendarDate(profile.BirthDate.Value);
                BirthDate = normalized > MaxBirthDate ? MaxBirthDate : normalized;
            }
            else
            {
                HasBirthDate = false;
                BirthDate = new DateTime(2000, 1, 1);
            }

            HeightText = profile.HeightCm.HasValue
                ? profile.HeightCm.Value.ToString("0.#", CultureInfo.InvariantCulture)
                : string.Empty;

            var latest = await latestMeasurementTask;
            if (latest != null && latest.WeightKg > 0)
            {
                _initialLatestWeight = latest.WeightKg;
                CurrentWeightText = latest.WeightKg.ToString("0.#", CultureInfo.InvariantCulture);
                WeightHistoryHint = $"Последний замер от {latest.Date:dd.MM.yyyy}. При изменении добавится новая запись за сегодня.";
            }
            else
            {
                _initialLatestWeight = null;
                CurrentWeightText = string.Empty;
                WeightHistoryHint = "Если указать вес, он добавится в историю замеров за сегодня.";
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ProfileEditViewModel] LoadAsync error: {ex}");
            HasLoadError = true;
            LoadErrorMessage = ShellUiHelper.FormatLoadErrorMessage(ex, "Не удалось загрузить профиль.");
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    public Task SaveAsync()
    {
        return _saveGate.TryRunAsync(async () =>
        {
            var trimmedName = (Name ?? string.Empty).Trim();
            if (trimmedName.Length > 100)
            {
                await ShellUiHelper.SafeDisplayAlertAsync("Ошибка", "Имя не должно превышать 100 символов.");
                return;
            }

            DateTime? birthDateToSave = null;
            if (HasBirthDate)
            {
                var normalizedBirth = DateTimeNormalization.NormalizeCalendarDate(BirthDate);
                if (normalizedBirth.Year < UserProfile.MinBirthYear || normalizedBirth > DateTime.Today)
                {
                    await ShellUiHelper.SafeDisplayAlertAsync(
                        "Ошибка",
                        $"Дата рождения должна быть между {UserProfile.MinBirthYear} годом и сегодняшним днём.");
                    return;
                }
                birthDateToSave = normalizedBirth;
            }

            double? heightToSave = null;
            if (!string.IsNullOrWhiteSpace(HeightText))
            {
                if (!NumberParsingHelper.TryParseDouble(HeightText, out var parsedHeight) ||
                    parsedHeight < UserProfile.MinHeightCm || parsedHeight > UserProfile.MaxHeightCm)
                {
                    await ShellUiHelper.SafeDisplayAlertAsync(
                        "Ошибка",
                        $"Рост должен быть в диапазоне от {UserProfile.MinHeightCm:0} до {UserProfile.MaxHeightCm:0} см.");
                    return;
                }
                heightToSave = Math.Round(parsedHeight, 1);
            }

            double? newWeightToRecord = null;
            if (!string.IsNullOrWhiteSpace(CurrentWeightText))
            {
                if (!NumberParsingHelper.TryParseDouble(CurrentWeightText, out var parsedWeight) ||
                    parsedWeight < UserProfile.MinWeightKg || parsedWeight > UserProfile.MaxWeightKg)
                {
                    await ShellUiHelper.SafeDisplayAlertAsync(
                        "Ошибка",
                        $"Вес должен быть в диапазоне от {UserProfile.MinWeightKg:0} до {UserProfile.MaxWeightKg:0} кг.");
                    return;
                }

                var roundedWeight = Math.Round(parsedWeight, 1);
                if (!_initialLatestWeight.HasValue || Math.Abs(roundedWeight - _initialLatestWeight.Value) >= 0.05)
                {
                    newWeightToRecord = roundedWeight;
                }
            }

            try
            {
                await _profileRepo.SaveAsync(new UserProfile
                {
                    Id = UserProfile.SingletonId,
                    Name = trimmedName,
                    BirthDate = birthDateToSave,
                    HeightCm = heightToSave
                });

                if (newWeightToRecord.HasValue && _bodyMeasurementRepo != null)
                {
                    await _bodyMeasurementRepo.AddAsync(new BodyMeasurement
                    {
                        Date = DateTime.Today,
                        WeightKg = newWeightToRecord.Value,
                        Notes = "Обновлено из профиля"
                    });
                }

                if (!string.IsNullOrWhiteSpace(trimmedName))
                {
                    WelcomeViewModel.MarkCompleted();
                }

                WeakReferenceMessenger.Default.Send(new DataChangedMessage(DataChangeKind.Profile));
                await ShellUiHelper.SafeGoToAsync("..", gate: _navigationGate);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[ProfileEditViewModel] SaveAsync error: {ex}");
                await ShellUiHelper.SafeDisplayAlertAsync("Ошибка", $"Не удалось сохранить профиль: {ex.Message}");
            }
        });
    }

    [RelayCommand]
    public Task OpenWeightHistoryAsync() =>
        ShellUiHelper.SafeGoToAsync(nameof(BodyMeasurementsPage), gate: _navigationGate);
}
