using System;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;

namespace TestBuilder.Services
{
    /// <summary>
    /// Элемент списка профилей в левой панели.
    /// Содержит путь к файлу и красивое имя из поля "name" внутри JSON.
    /// </summary>
    public class GraphProfile : ObservableObject
    {
        public string FilePath { get; }
        internal ProfileCatalogImport? PendingImport { get; set; }
        internal string? ImportSourceName { get; set; }
        public bool IsImportDraft => PendingImport != null;
        public string ImportDraftCaption => $"Черновик · {ImportSourceName}";
        public string SourceTooltip => ImportSourceName ?? FilePath;
        internal bool IsInFolder(string folder) => Path.GetRelativePath(folder, FilePath) == Path.GetFileName(FilePath);
        public string Name { get; }
        public string ProductKind { get; }
        public string? DeviceModel { get; }
        public string? DeviceModelId { get; }
        public string ConfigurationName { get; }
        public bool IsDiagnostic { get; }
        public bool ShowDiagnosticCaption => IsDiagnostic;
        public string LatestCaption => "Новый";
        private bool _isMarkedCurrent;
        public bool IsMarkedCurrent
        {
            get => _isMarkedCurrent;
            internal set => SetProperty(ref _isMarkedCurrent, value);
        }
        internal bool HasReadableMetadata { get; init; } = true;
        private bool _isLatest;
        public bool IsLatest
        {
            get => _isLatest;
            internal set
            {
                if (SetProperty(ref _isLatest, value)) OnPropertyChanged(nameof(ShowDiagnosticCaption));
            }
        }
        private DateTimeOffset? _updatedAt;
        public DateTimeOffset? UpdatedAt => _updatedAt;
        public bool HasUpdatedAt => UpdatedAt.HasValue;
        public string UpdatedAtText => UpdatedAt?.ToLocalTime().ToString("dd.MM.yyyy · HH:mm", CultureInfo.InvariantCulture) ?? "";
        public string UpdatedAtTooltip => HasUpdatedAt ? "Последнее изменение: " + UpdatedAtText : "";

        internal void RefreshUpdatedAt(DateTimeOffset? value)
        {
            if (SetProperty(ref _updatedAt, value, nameof(UpdatedAt)))
            {
                OnPropertyChanged(nameof(HasUpdatedAt));
                OnPropertyChanged(nameof(UpdatedAtText));
                OnPropertyChanged(nameof(UpdatedAtTooltip));
            }
        }
        public string ModelGroup => DeviceModel ?? (DeviceModelId == null ? "Без модели" : "Модель " + DeviceModelId);
        public string ModelGroupKey => DeviceModelId != null ? "id:" + DeviceModelId.ToUpperInvariant() : "name:" + EquipmentCatalog.Normalize(ModelGroup);
        public string StationName => DisplayName;
        public string DisplayName => ComposeName(DeviceModel, ConfigurationName);

        internal EquipmentModel? ResolveModel(EquipmentCatalog catalog, string? sourceName = null) =>
            catalog.Resolve(DeviceModelId, DeviceModel, Name + " " + Path.GetFileNameWithoutExtension(sourceName ?? FilePath));

        public static string ComposeName(string? model, string? description)
        {
            var device = Clean(model);
            var title = Clean(description) ?? "";
            if (device == null) return title.Length == 0 ? "Новый профиль" : title;
            if (title.Equals(device, StringComparison.OrdinalIgnoreCase)) return device;
            foreach (var separator in new[] { " · ", " — ", " - " })
                if (title.StartsWith(device + separator, StringComparison.OrdinalIgnoreCase))
                { title = title[(device.Length + separator.Length)..].Trim(); break; }
            return title.Length == 0 ? device : device + " · " + title;
        }

        public GraphProfile(string filePath, string name, string? deviceModel = null, string? configurationName = null, string? deviceModelId = null, string productKind = "Switch", DateTimeOffset? updatedAt = null, bool isDiagnostic = false)
        {
            IsDiagnostic = isDiagnostic;
            FilePath = filePath;
            _updatedAt = updatedAt;
            ProductKind = productKind;
            DeviceModelId = deviceModelId;
            Name = name;
            // Existing profiles remain grouped even before their metadata is saved.
            DeviceModel = Clean(deviceModel) ?? name switch
            {
                "PSW_2G6F_plus_full_algorithm" => "PSW-2G6F+",
                "PSW_UPS_Box_8x2Pro_full_algorithm_polling" or
                "Ручная печать 4 этикеток PSW+UPS-Box 8x2Pro" => "PSW+UPS-Box 8x2Pro",
                _ => null
            };
            ConfigurationName = Clean(configurationName) ?? name switch
            {
                "PSW_2G6F_plus_full_algorithm" or "PSW_UPS_Box_8x2Pro_full_algorithm_polling" => "Полная проверка",
                "Ручная печать 4 этикеток PSW+UPS-Box 8x2Pro" => "Ручная печать этикеток",
                "Демонстрация пульта · без оборудования" => "Демонстрация пульта",
                _ => Name.Replace('_', ' ')
            };
        }

        private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        // Отображается в ListBox напрямую
        public override string ToString() => DisplayName;
    }
}
