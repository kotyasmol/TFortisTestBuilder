using System;
using System.Collections.Generic;
using System.Globalization;
using TestBuilder.Domain.Modbus;
using TestBuilder.Domain.Steps;
using TestBuilder.Serialization;
using TestBuilder.ViewModels.NodifyVM;
using TestBuilder.ViewModels.StepVM;

namespace TestBuilder.Services.Graph;

internal sealed record NodeMigration(string Changes, string? ReplacementName = null,
    Func<NodeDto, NodeViewModel>? CreateReplacement = null);

internal static class NodeMigrations
{
    private sealed record HttpDefaults(string Endpoint, string OutputVariable, HttpResponseValueType ResponseType);

    private static readonly HttpDefaults UpsStatus = new("/api/getUpsStatus", "Dut.ups_rez", HttpResponseValueType.Integer);
    private static readonly HttpDefaults UpsVoltage = new("/api/getUpsVoltage", "Dut.akb_voltage", HttpResponseValueType.Number);
    private static readonly HttpDefaults IrpStatus = new("/api/isUps", "Dut.ups_det", HttpResponseValueType.Integer);

    public static NodeMigration? Find(string type, NodeDto source) => type switch
    {
        "Check Register Equality" or "Проверка равенства" => RegisterEquality(source),
        "Poll Register" or "Опрос регистра" => new(
            "Опрос регистра принимал большинство успешных чтений. В новом графе задайте число чтений, паузы и правило успеха через «Проверка диапазона» и «Задержка»."),
        "Check IO-2 Sensors and Relay" or "CHECK_IO2_SENSORS_AND_RELAY" or "Проверка Sensor1, Sensor2 и реле" => new(
            "Общую проверку IO-2 заменили отдельные записи и проверки. Воссоздайте последовательность по методике платы с нодами «Запись регистра» и «Ожидание переменной»."),
        "Get UPS Status" or "GET_UPS_STATUS" or "Получить UPS статус" => ReadHttp(UpsStatus),
        "Get UPS Voltage" or "GET_UPS_VOLTAGE" or "Получить UPS напряжение" => ReadHttp(UpsVoltage),
        "Get IRP Status" or "GET_IRP_STATUS" or "Получить IRP статус" => ReadHttp(IrpStatus),
        "Wait Variable Until" or "Wait Variable Until (capture v1)" or "Wait Variable Until (report v1)" or
            "WAIT_VARIABLE_UNTIL" or "Ожидание переменной" => WaitHttp(source),
        _ => null
    };

    public static NodeMigration Unknown { get; } = new(
        "Эта сборка не распознаёт тип или версию ноды. История изменений для этого типа недоступна. Откройте исходные параметры, чтобы перенести их вручную, или используйте сборку, которая поддерживает эту ноду.");

    public static NodeMigration IncompatiblePayload { get; } = new(
        "Формат одного или нескольких параметров отличается от формата этой сборки. Откройте исходные параметры для ручного переноса. Правило автоматической замены для такого формата недоступно.");

