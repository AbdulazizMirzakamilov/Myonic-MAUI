using System.Globalization;
using System.Text;
using Myonic.Core.Analysis;
using Myonic.Core.Repositories;

namespace Myonic.Core.Models;

public enum AiProviderType
{
    Gemini = 0,
    OpenAI = 1,
    DeepSeek = 2,
    Groq = 3,
    Qwen = 4,
    Mistral = 5,
    Nvidia = 6,
    Kimi = 7,
    Zhipu = 8,
    Custom = 9,
    Anthropic = 10,
    OpenRouter = 11,
    Ollama = 12,
    LmStudio = 13
}

public static class AiProviderDefaults
{
    public static bool IsLocalProvider(AiProviderType provider) =>
        provider is AiProviderType.Ollama or AiProviderType.LmStudio;

    public static bool UsesCustomBaseUrl(AiProviderType provider) =>
        provider is AiProviderType.Custom or AiProviderType.Ollama or AiProviderType.LmStudio;

    public static bool RequiresApiKey(AiProviderType provider, string? baseUrl = null)
    {
        if (IsLocalProvider(provider)) return false;

        if (provider == AiProviderType.Custom && !string.IsNullOrWhiteSpace(baseUrl) &&
            Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var uri) &&
            (uri.IsLoopback || uri.Host.Equals("10.0.2.2", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        return true;
    }

    public static string GetDisplayName(AiProviderType provider) => provider switch
    {
        AiProviderType.Gemini => "Google Gemini",
        AiProviderType.Anthropic => "Anthropic (Claude API)",
        AiProviderType.OpenAI => "OpenAI (ChatGPT)",
        AiProviderType.OpenRouter => "OpenRouter (все модели по 1 ключу)",
        AiProviderType.DeepSeek => "DeepSeek",
        AiProviderType.Groq => "Groq (Fast Llama)",
        AiProviderType.Qwen => "Qwen (Alibaba DashScope)",
        AiProviderType.Mistral => "Mistral AI",
        AiProviderType.Nvidia => "NVIDIA NIM",
        AiProviderType.Kimi => "Moonshot Kimi",
        AiProviderType.Zhipu => "Zhipu AI (GLM)",
        AiProviderType.Ollama => "Ollama (локально, без ключа)",
        AiProviderType.LmStudio => "LM Studio (локально, без ключа)",
        AiProviderType.Custom => "Другой (OpenAI-совместимый URL)",
        _ => provider.ToString()
    };

    public static string GetDefaultBaseUrl(AiProviderType provider) => provider switch
    {
        AiProviderType.Gemini => "https://generativelanguage.googleapis.com",
        AiProviderType.Anthropic => "https://api.anthropic.com",
        AiProviderType.OpenAI => "https://api.openai.com/v1",
        AiProviderType.OpenRouter => "https://openrouter.ai/api/v1",
        AiProviderType.DeepSeek => "https://api.deepseek.com/v1",
        AiProviderType.Groq => "https://api.groq.com/openai/v1",
        AiProviderType.Qwen => "https://dashscope-intl.aliyuncs.com/compatible-mode/v1",
        AiProviderType.Mistral => "https://api.mistral.ai/v1",
        AiProviderType.Nvidia => "https://integrate.api.nvidia.com/v1",
        AiProviderType.Kimi => "https://api.moonshot.cn/v1",
        AiProviderType.Zhipu => "https://open.bigmodel.cn/api/paas/v4",
        AiProviderType.Ollama => "http://localhost:11434/v1",
        AiProviderType.LmStudio => "http://localhost:1234/v1",
        AiProviderType.Custom => "http://localhost:11434/v1",
        _ => "https://api.openai.com/v1"
    };

    public static IReadOnlyList<string> GetDefaultModels(AiProviderType provider) => provider switch
    {
        AiProviderType.Gemini =>
        [
            "gemini-4-hydrogen",
            "gemini-4-argon",
            "gemini-4-carbon",
            "gemini-4-neon",
            "gemini-3.8-flash",
            "gemini-3.6-flash",
            "gemini-3.5-flash-lite",
            "gemini-3.1-pro-preview"
        ],
        AiProviderType.Anthropic =>
        [
            "claude-sonnet-5-6",
            "claude-sonnet-5-5",
            "claude-opus-5-5",
            "claude-fable-5-2",
            "claude-mythos-5-2",
            "claude-haiku-5-5"
        ],
        AiProviderType.OpenAI =>
        [
            "gpt-6.2-sol",
            "gpt-6.3-astra",
            "gpt-6.1-terra",
            "gpt-6-luna"
        ],
        AiProviderType.OpenRouter =>
        [
            "anthropic/claude-sonnet-5.6",
            "anthropic/claude-opus-5.5",
            "openai/gpt-6.3-astra",
            "openai/gpt-6.2-sol",
            "deepseek/deepseek-v4-pro",
            "deepseek/deepseek-v4.1-flash",
            "qwen/qwen4-max",
            "moonshotai/kimi-k3.1-pro",
            "z-ai/glm-5.3-flash",
            "nvidia/nemotron-3-ultra:free",
            "meta/muse-ember-1.1:free",
            "google/gemma-4-26b-a4b-it:free"
        ],
        AiProviderType.DeepSeek =>
        [
            "deepseek-flash",
            "deepseek-v4-pro"
        ],
        AiProviderType.Groq => ["llama-3.3-70b-versatile", "llama-3.1-8b-instant"],
        AiProviderType.Qwen =>
        [
            "qwen3.7-plus",
            "qwen4-max",
            "qwen3.8-max",
            "qwen3.8-flash",
            "qwen3-coder-plus"
        ],
        AiProviderType.Mistral => ["mistral-large-latest", "mistral-small-latest", "codestral-latest"],
        AiProviderType.Nvidia => ["meta/llama-3.3-70b-instruct", "deepseek-ai/deepseek-r1"],
        AiProviderType.Kimi => ["kimi-k3.1-pro", "moonshot-v1-32k", "moonshot-v1-128k"],
        AiProviderType.Zhipu => ["glm-5.3-flash", "glm-4-plus", "glm-4-flash"],
        AiProviderType.Ollama => ["qwen4:35b-a3b", "gemma4:26b", "gpt-oss:20b", "deepseek-r1:14b"],
        AiProviderType.LmStudio => ["qwen4:35b-a3b", "gemma4:26b", "gpt-oss:20b", "deepseek-r1:14b"],
        AiProviderType.Custom => ["qwen4:35b-a3b", "gemma4:26b", "gpt-oss:20b", "deepseek-r1:14b"],
        _ => ["gpt-6-luna"]
    };

    public static string GetDefaultModel(AiProviderType provider)
    {
        var defaults = GetDefaultModels(provider);
        return defaults.Count > 0 ? defaults[0] : "gemini-3.8-flash";
    }

    public static string NormalizeModel(AiProviderType provider, string? modelName)
    {
        var clean = modelName?.Trim();
        if (string.IsNullOrWhiteSpace(clean))
            return GetDefaultModel(provider);

        if (provider == AiProviderType.Gemini)
        {
            return clean.ToLowerInvariant() switch
            {
                "gemini-2.0-flash" or "gemini-1.5-flash" or "gemini-2.5-flash" => "gemini-3.8-flash",
                "gemini-2.0-flash-lite" or "gemini-2.5-flash-lite" => "gemini-3.5-flash-lite",
                "gemini-1.5-pro" or "gemini-2.5-pro" => "gemini-3.1-pro-preview",
                _ => clean
            };
        }

        if (provider == AiProviderType.Groq && string.Equals(clean, "mixtral-8x7b-32768", StringComparison.OrdinalIgnoreCase))
        {
            return "llama-3.3-70b-versatile";
        }

        return clean;
    }
}

public sealed class AiAnalysisResult
{
    public bool IsSuccess { get; init; }
    public string? Content { get; init; }
    public string? ErrorMessage { get; init; }
    public DateTime GeneratedAt { get; init; } = DateTime.UtcNow;
    public string ModelUsed { get; init; } = string.Empty;

    public static AiAnalysisResult Success(string content, string modelUsed) => new()
    {
        IsSuccess = true,
        Content = content,
        ModelUsed = modelUsed,
        GeneratedAt = DateTime.UtcNow
    };

    public static AiAnalysisResult Failure(string errorMessage) => new()
    {
        IsSuccess = false,
        ErrorMessage = errorMessage,
        GeneratedAt = DateTime.UtcNow
    };
}

public sealed record AiModelsFetchResult(
    bool IsSuccess,
    IReadOnlyList<string> Models,
    string? ErrorMessage = null);

public sealed class AiConnectionTestResult
{
    public bool IsSuccess { get; init; }
    public string Message { get; init; } = string.Empty;

    public static AiConnectionTestResult Success(string message = "Подключение успешно установлено!") => new()
    {
        IsSuccess = true,
        Message = message
    };

    public static AiConnectionTestResult Failure(string message) => new()
    {
        IsSuccess = false,
        Message = message
    };
}

public static class AiPromptBuilder
{
    public static string BuildWorkoutAnalysisPrompt(WorkoutSessionDetail session, WorkoutPlanFactSummary? planFact = null)
    {
        var sb = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;

        sb.AppendLine("Ты — система аналитики и сводки силовых тренировок.");
        sb.AppendLine("Твоя задача — подготовить структурированную, объективную сводку и разбор завершённой тренировки атлета.");
        sb.AppendLine("Отвечай строго на русском языке, используя структурированный Markdown (заголовки ##, маркеры, жирный шрифт).");
        sb.AppendLine();
        sb.AppendLine("### Данные тренировки:");
        sb.AppendLine($"- Название: {(string.IsNullOrWhiteSpace(session.Title) ? "Тренировка" : session.Title)}");
        sb.AppendLine($"- Дата начала: {session.StartedAt:dd.MM.yyyy HH:mm}");
        if (session.FinishedAt.HasValue)
        {
            var duration = session.FinishedAt.Value - session.StartedAt;
            sb.AppendLine($"- Длительность: {(int)duration.TotalMinutes} минут");
        }
        if (!string.IsNullOrWhiteSpace(session.Comment))
        {
            sb.AppendLine($"- Комментарий атлета: {session.Comment}");
        }

        if (planFact != null && planFact.HasPlan)
        {
            sb.AppendLine($"- Выполнение плана: {planFact.OverallCompliancePercent}% ({planFact.OverallStatusText})");
            sb.AppendLine($"- Сеты: {planFact.TotalActualSets} из {planFact.TotalPlannedSets} план.");
            sb.AppendLine($"- Повторения: {planFact.TotalActualReps} из {planFact.TotalPlannedReps} план.");
            sb.AppendLine($"- Тоннаж (объём): {planFact.TotalActualVolume.ToString("N0", inv)} кг (план: {planFact.TotalPlannedVolume.ToString("N0", inv)} кг)");
        }

        sb.AppendLine();
        sb.AppendLine("### Выполненные упражнения и сеты:");

        if (session.Exercises.Count == 0)
        {
            sb.AppendLine("В этой тренировке не было зафиксировано ни одного упражнения.");
        }
        else
        {
            int exIndex = 1;
            foreach (var ex in session.Exercises)
            {
                sb.AppendLine($"{exIndex}. {ex.ExerciseName} ({ex.ExerciseType}):");
                if (!string.IsNullOrWhiteSpace(ex.PlanText))
                {
                    sb.AppendLine($"   План: {ex.PlanText}");
                }

                if (ex.Sets.Count == 0)
                {
                    sb.AppendLine("   - Подходы не записаны.");
                }
                else
                {
                    foreach (var set in ex.Sets)
                    {
                        var rpeStr = set.Rpe.HasValue ? $", RPE {set.Rpe.Value.ToString("0.#", inv)}" : string.Empty;
                        var commentStr = !string.IsNullOrWhiteSpace(set.Comment) ? $" [заметка: {set.Comment}]" : string.Empty;
                        sb.AppendLine($"   - Сет {set.SetNumber}: {set.Weight.ToString(inv)} кг × {set.Reps} повт.{rpeStr}{commentStr}");
                    }
                }
                exIndex++;
            }
        }

        sb.AppendLine();
        sb.AppendLine("### Требования к аналитической сводке:");
        sb.AppendLine("1. **Общая сводка:** Краткое резюме тренировки (объём, интенсивность, баланс).");
        sb.AppendLine("2. **Анализ нагрузки и RPE:** Оценка распределения усилий, выявление признаков перегруза (RPE >= 9.5) или недогруза.");
        sb.AppendLine("3. **Выполнение плана:** Если был план, оценка точности соблюдения.");
        sb.AppendLine("4. **Аналитические выводы:** 2-3 конкретных вывода на следующую сессию (коррекция объёма, интенсивности или восстановление).");
        sb.AppendLine("Форматируй лаконично, структурированно, опираясь исключительно на факты.");

        return sb.ToString();
    }

    public static string BuildExerciseProgressPrompt(ExerciseHistorySummary history, int days = 90)
    {
        var sb = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;

        sb.AppendLine("Ты — система аналитики прогресса в силовых упражнениях.");
        sb.AppendLine("Твоя задача — проанализировать динамику показателей атлета в конкретном упражнении и подготовить объективную сводку.");
        sb.AppendLine("Отвечай строго на русском языке, используя структурированный Markdown.");
        sb.AppendLine();
        sb.AppendLine($"### Упражнение: {history.ExerciseName}");
        sb.AppendLine($"- Тип: {history.ExerciseType}");
        if (!string.IsNullOrWhiteSpace(history.Description))
        {
            sb.AppendLine($"- Описание: {history.Description}");
        }
        sb.AppendLine($"- Рекордный вес за всё время: {history.AllTimeMaxWeight.ToString(inv)} кг");
        sb.AppendLine($"- Лучший расчётный 1ПМ (1RM): {history.AllTimeBest1Rm.ToString("0.#", inv)} кг");
        sb.AppendLine($"- Всего зафиксировано сессий: {history.TotalSessionsCount}, подходов: {history.TotalSetsCount}");
        sb.AppendLine();

        sb.AppendLine($"### История тренировок (последние записи, горизонт {days} дней):");

        var sessions = history.Sessions
            .OrderBy(s => s.Date)
            .ToList();

        if (sessions.Count == 0)
        {
            sb.AppendLine("История выполнения данного упражнения отсутствует.");
        }
        else
        {
            foreach (var session in sessions)
            {
                sb.AppendLine($"- **{session.Date:dd.MM.yyyy}** ({session.WorkoutTitle}):");
                sb.AppendLine($"  Макс вес: {session.MaxWeight.ToString(inv)} кг, Расч. 1ПМ: {session.Best1Rm.ToString("0.#", inv)} кг, Тоннаж: {session.TotalVolume.ToString("N0", inv)} кг");
                var setsStr = string.Join("; ", session.Sets.Select(s =>
                {
                    var rpe = s.Rpe.HasValue ? $" @{s.Rpe.Value.ToString("0.#", inv)}" : "";
                    return $"{s.Weight.ToString(inv)}×{s.Reps}{rpe}";
                }));
                sb.AppendLine($"  Подходы: {setsStr}");
            }
        }

        sb.AppendLine();
        sb.AppendLine("### Требования к аналитической сводке:");
        sb.AppendLine("1. **Динамика силы:** Оценка роста рабочего веса и расчетного 1ПМ. Наличие прогресса, спада или плато.");
        sb.AppendLine("2. **Анализ объёма и интенсивности:** Как менялся тоннаж и сложность подходов.");
        sb.AppendLine("3. **Стратегия прогрессии:** Оптимальная схема перегрузки (линейная, волновая, двойная прогрессия).");
        sb.AppendLine("4. **Вспомогательные движения:** Рекомендации по подсобным упражнениям при необходимости.");
        sb.AppendLine("Будь конкретен, опирайся на фактические цифры.");

        return sb.ToString();
    }

    public static string BuildPeriodAnalysisPrompt(AnalyticsSummary summary)
    {
        var sb = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;

        var periodName = summary.Period switch
        {
            AnalyticsPeriod.Days30 => "последние 30 дней",
            AnalyticsPeriod.Days90 => "последние 90 дней",
            AnalyticsPeriod.Days180 => "последние 180 дней",
            AnalyticsPeriod.All => "всё время",
            _ => $"{(int)summary.Period} дней"
        };

        sb.AppendLine("Ты — система аналитики тренировочного процесса.");
        sb.AppendLine("Подготовь объективную сводку тренировочной нагрузки за выбранный период.");
        sb.AppendLine("Отвечай строго на русском языке в формате структурированного Markdown.");
        sb.AppendLine();
        sb.AppendLine($"### Сводка за период: {periodName}");
        sb.AppendLine($"- Тренировок: {summary.TotalWorkouts} (частота: {summary.WorkoutsPerWeek.ToString("0.0", inv)} в неделю)");
        sb.AppendLine($"- Общий объём: {summary.TotalVolumeKg.ToString("N0", inv)} кг ({summary.FormattedTotalVolume})");
        sb.AppendLine($"- Подходов: {summary.TotalSets}, повторений: {summary.TotalReps}");
        sb.AppendLine($"- Базовые / изолирующие подходы: {summary.CompoundSetsCount} / {summary.IsolationSetsCount}");
        sb.AppendLine($"- Средняя длительность: {summary.FormattedAverageDuration}");
        sb.AppendLine($"- Новых личных рекордов (PR): {summary.PersonalRecordsCount}");

        if (summary.WeeklyPoints.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("### Динамика по неделям:");
            foreach (var w in summary.WeeklyPoints)
            {
                sb.AppendLine($"- {w.Label}: {w.WorkoutsCount} трен., объём {w.VolumeKg.ToString("N0", inv)} кг");
            }
        }

        if (summary.MuscleDistribution.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("### Распределение по мышечным группам:");
            foreach (var m in summary.MuscleDistribution)
            {
                sb.AppendLine($"- {m.Name}: {m.SetsCount} подх., {m.VolumeKg.ToString("N0", inv)} кг ({m.Percentage.ToString("0.0", inv)}%)");
            }
        }

        sb.AppendLine();
        sb.AppendLine("### Требования к анализу:");
        sb.AppendLine("1. **Регулярность и объём:** Оцени стабильность тренировок и тренд недельного тоннажа.");
        sb.AppendLine("2. **Баланс нагрузки:** Соотношение базовых/изолирующих упражнений и распределение по мышечным группам (выяви перекосы).");
        sb.AppendLine("3. **Рекомендации на следующий период:** 2–3 конкретных шага по объёму, частоте или акцентам.");

        return sb.ToString();
    }

    public static string BuildOverallProgressPrompt(
        AnalyticsSummary summary,
        IReadOnlyList<Goal> goals,
        IReadOnlyList<BodyMeasurement> measurements,
        IReadOnlyList<PersonalRecordItem> records,
        UserProfile? profile = null)
    {
        var sb = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;

        sb.AppendLine("Ты — аналитический помощник для комплексной оценки тренировочного прогресса.");
        sb.AppendLine("Подготовь целостное резюме по тренировкам, целям, антропометрии и личным рекордам.");
        sb.AppendLine("Отвечай строго на русском языке в формате структурированного Markdown.");
        sb.AppendLine();

        if (profile != null && (profile.GetAge().HasValue || profile.HeightCm.HasValue))
        {
            sb.AppendLine("### Параметры атлета:");
            if (profile.GetAge().HasValue) sb.AppendLine($"- Возраст: {profile.GetAge()!.Value}");
            if (profile.HeightCm.HasValue) sb.AppendLine($"- Рост: {profile.HeightCm.Value.ToString("0.#", inv)} см");
            sb.AppendLine();
        }

        sb.AppendLine("### Тренировки (за 90 дней):");
        sb.AppendLine($"- Количество: {summary.TotalWorkouts} ({summary.WorkoutsPerWeek.ToString("0.0", inv)}/нед.)");
        sb.AppendLine($"- Общий объём: {summary.FormattedTotalVolume}, подходов: {summary.TotalSets}");
        sb.AppendLine($"- Рекордов за период: {summary.PersonalRecordsCount}");
        sb.AppendLine();

        sb.AppendLine("### Цели:");
        if (goals.Count == 0)
        {
            sb.AppendLine("- Активные цели не заданы.");
        }
        else
        {
            foreach (var g in goals.Take(10))
            {
                var status = g.Status == GoalStatus.Achieved || g.IsTargetMet ? "Достигнута" : "В процессе";
                sb.AppendLine($"- {g.Title}: {g.CurrentValue.ToString("0.#", inv)} / {g.TargetValue.ToString("0.#", inv)} (старт: {g.StartValue.ToString("0.#", inv)}, {status})");
            }
        }
        sb.AppendLine();

        sb.AppendLine("### Измерения тела (последние записи):");
        if (measurements.Count == 0)
        {
            sb.AppendLine("- Замеры отсутствуют.");
        }
        else
        {
            foreach (var m in measurements.Take(6))
            {
                var extra = new List<string>();
                if (m.BodyFatPercentage.HasValue) extra.Add($"жир {m.BodyFatPercentage.Value.ToString("0.#", inv)}%");
                if (m.ChestCm.HasValue) extra.Add($"грудь {m.ChestCm.Value.ToString("0.#", inv)} см");
                if (m.WaistCm.HasValue) extra.Add($"талия {m.WaistCm.Value.ToString("0.#", inv)} см");
                if (m.BicepsCm.HasValue) extra.Add($"бицепс {m.BicepsCm.Value.ToString("0.#", inv)} см");
                var suffix = extra.Count > 0 ? $", {string.Join(", ", extra)}" : string.Empty;
                sb.AppendLine($"- {m.Date:dd.MM.yyyy}: вес {m.WeightKg.ToString("0.#", inv)} кг{suffix}");
            }
        }
        sb.AppendLine();

        sb.AppendLine("### Лучшие личные рекорды (топ 10):");
        if (records.Count == 0)
        {
            sb.AppendLine("- Рекорды пока не зафиксированы.");
        }
        else
        {
            foreach (var r in records.Take(10))
            {
                sb.AppendLine($"- {r.ExerciseName}: {r.Weight.ToString("0.#", inv)} кг × {r.Reps} ({r.TypeDisplayName}, {r.AchievedAt:dd.MM.yyyy})");
            }
        }

        sb.AppendLine();
        sb.AppendLine("### Требования к резюме:");
        sb.AppendLine("1. **Общая картина прогресса:** Главные достижения и тенденции (силовые, вес тела, регулярность).");
        sb.AppendLine("2. **Статус целей:** Какие цели близки к выполнению, а какие требуют корректировки.");
        sb.AppendLine("3. **Зоны внимания:** Риски перегруза, плато или нехватки данных.");
        sb.AppendLine("4. **План приоритетов:** 3 конкретных фокуса на ближайший месяц.");

        return sb.ToString();
    }

    public static string BuildStructureNotePrompt(string rawNote)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Ты — помощник для структурирования свободных тренировочных заметок.");
        sb.AppendLine("Преобразуй заметку атлета в аккуратную, краткую и удобную запись дневника на русском языке в формате Markdown.");
        sb.AppendLine("Не выдумывай цифры и факты, которых нет в исходном тексте. Если раздела нет в заметке — не добавляй выдумки.");
        sb.AppendLine();
        sb.AppendLine("### Исходная заметка:");
        sb.AppendLine(rawNote.Trim());
        sb.AppendLine();
        sb.AppendLine("### Желаемая структура (выводи только релевантные пункты):");
        sb.AppendLine("- **Самочувствие и энергия**");
        sb.AppendLine("- **Упражнения и ощущения**");
        sb.AppendLine("- **Техника и замечания**");
        sb.AppendLine("- **Дискомфорт / восстановление**");
        sb.AppendLine("- **План на следующую тренировку**");

        return sb.ToString();
    }
}
