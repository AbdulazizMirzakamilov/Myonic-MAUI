using Myonic.Core.Models;

namespace Myonic.Core.Programs;

public enum TexasCyclePhase
{
    Adaptation,      // Недели 1–4
    Baseline5Pm,     // Неделя 5
    PrBreakthrough,  // Недели 6–12
    Peaking1,        // Пикирование, неделя 1
    Peaking2,        // Пикирование, неделя 2
    Peaking3         // Пикирование, неделя 3 (тест 1ПМ)
}

public enum TexasDayType
{
    Day1Volume,      // Понедельник
    Day2Recovery,    // Среда
    Day3Intensity    // Пятница
}

public sealed record TexasMethodOptions
{
    public const double DefaultWeightStep = 2.5;
    public const double MinFivePmKg = 20.0;
    public const double MaxFivePmKg = 500.0;

    public const string DefaultAuxPull = "Румынская тяга";
    public const string DefaultAuxArms = "Растянутый суперсет: бицепс+трицепс";
    public const string DefaultAuxBack = "Тяга верхнего блока узким/широким хватом";
    public const string DefaultAuxVertPress = "Жим гантелей сидя";
    public const string DefaultAuxCore = "Молитва в блоке";

    public static readonly IReadOnlyList<string> AuxPullOptions =
    [
        "Румынская тяга",
        "Становая тяга с плинтов (ниже колена)",
        "Тяга трэп-грифа",
        "Становая тяга рывковым хватом на прямых ногах",
        "Обратная гиперэкстензия",
        "Glute Ham Raise (GHR)"
    ];

    public static readonly IReadOnlyList<string> AuxBackOptions =
    [
        "Тяга верхнего блока узким/широким хватом",
        "Подтягивания",
        "Вертикальная тяга в хамере",
        "Тяга пендли",
        "Тяга в наклоне",
        "Горизонтальная тяга блока узким/широким хватом"
    ];

    public static readonly IReadOnlyList<string> AuxVertPressOptions =
    [
        "Жим гантелей сидя",
        "Жим штанги стоя",
        "Армейский жим гирь",
        "Отжимания в стойке на руках",
        "Z-жим"
    ];

    public static readonly IReadOnlyList<string> AuxCoreOptions =
    [
        "Молитва в блоке",
        "Копенгагенская планка",
        "Скручивания лежа на полу",
        "Подъем ног в висе",
        "Скручивания на фитболе"
    ];

    public double Squat5Pm { get; init; } = 120.0;
    public double Bench5Pm { get; init; } = 90.0;
    public double Deadlift5Pm { get; init; } = 140.0;

    public string AuxPull { get; init; } = DefaultAuxPull;
    public string AuxArms { get; init; } = DefaultAuxArms;
    public string AuxBack { get; init; } = DefaultAuxBack;
    public string AuxVertPress { get; init; } = DefaultAuxVertPress;
    public string AuxCore { get; init; } = DefaultAuxCore;

    public bool IncludePeakingBlock { get; init; }
    public double? PeakSquat5PmOverride { get; init; }
    public double? PeakBench5PmOverride { get; init; }
    public double? PeakDeadlift5PmOverride { get; init; }
}

public sealed record TexasExercisePlan(
    string Key,
    string Name,
    string CanonicalLookupName,
    ExerciseType Type,
    MuscleGroup PrimaryMuscleGroup,
    int Sets,
    int RepsMin,
    int? RepsMax,
    double? WeightKg,
    double? RpeMin,
    double? RpeMax,
    string? RpeDisplay,
    string? Notes,
    bool IsMainLift,
    int? RestSeconds = null)
{
    public string RepsDisplay => RepsMax.HasValue && RepsMax.Value > RepsMin
        ? $"{RepsMin}–{RepsMax.Value}"
        : RepsMin.ToString();

    public string SummaryDisplay
    {
        get
        {
            var weight = WeightKg.HasValue && WeightKg.Value > 0 ? $" @ {WeightKg.Value:0.#} кг" : string.Empty;
            var rpe = !string.IsNullOrWhiteSpace(RpeDisplay) ? $" · {RpeDisplay}" : string.Empty;
            return $"{Sets}×{RepsDisplay}{weight}{rpe}";
        }
    }
}