    private static NodeMigration RegisterEquality(NodeDto source)
    {
        const string changes = "Проверка равенства заменена проверкой диапазона с одинаковыми минимумом и максимумом.";
        if (source.Address is null || source.SlaveId is null && source.UseCurrentSlaveId != true ||
            !int.TryParse(GraphSerializer.GetExpectedValueAsString(source.ExpectedValue, ""),
                NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            return new(changes + " Заполните в новой ноде адрес устройства, адрес регистра и ожидаемое значение по методике.");

        return new(changes, "Проверка диапазона", n => new CheckRegisterRangeNodeViewModel
        {
            SlaveId = n.SlaveId ?? 0,
            Address = n.Address!.Value,
            RegisterArea = n.RegisterArea ?? ModbusArea.Holding,
            UseCurrentSlaveId = n.UseCurrentSlaveId ?? false,
            LiveRead = n.LiveRead ?? false,
            Min = value,
            Max = value,
            ReportName = n.ReportName ?? "",
            ResultVariableName = n.ResultVariableName ?? ""
        });
    }

    private static NodeMigration ReadHttp(HttpDefaults defaults) => new(
        $"Запрос переносится в ноду HTTP GET. Если путь отсутствует, подставится {defaults.Endpoint}. Переменная результата по умолчанию — {defaults.OutputVariable}.",
        "Чтение переменной по HTTP", n => new ReadHttpVariableNodeViewModel
        {
            BaseUrl = DeviceAddress(n),
            Endpoint = ValueOrDefault(n.Endpoint, defaults.Endpoint),
            OutputVariableName = ValueOrDefault(n.OutputVariableName, defaults.OutputVariable),
            TimeoutMs = n.TimeoutMs ?? 5000,
            ResponseType = ResponseType(n.ResponseType, defaults.ResponseType),
            FailOnError = n.FailOnError ?? true,
            RequiresMigrationSettings = true
        });

    private static NodeMigration? WaitHttp(NodeDto source)
    {
        var defaults = source.PollAction?.Trim().ToLowerInvariant() switch
        {
            "getupsstatus" => UpsStatus,
            "getupsvoltage" => UpsVoltage,
            "getirpstatus" => IrpStatus,
            _ => null
        };
        if (defaults == null) return null;

        return new($"Режим {source.PollAction?.Trim()} заменён на HTTP GET. Условие, переменные и время ожидания переносятся из старой ноды. Если путь отсутствует, подставится {defaults.Endpoint}.",
            "Ожидание значения переменной", n => new WaitVariableUntilNodeViewModel
            {
                PollAction = "HttpGet",
                BaseUrl = DeviceAddress(n),
                Endpoint = ValueOrDefault(n.Endpoint, defaults.Endpoint),
                VariableName = ValueOrDefault(n.VariableName, "Dut.ups_rez"),
                ExpectedValue = GraphSerializer.GetExpectedValueAsString(n.ExpectedValue, "1"),
                ComparisonType = GraphSerializer.ParseComparisonType(n.ComparisonType),
                RequestTimeoutMs = n.RequestTimeoutMs ?? 5000,
                TimeoutMs = n.TimeoutMs ?? 160000,
                IntervalMs = n.IntervalMs ?? 5000,
                ResponseType = ResponseType(n.ResponseType, defaults.ResponseType),
                FailOnTimeout = n.FailOnTimeout ?? true,
                ReportName = n.ReportName ?? "",
                ResultVariableName = n.ResultVariableName ?? "",
                RequiresMigrationSettings = true
            });
    }

    private static string ValueOrDefault(string? saved, string fallback) =>
        string.IsNullOrWhiteSpace(saved) ? fallback : saved;

    private static string DeviceAddress(NodeDto node)
    {
        if (!string.IsNullOrWhiteSpace(node.BaseUrl)) return node.BaseUrl;
        if (Uri.TryCreate(node.Endpoint?.Trim(), UriKind.Absolute, out var address) && address.Scheme is "http" or "https")
            return "";
        return "http://192.168.0.1";
    }

    private static HttpResponseValueType ResponseType(string? value, HttpResponseValueType fallback) =>
        Enum.TryParse<HttpResponseValueType>(value, true, out var type) && Enum.IsDefined(type) ? type : fallback;

    public static string MissingSettings(NodeViewModel node)
    {
        if (!node.RequiresMigrationSettings) return "";
        var missing = new List<string>();
        switch (node)
        {
            case ReadHttpVariableNodeViewModel read:
                AddHttpFields(missing, read.BaseUrl, read.Endpoint);
                if (string.IsNullOrWhiteSpace(read.OutputVariableName)) missing.Add("переменная результата");
                break;
            case WaitVariableUntilNodeViewModel wait:
                if (wait.PollAction == "HttpGet") AddHttpFields(missing, wait.BaseUrl, wait.Endpoint);
                if (string.IsNullOrWhiteSpace(wait.VariableName)) missing.Add("переменная");
                if (string.IsNullOrWhiteSpace(wait.ExpectedValue)) missing.Add("ожидаемое значение");
                break;
        }
        return missing.Count == 0 ? "" : $"Заполните после миграции: {string.Join(", ", missing)}.";
    }

    private static void AddHttpFields(List<string> missing, string baseUrl, string endpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint)) missing.Add("путь на устройстве");
        if (string.IsNullOrWhiteSpace(baseUrl) &&
            !(Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"))
            missing.Add("адрес устройства");
    }
}
