using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TestBuilder.Domain.Execution;
using TestBuilder.Domain.Modbus;
using TestBuilder.Services.Logging;

namespace TestBuilder.Domain.Steps
{
    /// <summary>
    /// Выполняет вложенный граф на каждом выбранном устройстве.
    /// </summary>
    public sealed class ForEachSlaveStep : ITestStep
    {
        private readonly bool _keepAddress;
        private readonly bool _repeatPerDevice;
        private readonly int _repeatCount;
        private readonly string _indexVariable;
        private readonly bool _untilSuccess;
        private readonly int _repeatDelayMs;
        private readonly int? _retryTimeoutSeconds;
        private readonly byte[] _slaveIds;
        private readonly bool _stopOnError;
        private readonly CompiledGraph _bodyGraph;
        private readonly ILogger _logger;

        public ForEachSlaveStep(
            byte fromSlaveId,
            byte toSlaveId,
            byte step,
            bool stopOnError,
            CompiledGraph bodyGraph,
            ILogger logger, bool repeatOnSameSlave = false, int repeatCount = 1,
            string indexVariable = "iteration", bool untilSuccess = false, int repeatDelayMs = 0,
            byte[]? selectedSlaveIds = null, int? retryTimeoutSeconds = null)
        {
            _slaveIds = LoopDevices.Resolve(fromSlaveId, toSlaveId, step, selectedSlaveIds);
            _stopOnError = stopOnError;
            _bodyGraph = bodyGraph;
            _logger = logger;
            _keepAddress = repeatOnSameSlave;
            // Direct range callers predate per-device repeats and can carry an inactive count.
            _repeatPerDevice = selectedSlaveIds != null && repeatCount > 1;
            _repeatCount = repeatCount;
            _indexVariable = indexVariable;
            _untilSuccess = untilSuccess;
            _repeatDelayMs = repeatDelayMs;
            _retryTimeoutSeconds = untilSuccess && repeatCount > 1 ? retryTimeoutSeconds : null;
        }

        public async Task<StepResult> ExecuteAsync(
            TestContext context,
            CancellationToken cancellationToken)
        {
            var executor = new TestExecutor();
            if (_keepAddress) return await RepeatAsync(executor, context, cancellationToken, "Цикл For");
            var stopOnError = _stopOnError;
            if (_slaveIds.Length == 0)
            {
                const string message = "В цикле не выбрано ни одного устройства.";
                _logger.Warning($"[ОШИБКА] {message}", TestErrorCode.Loop);
                context.AddReportEntry("Цикл For", false, message);
                return stopOnError ? StepResult.False : StepResult.Next;
            }

            _logger.Info($"[ШАГ] Цикл For → устройства: {string.Join(", ", _slaveIds)}.");

            var previousSlave = context.CurrentSlaveId;
            var hadPreviousVariable = context.Variables.TryGetValue("slaveId", out var previousVariable);
            try
            {
                foreach (var slaveId in _slaveIds)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    context.CurrentSlaveId = slaveId;
                    context.SetVariable("slaveId", slaveId);

                    _logger.Info($"[ШАГ] Итерация: устройство {slaveId}.");

                    if (_repeatPerDevice)
                    {
                        var deviceResult = await RepeatAsync(executor, context, cancellationToken, $"Цикл For: устройство {slaveId}");
                        if (deviceResult == StepResult.False) return StepResult.False;
                        continue;
                    }

                    var failureState = ExecutionFailureState.Capture(context);
                    var result = await ExecuteIterationAsync(executor, context, cancellationToken,
                        $"Цикл For: устройство {slaveId}", tolerateException: !stopOnError);

                    if (result != ExecutionStatus.Completed)
                    {
                        _logger.Warning(
                            $"[ОШИБКА] Итерация устройство {slaveId} — ошибка. Стоп при ошибке: {(stopOnError ? "да" : "нет")}.",
                            (context.CriticalFailure ?? context.Failure)?.Code ?? TestErrorCode.Loop);

                        if (stopOnError)
                            return StepResult.False;
                        failureState.Restore(context);
                    }
                }
            }
            finally
            {
                context.CurrentSlaveId = previousSlave;
                if (hadPreviousVariable) context.Variables["slaveId"] = previousVariable!;
                else context.Variables.Remove("slaveId");
            }

            _logger.Info(
                $"[OK] Цикл For завершён. Устройств: {_slaveIds.Length}.");