public sealed record TexasWorkoutDayPlan(
    TexasDayType DayType,
    DayOfWeek DefaultDayOfWeek,
    string Title,
    string ShortTitle,
    IReadOnlyList<TexasExercisePlan> Exercises);

public sealed record TexasWeekPlan(
    int Index,
    int WeekNumber,
    bool IsPeakingWeek,
    TexasCyclePhase Phase,
    string DisplayLabel,
    string PhaseDescription,
    TexasWorkoutDayPlan Day1,
    TexasWorkoutDayPlan Day2,
    TexasWorkoutDayPlan Day3);

/// <summary>
/// Математический движок программы «Техасский Метод» (12 недель + опциональный блок пикирования 3 недели).
/// </summary>
public static class TexasMethodEngine
{
    public const double Step = TexasMethodOptions.DefaultWeightStep;
    public const int MainCycleWeeks = 12;
    public const int PeakingWeeks = 3;

    public const string PlateauProtocolSummary =
        "Застой в День интенсивности (1×5): переход 1×5 → 2×3 → 3×2 → 5×1 → сброс на 10–15 кг и возврат к 1×5. " +
        "Правило 6 повторений: при 4 повт. добить +2 и перейти на 3×2; при 3 повт. добить +3 и перейти на 2×3. " +
        "Застой в День объёма (5×5): переход на 8×3 на 3–5 недель, затем возврат к 5×5 с последнего успешного веса. " +
        "В День 3 работа до отказа запрещена (строго ≤ RPE 9.0).";

    public static double RoundWeight(double weight, double step = Step)
    {
        if (step <= 0) return weight;
        return Math.Round(weight / step, MidpointRounding.AwayFromZero) * step;
    }

    public static void ValidateOptions(TexasMethodOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ValidateFivePm(options.Squat5Pm, nameof(options.Squat5Pm), "приседаний");
        ValidateFivePm(options.Bench5Pm, nameof(options.Bench5Pm), "жима лёжа");
        ValidateFivePm(options.Deadlift5Pm, nameof(options.Deadlift5Pm), "становой тяги");

        if (options.PeakSquat5PmOverride.HasValue)
            ValidateFivePm(options.PeakSquat5PmOverride.Value, nameof(options.PeakSquat5PmOverride), "приседаний (пикирование)");
        if (options.PeakBench5PmOverride.HasValue)
            ValidateFivePm(options.PeakBench5PmOverride.Value, nameof(options.PeakBench5PmOverride), "жима лёжа (пикирование)");
        if (options.PeakDeadlift5PmOverride.HasValue)
            ValidateFivePm(options.PeakDeadlift5PmOverride.Value, nameof(options.PeakDeadlift5PmOverride), "становой тяги (пикирование)");
    }

