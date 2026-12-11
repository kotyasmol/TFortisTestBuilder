using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using TestBuilder.Domain.Execution;
using TestBuilder.Domain.Steps;

namespace TestBuilder.Serialization
{
    public class GraphDto
    {
        [JsonExtensionData] public Dictionary<string, JsonElement>? ExtensionData { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; } = "Новый профиль";

        [JsonPropertyName("updatedAt")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public System.DateTimeOffset? UpdatedAt { get; set; }

        [JsonPropertyName("deviceModelId")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? DeviceModelId { get; set; }

        [JsonPropertyName("deviceModel")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? DeviceModel { get; set; }

        [JsonPropertyName("catalogModel")]
        [JsonConverter(typeof(TestBuilder.Services.ProfileCatalogModelConverter))]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public TestBuilder.Services.EquipmentModel? CatalogModel { get; set; }

        [JsonPropertyName("useCatalogSerials")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool UseCatalogSerials { get; set; }

        [JsonPropertyName("labelVariant")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int LabelVariant { get; set; }

        [JsonPropertyName("configurationName")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ConfigurationName { get; set; }

        [JsonPropertyName("profilePurpose")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ProfilePurpose { get; set; }

        [JsonPropertyName("hardware")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public TestBuilder.Domain.Modbus.HardwareConfiguration? Hardware { get; set; }
        [JsonPropertyName("board")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public TestBuilder.Models.BoardDesign? Board { get; set; }
        [JsonPropertyName("productKind")] public string ProductKind { get; set; } = "Switch";

        [JsonPropertyName("quickActions")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<ProfileActionDto>? QuickActions { get; set; }

        [JsonPropertyName("registerIndicators")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<TestBuilder.Models.RegisterIndicatorDefinition>? RegisterIndicators { get; set; }

        [JsonPropertyName("pingMonitor")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public TestBuilder.Models.PingMonitorSettings? PingMonitor { get; set; }

        [JsonPropertyName("reportTemplate")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ReportTemplate? ReportTemplate { get; set; }

        [JsonRequired, JsonPropertyName("nodes")]
        public List<NodeDto> Nodes { get; set; } = new();

        [JsonPropertyName("connections")]
        public List<ConnectionDto> Connections { get; set; } = new();
    }

    public sealed class ProfileActionDto
    {
        [JsonExtensionData] public Dictionary<string, JsonElement>? ExtensionData { get; set; }

        [JsonPropertyName("labels")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public TestBuilder.Models.ProfileActionLabels? Labels { get; set; }
        [JsonPropertyName("stateBinding")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public TestBuilder.Models.ProfileActionStateBinding? StateBinding { get; set; }
        [JsonPropertyName("id")] public string Id { get; set; } = "";
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("color")] public string Color { get; set; } = "#2563EB";
        [JsonPropertyName("display")] public string Display { get; set; } = "Button";
        [JsonPropertyName("graph")] public GraphDto Graph { get; set; } = new();
        [JsonPropertyName("offGraph")] public GraphDto OffGraph { get; set; } = new();
    }

    public class NodeDto : IJsonOnDeserialized
    {
        internal const string RetiredReviewField = "modelReview";
        [JsonExtensionData] public Dictionary<string, JsonElement>? ExtensionData { get; set; }
        internal NodeDto Copy() => (NodeDto)MemberwiseClone();

        void IJsonOnDeserialized.OnDeserialized()
        {
            if (ExtensionData == null) return;
            foreach (var key in ExtensionData.Keys.ToArray())
                if (string.Equals(key, RetiredReviewField, StringComparison.OrdinalIgnoreCase))
                    ExtensionData.Remove(key);
        }

        [JsonPropertyName("id")]
        public string Id { get; set; } = "";

        [JsonPropertyName("type")]
        public string Type { get; set; } = "";

        [JsonPropertyName("NodeType")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? NodeType { get; set; }

        [JsonPropertyName("x")]
        public double X { get; set; }

        [JsonPropertyName("y")]
        public double Y { get; set; }

        [JsonPropertyName("color")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Color { get; set; }

        [JsonPropertyName("useCustomColor"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? UseCustomColor { get; set; }

        [JsonPropertyName("excludedReportEntries"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string[]? ExcludedReportEntries { get; set; }

        [JsonPropertyName("loopFields"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string[]? LoopFields { get; set; }

        [JsonPropertyName("customName")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? CustomName { get; set; }

        [JsonPropertyName("operatorName")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? OperatorName { get; set; }

        [JsonPropertyName("repeatOnSameSlave")] public bool? RepeatOnSameSlave { get; set; }
        [JsonPropertyName("repeatCount")] public int? RepeatCount { get; set; }
        [JsonPropertyName("indexVariable")] public string? IndexVariable { get; set; }
        [JsonPropertyName("untilSuccess")] public bool? UntilSuccess { get; set; }
        [JsonPropertyName("retryTimeoutSeconds")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? RetryTimeoutSeconds { get; set; }
        [JsonPropertyName("repeatDelayMs")] public int? RepeatDelayMs { get; set; }

        [JsonPropertyName("registerArea")] public TestBuilder.Domain.Modbus.ModbusArea? RegisterArea { get; set; }

        [JsonPropertyName("runOnlyOnFirstRun")] public bool RunOnlyOnFirstRun { get; set; }

        [JsonPropertyName("boardElements")] public string? BoardElements { get; set; }

        [JsonPropertyName("serialConsole")] public SerialConsoleOptions? SerialConsole { get; set; }
        [JsonPropertyName("runProgram")] public RunProgramOptions? RunProgram { get; set; }
        [JsonPropertyName("parseResponse")] public ParseResponseOptions? ParseResponse { get; set; }
        [JsonPropertyName("checkLedColor")] public CheckLedColorOptions? CheckLedColor { get; set; }

        // --- Delay ---
        [JsonPropertyName("milliseconds")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? Milliseconds { get; set; }

        // --- Label ---
        [JsonPropertyName("text")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Text { get; set; }

        [JsonPropertyName("labelWidth")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? LabelWidth { get; set; }

        [JsonPropertyName("labelHeight")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? LabelHeight { get; set; }

        // --- Subtest ---
        [JsonPropertyName("name")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Name { get; set; }

        [JsonPropertyName("description")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Description { get; set; }

        [JsonPropertyName("isEnabled")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? IsEnabled { get; set; }

        // --- Write Register / Check Register Range ---
        [JsonPropertyName("slaveId")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public byte? SlaveId { get; set; }

        [JsonPropertyName("useCurrentSlaveId")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? UseCurrentSlaveId { get; set; }

        [JsonPropertyName("liveRead")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? LiveRead { get; set; }

        [JsonPropertyName("readAttempts")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? ReadAttempts { get; set; }

        [JsonPropertyName("reportName")]
        public string? ReportName { get; set; }

        [JsonPropertyName("resultVariableName")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ResultVariableName { get; set; }

        [JsonPropertyName("readIntervalMs")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? ReadIntervalMs { get; set; }

        [JsonPropertyName("address")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ushort? Address { get; set; }

        // --- Write Register ---
        [JsonPropertyName("value")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ushort? Value { get; set; }

        [JsonPropertyName("verifyWrite")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? VerifyWrite { get; set; }

        [JsonPropertyName("verifyDelayMs")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? VerifyDelayMs { get; set; }

        [JsonPropertyName("verifyRetryCount")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? VerifyRetryCount { get; set; }

        // --- Check Register Range ---
        [JsonPropertyName("min")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? Min { get; set; }

        [JsonPropertyName("max")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? Max { get; set; }

        // --- Register / variable comparisons ---
        [JsonPropertyName("expectedValue")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public object? ExpectedValue { get; set; }

        // --- Wait Until ---
        [JsonPropertyName("durationMs")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? DurationMs { get; set; }

        // --- Selftest / HTTP-backed steps ---
        [JsonPropertyName("url")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Url { get; set; }

        // --- Legacy PSW web firmware update ---
        [JsonPropertyName("firmwarePath")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? FirmwarePath { get; set; }

        [JsonPropertyName("targetVersion")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? TargetVersion { get; set; }

        [JsonPropertyName("versionVariable")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? VersionVariable { get; set; }

        [JsonPropertyName("forceUpdate")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? ForceUpdate { get; set; }

        [JsonPropertyName("timeoutMs")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? TimeoutMs { get; set; }

        [JsonPropertyName("pollIntervalMs")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? PollIntervalMs { get; set; }

        [JsonPropertyName("selfTestUseLegacyTimeout")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? SelfTestUseLegacyTimeout { get; set; }

        [JsonPropertyName("selfTestBrowserSettleDelayMs")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? SelfTestBrowserSettleDelayMs { get; set; }

        [JsonPropertyName("readField")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ReadField { get; set; }

        [JsonPropertyName("outputVariableName")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? OutputVariableName { get; set; }

        [JsonPropertyName("validationRules")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ValidationRules { get; set; }

        [JsonPropertyName("psw2G6FHardwareChecks")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? Psw2G6FHardwareChecks { get; set; }

        [JsonPropertyName("baseUrl")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? BaseUrl { get; set; }

        [JsonPropertyName("responseType")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ResponseType { get; set; }

        [JsonPropertyName("retryCount")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? RetryCount { get; set; }

        [JsonPropertyName("retryDelayMs")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? RetryDelayMs { get; set; }

        [JsonPropertyName("failOnError")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? FailOnError { get; set; }

        [JsonPropertyName("outputPrefix")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? OutputPrefix { get; set; }

        // --- Check Variable Equality / Range ---
        [JsonPropertyName("variableName")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? VariableName { get; set; }

        [JsonPropertyName("comparisonType")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ComparisonType { get; set; }

        [JsonPropertyName("failMessage")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? FailMessage { get; set; }

        [JsonPropertyName("inclusive")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? Inclusive { get; set; }

        // --- Compare Variables ---
        [JsonPropertyName("leftVariableName")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? LeftVariableName { get; set; }

        [JsonPropertyName("rightVariableName")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? RightVariableName { get; set; }

        // --- Build MAC ---
        [JsonPropertyName("serialOffset")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? SerialOffset { get; set; }

        [JsonPropertyName("macPrefix")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? MacPrefix { get; set; }

        [JsonPropertyName("serialShortVariableName")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? SerialShortVariableName { get; set; }

        // --- Wait Variable Until ---
        [JsonPropertyName("pollAction")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? PollAction { get; set; }

        [JsonPropertyName("requestTimeoutMs")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? RequestTimeoutMs { get; set; }

        [JsonPropertyName("intervalMs")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? IntervalMs { get; set; }

        [JsonPropertyName("failOnTimeout")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? FailOnTimeout { get; set; }

        // --- Clear ARP Cache ---
        [JsonPropertyName("runArpdBat")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? RunArpdBat { get; set; }

        [JsonPropertyName("arpdBatPath")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ArpdBatPath { get; set; }

        [JsonPropertyName("command")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Command { get; set; }

        [JsonPropertyName("arguments")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Arguments { get; set; }

        // --- Server / API ---
        [JsonPropertyName("serverBaseUrl")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ServerBaseUrl { get; set; }

        [JsonPropertyName("deviceType")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public object? DeviceType { get; set; }

        [JsonPropertyName("cpuIdVariableName")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? CpuIdVariableName { get; set; }

        [JsonPropertyName("useFixedSerialNumber")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? UseFixedSerialNumber { get; set; }

        [JsonPropertyName("fixedSerialNumber")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? FixedSerialNumber { get; set; }

        [JsonPropertyName("expectedSerialPrefix")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ExpectedSerialPrefix { get; set; }

        // --- Set Pro MAC / Build MAC / Print Label ---
        [JsonPropertyName("macVariableName")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? MacVariableName { get; set; }

        [JsonPropertyName("batchPath")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? BatchPath { get; set; }

        [JsonPropertyName("boardVersion")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? BoardVersion { get; set; }

        [JsonPropertyName("destinationIp")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? DestinationIp { get; set; }

        [JsonPropertyName("localIp")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? LocalIp { get; set; }

        [JsonPropertyName("localPort")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? LocalPort { get; set; }

        // --- Data Test ---
        [JsonPropertyName("allowGigabit")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? AllowGigabit { get; set; }
        [JsonPropertyName("mode")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Mode { get; set; }

        [JsonPropertyName("expectedPackets")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? ExpectedPackets { get; set; }

        [JsonPropertyName("packetSizeBytes")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? PacketSizeBytes { get; set; }

        [JsonPropertyName("udpPort")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? UdpPort { get; set; }

        [JsonPropertyName("maxPortTestTimeMs")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? MaxPortTestTimeMs { get; set; }

        [JsonPropertyName("targetBandwidthMbps")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? TargetBandwidthMbps { get; set; }

        [JsonPropertyName("warmupMs")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? WarmupMs { get; set; }

        [JsonPropertyName("interPairDelayMs")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? InterPairDelayMs { get; set; }

        [JsonPropertyName("allowedLossPercent")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? AllowedLossPercent { get; set; }

        [JsonPropertyName("allowedTxDeficitPercent")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? AllowedTxDeficitPercent { get; set; }

        [JsonPropertyName("bidirectional")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? Bidirectional { get; set; }

        [JsonPropertyName("portsText")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? PortsText { get; set; }
        public string? DisabledPortsText { get; set; }

        [JsonPropertyName("ports")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<DataTestPortDto>? Ports { get; set; }

        // --- Print Label ---
        [JsonPropertyName("useLastTestLabel")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? UseLastTestLabel { get; set; }

        [JsonPropertyName("printerName")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? PrinterName { get; set; }

        [JsonPropertyName("useDefaultPrinter")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? UseDefaultPrinter { get; set; }

        [JsonPropertyName("serialVariableName")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? SerialVariableName { get; set; }

        [JsonPropertyName("useManualSerialNumber")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? UseManualSerialNumber { get; set; }

        [JsonPropertyName("manualSerialNumber")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ManualSerialNumber { get; set; }

        [JsonPropertyName("manualMacAddress")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ManualMacAddress { get; set; }

        [JsonPropertyName("copies")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? Copies { get; set; }

        [JsonPropertyName("useQtProZplFormat")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? UseQtProZplFormat { get; set; }

        [JsonPropertyName("labelModel")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        [JsonConverter(typeof(JsonStringEnumConverter<DeviceLabelModel>))]
        public DeviceLabelModel? LabelModel { get; set; }
        [JsonPropertyName("labelTemplate")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public TestBuilder.Services.LabelTemplateDefinition? LabelTemplate { get; set; }
        [JsonPropertyName("labelTypeId")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? LabelTypeId { get; set; }

        [JsonPropertyName("failOnPrinterError")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? FailOnPrinterError { get; set; }

        // --- Send Report ---
        [JsonPropertyName("reportVariableName")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ReportVariableName { get; set; }

        [JsonPropertyName("endpoint")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Endpoint { get; set; }

        [JsonPropertyName("saveLocalCopy")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? SaveLocalCopy { get; set; }

        [JsonPropertyName("localReportsDirectory")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? LocalReportsDirectory { get; set; }

        // --- Build Report ---
        [JsonPropertyName("includeAllVariables")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? IncludeAllVariables { get; set; }

        [JsonPropertyName("testType")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? TestType { get; set; }

        // --- For Slaves ---
        [JsonPropertyName("singleDevice")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? SingleDevice { get; set; }

        [JsonPropertyName("selectedSlaveIds")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<byte>? SelectedSlaveIds { get; set; }

        [JsonPropertyName("fromSlaveId")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public byte? FromSlaveId { get; set; }

        [JsonPropertyName("toSlaveId")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public byte? ToSlaveId { get; set; }

        [JsonPropertyName("step")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public byte? Step { get; set; }

        [JsonPropertyName("stopOnError")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? StopOnError { get; set; }

        [JsonPropertyName("runOnFailure")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? RunOnFailure { get; set; }

        [JsonPropertyName("failureOrder")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? FailureOrder { get; set; }

        [JsonPropertyName("body")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public GraphDto? Body { get; set; }

        [JsonPropertyName("bodyGraph")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public GraphDto? BodyGraph { get; set; }
    }

    public class DataTestPortDto
    {
        [JsonExtensionData] public Dictionary<string, JsonElement>? ExtensionData { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        [JsonPropertyName("inIp")]
        public string InIp { get; set; } = "";

        [JsonPropertyName("outIp")]
        public string OutIp { get; set; } = "";

        [JsonPropertyName("bandwidthMbps")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? BandwidthMbps { get; set; }
    }

    public class ConnectionDto
    {
        [JsonExtensionData] public Dictionary<string, JsonElement>? ExtensionData { get; set; }

        [JsonPropertyName("sourceNodeId")]
        public string SourceNodeId { get; set; } = "";

        [JsonPropertyName("sourceConnector")]
        public string SourceConnector { get; set; } = "";

        [JsonPropertyName("targetNodeId")]
        public string TargetNodeId { get; set; } = "";

        [JsonPropertyName("targetConnector")]
        public string TargetConnector { get; set; } = "";

        [JsonPropertyName("recoversFailureOf")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? RecoversFailureOf { get; set; }
    }
}
