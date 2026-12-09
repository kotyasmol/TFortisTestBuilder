using System;
using System.Linq;
using CommunityToolkit.Mvvm.Input;

namespace TestBuilder.ViewModels.StepVM;

public partial class ForEachSlaveNodeViewModel
{
    // Old device loops could retain a hidden count from the independent repeat mode.
    // Preserve it on save, but never turn it into additional hardware operations.
    internal int? InactiveRepeatCount { get; set; }
    public bool RepeatPerDevice => !RepeatOnSameSlave && RepeatCount > 1;
    public bool ShowRepeatOptions => RepeatCount > 1;
    public bool ShowCounter => RepeatOnSameSlave || ShowRepeatOptions;
    public bool CanDecreaseCount => RepeatCount > 1;
    public bool CanIncreaseCount => RepeatCount < 100000;
    public string RunCountLabel => UntilSuccess && ShowRepeatOptions ? "Максимум попыток" : "Сколько раз выполнить";

    // Only profiles saved before timed retries may use the attempt limit alone.
    public int? TimeoutInputSeconds
    {
        get => RetryTimeoutSeconds;
        set => RetryTimeoutSeconds = value ?? (RetryTimeoutSeconds.HasValue ? DefaultRetryTimeoutSeconds : null);
    }

    public decimal PauseSeconds
    {
        get => RepeatDelayMs / 1000m;
        set => RepeatDelayMs = (int)decimal.Round(value * 1000m, 0, MidpointRounding.AwayFromZero);
    }

    [RelayCommand]
    private void IncreaseCount() { if (CanIncreaseCount) RepeatCount++; }

    [RelayCommand]
    private void DecreaseCount() { if (CanDecreaseCount) RepeatCount--; }

    public string RunSummary
    {
        get
        {
            if (RepeatCount is < 1 or > 100000) return "Укажите число от 1 до 100 000.";
            if (!RepeatOnSameSlave && !HasSelection)
            {
                if (!IsSingleDevice) return "Включите нужные устройства.";
                return HasDevices ? "Выберите устройство из списка." :
                    "Подключите стенд или выберите «Выполнять без выбора ID» для команд консоли.";
            }
            var order = !RepeatOnSameSlave && DeviceIds.Length <= 4
                ? string.Join(" → ", DeviceIds.Select(id => $"ID {id}")) + ". " : "";
            if (ShowRepeatOptions && UntilSuccess)
            {
                var many = !RepeatOnSameSlave && DeviceIds.Length > 1;
                var limit = RetryTimeoutSeconds is int seconds ? $"за {seconds} с" : "без ограничения времени";
                var attempts = RepeatCount % 10 == 1 && RepeatCount % 100 != 11 ? "попытки" : "попыток";
                var outcome = StopOnError ? "выход «Нет»" : many
                    ? "ошибка в отчёте и переход к следующему ID" : "ошибка в отчёте и продолжение проверки";
                var targets = order.Length > 0 ? order.TrimEnd(' ', '.') + "\n" : "";
                return targets + (many ? "На каждом устройстве до " : "До ") + $"{RepeatCount} {attempts} {limit}.\nЕсли проверка не прошла — {outcome}.";
            }
            var count = Times(RepeatCount);
            if (RepeatOnSameSlave) return $"Выполнить шаги {count}.";
            if (DeviceIds.Length == 1) return $"ID {DeviceIds[0]} — {count}.";
            return order + $"На каждом {count}. Всего {Times(DeviceIds.Length * RepeatCount)}.";
        }
    }

    private static string Times(int number) =>
        $"{number} " + (number % 10 is 2 or 3 or 4 && number % 100 is not (12 or 13 or 14) ? "раза" : "раз");

    private void RefreshRepeatLabels()
    {
        OnPropertyChanged(nameof(ShowRepeatOptions));
        OnPropertyChanged(nameof(ShowCounter));
        OnPropertyChanged(nameof(CanDecreaseCount));
        OnPropertyChanged(nameof(CanIncreaseCount));
        OnPropertyChanged(nameof(RunCountLabel));
        OnPropertyChanged(nameof(RunSummary));
    }

    partial void OnRepeatCountChanged(int value) => RefreshRepeatLabels();
    partial void OnUntilSuccessChanged(bool value) => RefreshRepeatLabels();
    partial void OnRepeatDelayMsChanged(int value) => OnPropertyChanged(nameof(PauseSeconds));

    private void ValidateRepeats()
    {
        if (RepeatCount is < 1 or > 100000)
            throw new InvalidOperationException($"Цикл «{DisplayTitle}»: укажите число выполнений от 1 до 100 000.");
        if (!ShowCounter) return;
        if (ShowRepeatOptions && UntilSuccess && RetryTimeoutSeconds is < 1 or > 86400)
            throw new InvalidOperationException($"Цикл «{DisplayTitle}»: укажите время ожидания от 1 до 86 400 секунд.");
        if (RepeatDelayMs is < 0 or > 3600000)
            throw new InvalidOperationException($"Цикл «{DisplayTitle}»: пауза должна быть от 0 до 3600 секунд.");
        if (string.IsNullOrWhiteSpace(IndexVariable) || IndexVariable == "slaveId")
            throw new InvalidOperationException($"Цикл «{DisplayTitle}»: в разделе «Дополнительно» укажите имя счётчика, например iteration.");
    }
}
