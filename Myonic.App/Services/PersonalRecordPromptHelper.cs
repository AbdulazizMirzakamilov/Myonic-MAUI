using Myonic.Core.Formatting;
using Myonic.Core.Models;
using Myonic.Core.Repositories;

namespace Myonic.Services;

/// <summary>
/// Shared UI workflow for manually creating or deleting a personal record.
/// </summary>
public static class PersonalRecordPromptHelper
{
    public static async Task<bool> PromptAndAddRecordAsync(
        IPersonalRecordRepository prRepository,
        int exerciseId,
        string exerciseName,
        bool showSuccessAlert = false)
    {
        var weightStr = await ShellUiHelper.SafeDisplayPromptAsync(
            "Вес рекорда",
            $"Введите максимальный вес для «{exerciseName}» (в кг):",
            "Далее",
            "Отмена",
            keyboard: Keyboard.Numeric);

        if (string.IsNullOrWhiteSpace(weightStr)) return false;

        if (!NumberParsingHelper.TryParseDouble(weightStr, out var weight) || weight <= 0)
        {
            await ShellUiHelper.SafeDisplayAlertAsync("Ошибка", "Введите корректный положительный вес.");
            return false;
        }

        var repsStr = await ShellUiHelper.SafeDisplayPromptAsync(
            "Количество повторений",
            "Введите количество повторений (например, 1 или 5):",
            "Сохранить",
            "Отмена",
            initialValue: "1",
            keyboard: Keyboard.Numeric);

        if (string.IsNullOrWhiteSpace(repsStr)) return false;

        if (!NumberParsingHelper.TryParsePositiveInt(repsStr, out var reps))
        {
            await ShellUiHelper.SafeDisplayAlertAsync("Ошибка", "Введите корректное число повторений (> 0).");
            return false;
        }

        var recordType = reps switch
        {
            1 => RecordType.OneRepMax,
            5 => RecordType.FiveRepMax,
            _ => RecordType.MaxWeight
        };

        await prRepository.AddManualRecordAsync(exerciseId, recordType, weight, reps, DateTime.UtcNow);

        if (showSuccessAlert)
        {
            await ShellUiHelper.SafeDisplayAlertAsync(
                "Успешно",
                $"Личный рекорд для «{exerciseName}» ({weight} кг × {reps}) сохранён!");
        }

        return true;
    }

    public static async Task<bool> ConfirmAndDeleteRecordAsync(
        IPersonalRecordRepository prRepository,
        PersonalRecordItem record,
        bool includeExerciseName = false)
    {
        var description = includeExerciseName
            ? $"Удалить рекорд {record.Weight} кг ({record.TypeDisplayName}) для «{record.ExerciseName}»?"
            : $"Удалить рекорд {record.Weight} кг ({record.TypeDisplayName})?";

        var confirm = await ShellUiHelper.SafeDisplayConfirmAsync(
            includeExerciseName ? "Удаление рекорда" : "Удаление",
            description,
            includeExerciseName ? "Удалить" : "Да",
            includeExerciseName ? "Отмена" : "Нет");

        if (!confirm) return false;

        await prRepository.DeleteRecordAsync(record.Id);
        return true;
    }
}