    private static void ValidateFivePm(double value, string paramName, string label)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) ||
            value < TexasMethodOptions.MinFivePmKg || value > TexasMethodOptions.MaxFivePmKg)
        {
            throw new ArgumentOutOfRangeException(
                paramName,
                $"5ПМ для {label} должен быть от {TexasMethodOptions.MinFivePmKg:0} до {TexasMethodOptions.MaxFivePmKg:0} кг.");
        }
    }

    public static IReadOnlyList<TexasWeekPlan> GenerateCycle(TexasMethodOptions options)
    {
        ValidateOptions(options);

        var auxPull = CleanOrDefault(options.AuxPull, TexasMethodOptions.DefaultAuxPull);
        var auxArms = CleanOrDefault(options.AuxArms, TexasMethodOptions.DefaultAuxArms);
        var auxBack = CleanOrDefault(options.AuxBack, TexasMethodOptions.DefaultAuxBack);
        var auxPress = CleanOrDefault(options.AuxVertPress, TexasMethodOptions.DefaultAuxVertPress);
        var auxCore = CleanOrDefault(options.AuxCore, TexasMethodOptions.DefaultAuxCore);

        var totalWeeks = MainCycleWeeks + (options.IncludePeakingBlock ? PeakingWeeks : 0);
        var weeks = new List<TexasWeekPlan>(totalWeeks);

        for (int w = 1; w <= MainCycleWeeks; w++)
        {
            double offset = (w - 1) * Step;

            // День 3 (Пятница): линейная прогрессия от 5ПМ - 10 кг с шагом +2.5 кг/неделю
            double squatD3 = Math.Max(Step, RoundWeight(options.Squat5Pm - 10.0 + offset));
            double benchD3 = Math.Max(Step, RoundWeight(options.Bench5Pm - 10.0 + offset));
            double deadliftD3 = Math.Max(Step, RoundWeight(options.Deadlift5Pm - 10.0 + offset));

            // День 1 (Понедельник): 90% от веса пятницы
            double squatD1 = Math.Max(Step, RoundWeight(squatD3 * 0.90));
            double benchD1 = Math.Max(Step, RoundWeight(benchD3 * 0.90));

            // День 2 (Среда): 80% от веса понедельника
            double squatD2 = Math.Max(Step, RoundWeight(squatD1 * 0.80));
            double benchD2 = Math.Max(Step, RoundWeight(benchD1 * 0.80));

            TexasCyclePhase phase;
            string phaseDesc;

            if (w <= 4)
            {
                phase = TexasCyclePhase.Adaptation;
                phaseDesc = "Фаза 1: Разгон и адаптация (вход в цикл)";
            }
            else if (w == 5)
            {
                phase = TexasCyclePhase.Baseline5Pm;
                phaseDesc = "Фаза 2: Выход на исходный 5ПМ";
            }
            else
            {
                phase = TexasCyclePhase.PrBreakthrough;
                double prGained = RoundWeight((w - 5) * Step);
                phaseDesc = $"Фаза 3: Прорыв рекордов (+{prGained:0.#} кг к начальному 5ПМ)";
            }

            var day1 = new TexasWorkoutDayPlan(
                TexasDayType.Day1Volume,
                DayOfWeek.Monday,
                "День 1: Объём (Понедельник)",
                "День 1: Объём",
                [
                    MainSquat("sq_d1", 5, 5, squatD1, null, null, null, restSeconds: 240),
                    MainBench("bp_d1", 5, 5, benchD1, null, null, null, restSeconds: 240),
                    AuxPullPlan("aux_pull", auxPull, 2, 5, 8.0, "RPE 8.0"),
                    AuxArmsPlan("aux_arms", auxArms, 5, 8, 12, 8.0, 9.0, "RPE 8.0–9.0", "Полноценный отдых между бицепсом и трицепсом"),
                    AuxCorePlan("aux_core_d1", auxCore, 3, 5, 8, 9.0, "RPE 9.0")
                ]);

            var day2 = new TexasWorkoutDayPlan(
                TexasDayType.Day2Recovery,
                DayOfWeek.Wednesday,
                "День 2: Восстановление (Среда)",
                "День 2: Восстановление",
                [
                    MainSquat("sq_d2", 2, 5, squatD2, null, null, "Восстановительный вес (80% от Пн)", restSeconds: 180),
                    MainBench("bp_d2", 3, 5, benchD2, null, null, "Восстановительный вес (80% от Пн)", restSeconds: 180),
                    AuxBackPlan("aux_back", auxBack, 3, 8, 12, 8.0, 9.0, "RPE 8.0–9.0"),
                    AuxPressPlan("aux_press", auxPress, 2, 5, 8, 8.0, "RPE 8.0")
                ]);

            var day3 = new TexasWorkoutDayPlan(
                TexasDayType.Day3Intensity,
                DayOfWeek.Friday,
                "День 3: Интенсивность (Пятница)",
                "День 3: Интенсивность",
                [
                    MainSquat("sq_d3", 1, 5, squatD3, 9.0, "≤ RPE 9.0", "Без отказа: минимум 1 чистый повтор в запасе", restSeconds: 300),
                    MainBench("bp_d3", 1, 5, benchD3, 9.0, "≤ RPE 9.0", "Без отказа: минимум 1 чистый повтор в запасе", restSeconds: 300),
                    MainDeadlift("dl_d3", 1, 5, deadliftD3, 9.0, "≤ RPE 9.0", "Без отказа: минимум 1 чистый повтор в запасе", restSeconds: 300),
                    AuxCorePlan("aux_core_d3", auxCore, 3, 9, 12, 9.0, "RPE 9.0")
                ]);

            weeks.Add(new TexasWeekPlan(
                Index: w,
                WeekNumber: w,
                IsPeakingWeek: false,
                Phase: phase,
                DisplayLabel: $"Неделя {w}",
                PhaseDescription: phaseDesc,
                Day1: day1,
                Day2: day2,
                Day3: day3));
        }

        if (options.IncludePeakingBlock)
        {
            double peakSquat = options.PeakSquat5PmOverride ?? (options.Squat5Pm + 17.5);
            double peakBench = options.PeakBench5PmOverride ?? (options.Bench5Pm + 17.5);
            double peakDeadlift = options.PeakDeadlift5PmOverride ?? (options.Deadlift5Pm + 17.5);

            // Пикирование — Неделя 1 (тройки)
            double p1SqD3 = Math.Max(Step, RoundWeight(peakSquat + 2.5));
            double p1BpD3 = Math.Max(Step, RoundWeight(peakBench + 2.5));
            double p1DlD3 = Math.Max(Step, RoundWeight(peakDeadlift + 2.5));
            double p1SqD1 = Math.Max(Step, RoundWeight(p1SqD3 * 0.90));
            double p1BpD1 = Math.Max(Step, RoundWeight(p1BpD3 * 0.90));
            double p1SqD2 = Math.Max(Step, RoundWeight(p1SqD1 * 0.80));
            double p1BpD2 = Math.Max(Step, RoundWeight(p1BpD1 * 0.80));

            weeks.Add(new TexasWeekPlan(
                Index: MainCycleWeeks + 1,
                WeekNumber: 1,
                IsPeakingWeek: true,
                Phase: TexasCyclePhase.Peaking1,
                DisplayLabel: "Пикирование 1",
                PhaseDescription: "Пикирование, неделя 1: переход на тройки",
                Day1: new TexasWorkoutDayPlan(
                    TexasDayType.Day1Volume,
                    DayOfWeek.Monday,
                    "День 1: Объём — тройки (Понедельник)",
                    "День 1: Объём",
                    [
                        MainSquat("p1_sq_d1", 3, 3, p1SqD1, null, null, null, restSeconds: 240),
                        MainBench("p1_bp_d1", 3, 3, p1BpD1, null, null, null, restSeconds: 240),
                        AuxPullPlan("p1_aux_pull", auxPull, 2, 3, 8.0, "RPE 8.0"),
                        AuxArmsPlan("p1_aux_arms", auxArms, 5, 5, 8, 8.0, 9.0, "RPE 8.0–9.0"),
                        AuxCorePlan("p1_aux_core_d1", auxCore, 3, 5, 8, 9.0, "RPE 9.0")
                    ]),
                Day2: new TexasWorkoutDayPlan(
                    TexasDayType.Day2Recovery,
                    DayOfWeek.Wednesday,
                    "День 2: Восстановление (Среда)",
                    "День 2: Восстановление",
                    [
                        MainSquat("p1_sq_d2", 2, 5, p1SqD2, null, null, "Восстановительный вес", restSeconds: 180),
                        MainBench("p1_bp_d2", 2, 5, p1BpD2, null, null, "Восстановительный вес", restSeconds: 180),
                        AuxBackPlan("p1_aux_back", auxBack, 3, 5, 8, 8.0, 9.0, "RPE 8.0–9.0"),
                        AuxPressPlan("p1_aux_press", auxPress, 2, 5, 8, 8.0, "RPE 8.0")
                    ]),
                Day3: new TexasWorkoutDayPlan(
                    TexasDayType.Day3Intensity,
                    DayOfWeek.Friday,
                    "День 3: Интенсивность — тройки (Пятница)",
                    "День 3: Интенсивность",
                    [
                        MainSquat("p1_sq_d3", 2, 3, p1SqD3, 9.0, "≤ RPE 9.0", "Без отказа", restSeconds: 300),
                        MainBench("p1_bp_d3", 2, 3, p1BpD3, 9.0, "≤ RPE 9.0", "Без отказа", restSeconds: 300),
                        MainDeadlift("p1_dl_d3", 2, 3, p1DlD3, 9.0, "≤ RPE 9.0", "Без отказа", restSeconds: 300),
                        AuxCorePlan("p1_aux_core_d3", auxCore, 3, 9, 12, 9.0, "RPE 9.0")
                    ])));

            // Пикирование — Неделя 2 (двойки, синглы, отсечение подсобки)
            double p2SqD3 = Math.Max(Step, RoundWeight(peakSquat + 5.0));
            double p2BpD3 = Math.Max(Step, RoundWeight(peakBench + 5.0));
            double p2DlD3 = Math.Max(Step, RoundWeight(peakDeadlift + 5.0));
            double p2SqD1 = Math.Max(Step, RoundWeight(p2SqD3 * 0.90));
            double p2BpD1 = Math.Max(Step, RoundWeight(p2BpD3 * 0.90));
            double p2SqD2 = Math.Max(Step, RoundWeight(p2SqD1 * 0.80));
            double p2BpD2 = Math.Max(Step, RoundWeight(p2BpD1 * 0.80));

            weeks.Add(new TexasWeekPlan(
                Index: MainCycleWeeks + 2,
                WeekNumber: 2,
                IsPeakingWeek: true,
                Phase: TexasCyclePhase.Peaking2,
                DisplayLabel: "Пикирование 2",
                PhaseDescription: "Пикирование, неделя 2: двойки, синглы и отсечение подсобки",
                Day1: new TexasWorkoutDayPlan(
                    TexasDayType.Day1Volume,
                    DayOfWeek.Monday,
                    "День 1: Объём — двойки (Понедельник)",
                    "День 1: Объём",
                    [
                        MainSquat("p2_sq_d1", 3, 2, p2SqD1, null, null, null, restSeconds: 240),
                        MainBench("p2_bp_d1", 3, 2, p2BpD1, null, null, null, restSeconds: 240),
                        AuxPullPlan("p2_aux_pull", auxPull, 2, 2, 7.0, "RPE 7.0", "Руки, плечи и пресс исключены для разгрузки ЦНС")
                    ]),
                Day2: new TexasWorkoutDayPlan(
                    TexasDayType.Day2Recovery,
                    DayOfWeek.Wednesday,
                    "День 2: Восстановление (Среда)",
                    "День 2: Восстановление",
                    [
                        MainSquat("p2_sq_d2", 2, 5, p2SqD2, null, null, "Восстановительный вес", restSeconds: 180),
                        MainBench("p2_bp_d2", 3, 5, p2BpD2, null, null, "Восстановительный вес", restSeconds: 180)
                    ]),
                Day3: new TexasWorkoutDayPlan(
                    TexasDayType.Day3Intensity,
                    DayOfWeek.Friday,
                    "День 3: Синглы (Пятница)",
                    "День 3: Синглы",
                    [
                        MainSquat("p2_sq_d3", 3, 1, p2SqD3, 9.0, "≤ RPE 9.0", "Тяжёлые синглы без отказа", restSeconds: 300),
                        MainBench("p2_bp_d3", 3, 1, p2BpD3, 9.0, "≤ RPE 9.0", "Тяжёлые синглы без отказа", restSeconds: 300),
                        MainDeadlift("p2_dl_d3", 3, 1, p2DlD3, 9.0, "≤ RPE 9.0", "Тяжёлые синглы без отказа", restSeconds: 300)
                    ])));

            // Пикирование — Неделя 3 (подводка и тест 1ПМ)
            double p3SqD1 = Math.Max(Step, RoundWeight(peakSquat + 7.5));
            double p3BpD1 = Math.Max(Step, RoundWeight(peakBench + 7.5));
            double p3DlD1 = Math.Max(Step, RoundWeight(peakDeadlift + 7.5));
            double p3SqD2 = Math.Max(Step, RoundWeight(p3SqD1 * 0.80));
            double p3BpD2 = Math.Max(Step, RoundWeight(p3BpD1 * 0.80));
            double p3DlD2 = Math.Max(Step, RoundWeight(p3DlD1 * 0.80));

            weeks.Add(new TexasWeekPlan(
                Index: MainCycleWeeks + 3,
                WeekNumber: 3,
                IsPeakingWeek: true,
                Phase: TexasCyclePhase.Peaking3,
                DisplayLabel: "Пикирование 3",
                PhaseDescription: "Пикирование, неделя 3: подводка и тест 1ПМ",
                Day1: new TexasWorkoutDayPlan(
                    TexasDayType.Day1Volume,
                    DayOfWeek.Monday,
                    "День 1: Тонус (Понедельник)",
                    "День 1: Тонус",
                    [
                        MainSquat("p3_sq_d1", 2, 1, p3SqD1, null, null, "Подводящие синглы", restSeconds: 240),
                        MainBench("p3_bp_d1", 2, 1, p3BpD1, null, null, "Подводящие синглы", restSeconds: 240),
                        MainDeadlift("p3_dl_d1", 2, 1, p3DlD1, null, null, "Подводящие синглы", restSeconds: 240)
                    ]),
                Day2: new TexasWorkoutDayPlan(
                    TexasDayType.Day2Recovery,
                    DayOfWeek.Wednesday,
                    "День 2: Разгрузка (Среда)",
                    "День 2: Разгрузка",
                    [
                        MainSquat("p3_sq_d2", 2, 1, p3SqD2, null, null, "Лёгкие разгрузочные синглы (80% от Пн)", restSeconds: 180),
                        MainBench("p3_bp_d2", 2, 1, p3BpD2, null, null, "Лёгкие разгрузочные синглы (80% от Пн)", restSeconds: 180),
                        MainDeadlift("p3_dl_d2", 2, 1, p3DlD2, null, null, "Лёгкие разгрузочные синглы (80% от Пн)", restSeconds: 180)
                    ]),
                Day3: new TexasWorkoutDayPlan(
                    TexasDayType.Day3Intensity,
                    DayOfWeek.Friday,
                    "День 3: Финал — тест 1ПМ (Пятница)",
                    "День 3: Тест 1ПМ",
                    [
                        MainSquat("p3_sq_d3", 3, 1, null, 10.0, "Макс", "ТЕСТ 1ПМ: 1–3 попытки на максимум", restSeconds: 360),
                        MainBench("p3_bp_d3", 3, 1, null, 10.0, "Макс", "ТЕСТ 1ПМ: 1–3 попытки на максимум", restSeconds: 360),
                        MainDeadlift("p3_dl_d3", 3, 1, null, 10.0, "Макс", "ТЕСТ 1ПМ: 1–3 попытки на максимум", restSeconds: 360)
                    ])));
        }

        return weeks;
    }

    private static string CleanOrDefault(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();

    private static TexasExercisePlan MainSquat(
        string key, int sets, int reps, double? weight, double? rpe, string? rpeDisplay, string? notes, int restSeconds) =>
        new(key, "Приседания со штангой", "Приседания со штангой", ExerciseType.Compound, MuscleGroup.Quadriceps,
            sets, reps, null, weight, rpe, null, rpeDisplay, notes, IsMainLift: true, RestSeconds: restSeconds);

    private static TexasExercisePlan MainBench(
        string key, int sets, int reps, double? weight, double? rpe, string? rpeDisplay, string? notes, int restSeconds) =>
        new(key, "Жим штанги лёжа", "Жим лёжа", ExerciseType.Compound, MuscleGroup.Chest,
            sets, reps, null, weight, rpe, null, rpeDisplay, notes, IsMainLift: true, RestSeconds: restSeconds);

    private static TexasExercisePlan MainDeadlift(
        string key, int sets, int reps, double? weight, double? rpe, string? rpeDisplay, string? notes, int restSeconds) =>
        new(key, "Становая тяга (классика/сумо)", "Становая тяга", ExerciseType.Compound, MuscleGroup.Back,
            sets, reps, null, weight, rpe, null, rpeDisplay, notes, IsMainLift: true, RestSeconds: restSeconds);

    private static TexasExercisePlan AuxPullPlan(
        string key, string name, int sets, int reps, double rpe, string rpeDisplay, string? notes = null) =>
        new(key, name, name, ExerciseType.Compound, MuscleGroup.Hamstrings,
            sets, reps, null, null, rpe, null, rpeDisplay, notes, IsMainLift: false, RestSeconds: 180);

    private static TexasExercisePlan AuxArmsPlan(
        string key, string name, int sets, int repsMin, int repsMax, double rpeMin, double rpeMax, string rpeDisplay, string? notes = null) =>
        new(key, name, name, ExerciseType.Isolation, MuscleGroup.Biceps,
            sets, repsMin, repsMax, null, rpeMin, rpeMax, rpeDisplay, notes, IsMainLift: false, RestSeconds: 90);

    private static TexasExercisePlan AuxBackPlan(
        string key, string name, int sets, int repsMin, int repsMax, double rpeMin, double rpeMax, string rpeDisplay) =>
        new(key, name, MapBackLookup(name), ExerciseType.Compound, MuscleGroup.Back,
            sets, repsMin, repsMax, null, rpeMin, rpeMax, rpeDisplay, null, IsMainLift: false, RestSeconds: 120);

    private static TexasExercisePlan AuxPressPlan(
        string key, string name, int sets, int repsMin, int repsMax, double rpe, string rpeDisplay) =>
        new(key, name, name, ExerciseType.Compound, MuscleGroup.Shoulders,
            sets, repsMin, repsMax, null, rpe, null, rpeDisplay, null, IsMainLift: false, RestSeconds: 150);

    private static TexasExercisePlan AuxCorePlan(
        string key, string name, int sets, int repsMin, int repsMax, double rpe, string rpeDisplay) =>
        new(key, name, name, ExerciseType.Isolation, MuscleGroup.Abs,
            sets, repsMin, repsMax, null, rpe, null, rpeDisplay, null, IsMainLift: false, RestSeconds: 90);

    private static string MapBackLookup(string name)
    {
        if (string.Equals(name, "Тяга верхнего блока узким/широким хватом", StringComparison.OrdinalIgnoreCase))
            return "Тяга верхнего блока";
        if (string.Equals(name, "Тяга в наклоне", StringComparison.OrdinalIgnoreCase))
            return "Тяга штанги в наклоне";
        return name;
    }
}