            return StepResult.Next;
        }
        private async Task<StepResult> RepeatAsync(TestExecutor executor, TestContext context, CancellationToken parentToken, string scope)
        {
            if (_repeatCount is < 1 or > 100000 || _repeatDelayMs is < 0 or > 3600000 ||
                _retryTimeoutSeconds is < 1 or > 86400 ||
                string.IsNullOrWhiteSpace(_indexVariable) || _indexVariable == "slaveId")
            {
                _logger.Warning("[ОШИБКА] For: число повторов 1..100000, задержка 0..3600000 мс, таймаут 1..86400 с; нужна отдельная переменная счётчика.");
                context.AddReportEntry("Цикл For", false, "Некорректные параметры повторов.");
                return _stopOnError ? StepResult.False : StepResult.Next;
            }
            var previousSlave = context.CurrentSlaveId;
            var hadIndex = context.Variables.TryGetValue(_indexVariable, out var previousIndex);
            var initialCritical = context.HasCriticalError;
            var failureState = ExecutionFailureState.Capture(context);
            var reportStart = context.ReportEntries.Count;
            // One deadline for the whole device, including body steps and delays.
            // Await cancellation and cleanup before touching the next device.
            using var timeout = _retryTimeoutSeconds.HasValue
                ? CancellationTokenSource.CreateLinkedTokenSource(parentToken) : null;
            var token = timeout?.Token ?? parentToken;
            if (_retryTimeoutSeconds is int seconds) timeout!.CancelAfter(TimeSpan.FromSeconds(seconds));
            var anyFailure = false;
            try
            {
                for (var i = 1; i <= _repeatCount; i++)
                {
                    token.ThrowIfCancellationRequested();
                    await context.WaitWhilePausedAsync(token);
                    if (i > 1 && _repeatDelayMs > 0) await Task.Delay(_repeatDelayMs, token);
                    token.ThrowIfCancellationRequested();
                    context.CurrentSlaveId = previousSlave;
                    context.SetVariable(_indexVariable, i);
                    if (!_keepAddress && previousSlave is { } id) context.SetVariable("slaveId", id);
                    _logger.Info($"[ШАГ] {scope}: попытка {i} из {_repeatCount}.");
                    var iterationReportStart = context.ReportEntries.Count;
                    var result = await ExecuteIterationAsync(executor, context, token,
                        $"{scope}: повтор {i}", tolerateException: !_stopOnError || _untilSuccess);
                    token.ThrowIfCancellationRequested();
                    var success = result == ExecutionStatus.Completed && context.HasCriticalError == initialCritical &&
                        (!_untilSuccess || !context.ReportEntries.Skip(iterationReportStart).Any(entry => !entry.IsSuccess));
                    if (success && _untilSuccess) return StepResult.Next;
                    if (!success)
                    {
                        anyFailure = true;
                        if (!_untilSuccess && _stopOnError) return StepResult.False;
                        if (_untilSuccess && i < _repeatCount)
                        {
                            // Failed attempts are diagnostics, not final product failures.
                            failureState.Restore(context);
                            context.ReportEntries.RemoveRange(reportStart, context.ReportEntries.Count - reportStart);
                        }
                        else if (!_stopOnError) failureState.Restore(context);
                    }
                }
                return anyFailure && _stopOnError ? StepResult.False : StepResult.Next;
            }
            catch (OperationCanceledException error) when (timeout?.IsCancellationRequested == true &&
                !parentToken.IsCancellationRequested && !ExecutionCleanupException.Contains(error))
            {
                failureState.Restore(context);
                context.CurrentSlaveId = previousSlave;
                var reason = $"За {_retryTimeoutSeconds} с проверка не прошла. Время ожидания истекло.";
                _logger.Warning($"[ОШИБКА] {scope}: {reason}", TestErrorCode.Loop);
                context.Failure = new ExecutionFailure("Цикл", reason, previousSlave) { Code = TestErrorCode.Loop };
                context.AddReportEntry(scope, false, reason, TestErrorCode.Loop);
                if (!_stopOnError) failureState.Restore(context);
                return _stopOnError ? StepResult.False : StepResult.Next;
            }
            finally
            {
                context.CurrentSlaveId = previousSlave;
                if (hadIndex) context.Variables[_indexVariable] = previousIndex!;
                else context.Variables.Remove(_indexVariable);
            }
        }

        private async Task<ExecutionStatus> ExecuteIterationAsync(TestExecutor executor, TestContext context,
            CancellationToken token, string name, bool tolerateException)
        {
            var reportStart = context.ReportEntries.Count;
            var failureState = ExecutionFailureState.Capture(context);
            ExecutionStatus result;
            try { result = await executor.ExecuteAsync(_bodyGraph.StartNode, context, token); }
            catch (Exception error) when (tolerateException && !token.IsCancellationRequested && !ExecutionCleanupException.Contains(error))
            {
                var code = context.Failure?.Code ?? TestErrorCodes.Resolve(error, TestErrorCode.Loop);
                _logger.Warning($"[ОШИБКА] {name}: {error.Message}.", code);
                context.AddReportEntry(name, false, error.Message, code);
                result = ExecutionStatus.Failed;
            }
            token.ThrowIfCancellationRequested();
            if (result == ExecutionStatus.Completed && failureState.HasNewFailure(context))
                result = ExecutionStatus.Failed;
            if (result != ExecutionStatus.Completed && !context.ReportEntries.Skip(reportStart).Any(entry => !entry.IsSuccess))
                context.AddReportEntry(name, false, context.Failure?.Summary ?? "Проверка не пройдена.", context.Failure?.Code ?? TestErrorCode.Loop);
            return result;
        }
    }
}
