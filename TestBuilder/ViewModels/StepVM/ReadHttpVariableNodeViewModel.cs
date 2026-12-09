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
    public partial class ReadHttpVariableNodeViewModel : NodeViewModel
    {
        [ObservableProperty, NotifyPropertyChangedFor(nameof(MigrationSettingsMessage), nameof(HasMissingMigrationSettings), nameof(RequestUrl))]
        private string baseUrl = "http://192.168.0.1";
        [ObservableProperty, NotifyPropertyChangedFor(nameof(MigrationSettingsMessage), nameof(HasMissingMigrationSettings), nameof(RequestUrl))]
        private string endpoint = "/api/getUpsStatus";
        [ObservableProperty] private HttpResponseValueType responseType = HttpResponseValueType.Integer;
        [ObservableProperty] private int timeoutMs = 5000;
        [ObservableProperty, NotifyPropertyChangedFor(nameof(MigrationSettingsMessage), nameof(HasMissingMigrationSettings))]
        private string outputVariableName = "Dut.value";
        [ObservableProperty] private bool failOnError = true;

        public IReadOnlyList<HttpResponseValueType> ResponseTypes { get; } =
            Array.AsReadOnly(Enum.GetValues<HttpResponseValueType>());

        public string RequestUrl => ReadHttpVariableStep.BuildUrl(BaseUrl, Endpoint);

        public ConnectorViewModel In { get; }
        public ConnectorViewModel TrueOut { get; }
        public ConnectorViewModel FalseOut { get; }

        public ReadHttpVariableNodeViewModel()
        {
            Title = "Read HTTP Variable";
            In = new ConnectorViewModel { Title = "In", Parent = this };
            TrueOut = new ConnectorViewModel { Title = "True", Parent = this };
            FalseOut = new ConnectorViewModel { Title = "False", Parent = this };
            Input.Add(In);
            Output.Add(TrueOut);
            Output.Add(FalseOut);
        }

        public ITestStep CreateStep(IHttpRequestService httpRequestService, ILogger logger) =>
            new ReadHttpVariableStep(
                httpRequestService,
                logger,
                BaseUrl,
                Endpoint,
                ResponseType,
                TimeoutMs,
                OutputVariableName,
                FailOnError);

        public override NodeViewModel Clone() => new ReadHttpVariableNodeViewModel
        {
            BaseUrl = BaseUrl,
            Endpoint = Endpoint,
            ResponseType = ResponseType,
            TimeoutMs = TimeoutMs,
            OutputVariableName = OutputVariableName,
            FailOnError = FailOnError
        };
    }
}
