using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using TestBuilder.Domain.Execution;
using TestBuilder.Domain.Steps;
using TestBuilder.Services.Http;
using TestBuilder.Services.Logging;
using TestBuilder.ViewModels.NodifyVM;

namespace TestBuilder.ViewModels.StepVM
{
    public partial class WaitVariableUntilNodeViewModel : NodeViewModel
    {
        [ObservableProperty, NotifyPropertyChangedFor(nameof(MigrationSettingsMessage), nameof(HasMissingMigrationSettings))]
        private string variableName = "Dut.ups_rez";
        [ObservableProperty, NotifyPropertyChangedFor(nameof(MigrationSettingsMessage), nameof(HasMissingMigrationSettings))]
        private string expectedValue = "1";
        [ObservableProperty] private VariableComparisonType comparisonType = VariableComparisonType.Number;
        [ObservableProperty, NotifyPropertyChangedFor(nameof(MigrationSettingsMessage), nameof(HasMissingMigrationSettings), nameof(RequestUrl))]
        private string pollAction = "HttpGet";
        [ObservableProperty, NotifyPropertyChangedFor(nameof(MigrationSettingsMessage), nameof(HasMissingMigrationSettings), nameof(RequestUrl))]
        private string baseUrl = "http://192.168.0.1";
        [ObservableProperty, NotifyPropertyChangedFor(nameof(MigrationSettingsMessage), nameof(HasMissingMigrationSettings), nameof(RequestUrl))]
        private string endpoint = "/api/getUpsStatus";
        [ObservableProperty] private HttpResponseValueType responseType = HttpResponseValueType.Integer;
        [ObservableProperty] private int requestTimeoutMs = 5000;
        [ObservableProperty] private int timeoutMs = 160000;
        [ObservableProperty] private int intervalMs = 5000;
        [ObservableProperty] private bool failOnTimeout = true;
        [ObservableProperty] private string reportName = "";
        [ObservableProperty] private string resultVariableName = "";

        public IReadOnlyList<string> PollActions { get; } =
            Array.AsReadOnly(new[] { "HttpReachable", "SelftestSnapshot", "HttpGet", "None" });

        public IReadOnlyList<HttpResponseValueType> ResponseTypes { get; } =
            Array.AsReadOnly(Enum.GetValues<HttpResponseValueType>());

        public string RequestUrl => string.Equals(PollAction, "None", StringComparison.OrdinalIgnoreCase)
            ? "" : ReadHttpVariableStep.BuildUrl(BaseUrl, Endpoint);

        public ConnectorViewModel In { get; }
        public ConnectorViewModel TrueOut { get; }
        public ConnectorViewModel FalseOut { get; }

        public WaitVariableUntilNodeViewModel()
        {
            Title = "Wait Variable Until";

            In = new ConnectorViewModel { Title = "In", Parent = this };
            TrueOut = new ConnectorViewModel { Title = "True", Parent = this };
            FalseOut = new ConnectorViewModel { Title = "False", Parent = this };

            Input.Add(In);
            Output.Add(TrueOut);
            Output.Add(FalseOut);
        }

        public ITestStep CreateStep(IHttpRequestService httpRequestService, ILogger logger) =>
            new WaitVariableUntilStep(
                httpRequestService,
                logger,
                VariableName,
                ExpectedValue,
                ComparisonType,
                PollAction,
                BaseUrl,
                Endpoint,
                ResponseType,
                RequestTimeoutMs,
                TimeoutMs,
                IntervalMs,
                FailOnTimeout,
                reportName: ReportName,
                resultVariableName: ResultVariableName);

        public override NodeViewModel Clone() => new WaitVariableUntilNodeViewModel
        {
            VariableName = VariableName,
            ExpectedValue = ExpectedValue,
            ComparisonType = ComparisonType,
            PollAction = PollAction,
            BaseUrl = BaseUrl,
            Endpoint = Endpoint,
            ResponseType = ResponseType,
            RequestTimeoutMs = RequestTimeoutMs,
            TimeoutMs = TimeoutMs,
            IntervalMs = IntervalMs,
            FailOnTimeout = FailOnTimeout,
            ReportName = ReportName,
            ResultVariableName = ResultVariableName
        };
    }
}
