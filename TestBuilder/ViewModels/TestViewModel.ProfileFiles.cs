using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using TestBuilder.Domain.Execution;
using TestBuilder.Services;
using Avalonia.Platform.Storage;

namespace TestBuilder.ViewModels;

public partial class TestViewModel
{
    private string? _savedProfileSnapshot;
    private readonly List<GraphProfile> _importDrafts = new();
    private string? _savedProfileRevision;
    private bool _confirmingProfileDiscard;
    public bool CanReloadProfile => CanChooseProfile && !IsActionGraphEditor && !IsNetworkSetupBusy &&
        !IsLabelToolBusy && !SaveGraphCommand.IsRunning && _currentProfilePath != null;

    internal Func<Task<bool>> ConfirmReloadProfileAsync { get; set; } = () => ShowProfileConfirmationAsync(() => new());
    internal Func<Task<bool>> ConfirmDiscardProfileAsync { get; set; } = () => ShowProfileConfirmationAsync(() => new(
        "Закрыть профиль?", "Закрыть без сохранения",
        "В профиле есть несохранённые изменения. Закрыть его без сохранения?"));
    internal Func<Func<Views.ReloadProfileConfirmationView>, Task<bool>> ShowDeleteProfileDialogAsync { get; set; } = ShowProfileConfirmationAsync;
    internal Func<CatalogImportConflict, Task<CatalogImportChoice>> ResolveCatalogImportAsync { get; set; } = async conflict =>
    {
        if (Avalonia.Application.Current?.ApplicationLifetime is
            Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop && desktop.MainWindow is { } owner)
            return await new Views.ProfileCatalogImportView(conflict).ShowAsync<CatalogImportChoice>(owner);
        return CatalogImportChoice.Cancel;
    };

    internal Func<GraphProfile, string, Task<bool>> WriteProfileExportAsync { get; set; } = async (profile, json) =>
    {
        if (Avalonia.Application.Current?.ApplicationLifetime is not
            Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop || desktop.MainWindow is not { } owner) return false;
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Экспорт профиля с карточкой изделия", DefaultExtension = "json", ShowOverwritePrompt = true,
            SuggestedFileName = Path.GetFileName(ProfileFileStorage.DisplayPath(".", profile.DisplayName)),
            FileTypeChoices = new[] { new FilePickerFileType("JSON профиль с карточкой изделия") { Patterns = new[] { "*.json" } } }
        });
        if (file == null) return false;
        await using var stream = await file.OpenWriteAsync();
        if (stream.CanSeek) stream.SetLength(0);
        await using var writer = new StreamWriter(stream);
        await writer.WriteAsync(json);
        return true;
    };

    private static async Task<bool> ShowProfileConfirmationAsync(Func<Views.ReloadProfileConfirmationView> createDialog)
    {
        if (Avalonia.Application.Current?.ApplicationLifetime is
            Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop && desktop.MainWindow is { } owner)
            return await createDialog().ShowAsync<bool>(owner);
        return false;
    }

    private bool HasUnsavedProfileChanges()
    {
        if (_savedProfileSnapshot == null) return _history.Manager.CanUndo;
        return !MatchesCurrentProfile(_savedProfileSnapshot);
    }

    private bool MatchesCurrentProfile(string snapshot)
    {
        try { return snapshot == GraphSerializer.Serialize(this, CurrentProfileName); }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or System.Text.Json.JsonException)
        { return false; }
    }

    private async Task<bool> CanDiscardProfileChangesAsync(Func<Task<bool>> confirm)
    {
        if (_confirmingProfileDiscard) return false;
        if (!HasUnsavedProfileChanges() && CheckEditorInputs()) return true;
        _confirmingProfileDiscard = true;
        try { return await confirm(); }
        catch (InvalidOperationException error)
        {
            LogUiException("Подтверждение закрытия профиля", error);
            return false;
        }
        finally { _confirmingProfileDiscard = false; }
    }

    [RelayCommand(CanExecute = nameof(CanReloadProfile))]
    private async Task ReloadProfileAsync()
    {
        if (!CanReloadProfile) return;
        var path = _currentProfilePath!;
        try
        {
            if (!await CanDiscardProfileChangesAsync(ConfirmReloadProfileAsync)) return;
            if (!CanReloadProfile || _currentProfilePath != path) return;
            await SelectProfileAsync(GraphSerializer.ReadProfile(path), reload: true);
            RefreshProfiles();
            if (_currentProfilePath == path) SelectProfileByPath(path);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Не удалось обновить профиль: {ex.Message}";
            LogUiException("Обновление профиля", ex, TestErrorCode.ProfileLoad);
        }
    }

    private bool CanManageProfile(GraphProfile? profile) => profile is { IsImportDraft: false } && CanEditGraph && CanChooseProfile &&
        !IsActionGraphEditor && !IsTraining && !IsNetworkSetupBusy && !IsLabelToolBusy && !SaveGraphCommand.IsRunning;

    internal Func<GraphProfile, bool, string, Func<string, string?>, Task<string?>> PromptProfileNameAsync { get; set; } =
        async (profile, copy, suggested, validate) =>
        {
            if (Avalonia.Application.Current?.ApplicationLifetime is
                Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop && desktop.MainWindow is { } owner)
                return await new Views.ProfileNameView(profile, copy, suggested, validate).ShowAsync<string?>(owner);
            return null;
        };

    private bool IsCurrentProfile(GraphProfile profile) =>
        string.Equals(_currentProfilePath, profile.FilePath, StringComparison.OrdinalIgnoreCase);

    private bool IsOpenDeleteTarget(GraphProfile profile) => IsCurrentProfile(profile) ||
        string.Equals(_selectedProfile?.FilePath, profile.FilePath, StringComparison.OrdinalIgnoreCase);

    private bool CanDeleteProfile(GraphProfile? profile) => profile != null && CanManageProfile(profile) &&
        !_confirmingProfileDiscard && _profileCatalog.Contains(profile) &&
        (!IsConnected || !IsOpenDeleteTarget(profile)) &&
        Path.GetRelativePath(ProfilesFolder, profile.FilePath) == Path.GetFileName(profile.FilePath);

    [RelayCommand(CanExecute = nameof(CanDeleteProfile))]
    private async Task DeleteProfile(GraphProfile? profile)
    {
        if (profile == null || !CanDeleteProfile(profile)) return;
        var isOpen = IsOpenDeleteTarget(profile);
        var unsaved = isOpen && HasUnsavedProfileChanges();
        var markWarning = "";
        try
        {
            var revision = (IsCurrentProfile(profile) ? _savedProfileRevision : null) ??
                ProfileFileStorage.Read(profile.FilePath).Revision;
            var question = $"Удалить профиль «{profile.DisplayName}»? Файл будет перемещён в папку deleted.";
            if (unsaved) question += " Несохранённые изменения будут потеряны.";
            if (!await ShowDeleteProfileDialogAsync(() => new("Удалить профиль?", "Удалить", question)) ||
                !CanDeleteProfile(profile) || isOpen != IsOpenDeleteTarget(profile) ||
                (isOpen && !unsaved && HasUnsavedProfileChanges())) return;
            ProfileFileStorage.MoveToDeleted(profile.FilePath, revision);
            markWarning = await MoveCurrentProfileMarkAsync(profile.FilePath, null);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Не удалось удалить профиль: {ex.Message}";
            LogUiException("Удаление профиля", ex);
            return;
        }

        if (isOpen) ResetToEmptyProfile();
        RefreshProfiles();
        StatusMessage = $"Профиль «{profile.DisplayName}» перемещён в папку deleted." + markWarning;
    }

    private string? ValidateProfileDescription(GraphProfile source, string name, bool copy)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Введите название профиля.";
        if (name.Any(char.IsControl)) return "Название не должно содержать переносы строк и управляющие символы.";
        var display = GraphProfile.ComposeName(source.DeviceModel, name);
        return _profileCatalog.Any(p => (copy || !string.Equals(p.FilePath, source.FilePath, StringComparison.OrdinalIgnoreCase)) &&
            p.ProductKind == source.ProductKind && p.DisplayName.Equals(display, StringComparison.OrdinalIgnoreCase))
            ? "Профиль с таким названием уже есть." : null;
    }

    private string SuggestedCopyName(GraphProfile source)
    {
        var stem = DescriptionFromTitle(source.ConfigurationName, source.DeviceModel);
        stem = new string(stem.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        if (stem.Length == 0) stem = "Профиль";
        var name = stem + " — копия";
        for (var index = 2; ValidateProfileDescription(source, name, true) != null; index++) name = $"{stem} — копия ({index})";
        return name;
    }

    [RelayCommand(CanExecute = nameof(CanManageProfile))]
    private async Task ExportProfile(GraphProfile? profile)
    {
        if (profile == null || !CanManageProfile(profile)) return;
        if (IsCurrentProfile(profile) && !CheckEditorInputs()) return;
        try
        {
            var json = IsCurrentProfile(profile) && _profileLoadError.Length == 0
                ? GraphSerializer.Serialize(this, CurrentProfileName) : await File.ReadAllTextAsync(profile.FilePath);
            var exported = ProfilePortableExport.Create(json, EquipmentCatalog.Load(ProfilesFolder), profile);
            var header = System.Text.Json.Nodes.JsonNode.Parse(exported, new System.Text.Json.Nodes.JsonNodeOptions { PropertyNameCaseInsensitive = true })!;
            var info = new GraphProfile(profile.FilePath, header["name"]!.GetValue<string>(), header["deviceModel"]?.GetValue<string>(),
                header["configurationName"]?.GetValue<string>(), header["deviceModelId"]?.GetValue<string>(), header["productKind"]?.GetValue<string>() ?? "Switch");
            if (await WriteProfileExportAsync(info, exported))
                StatusMessage = "Профиль экспортирован с карточкой изделия и макетами этикеток. Внешние файлы передаются отдельно; список — «Ещё → Зависимости профиля».";
        }
        catch (Exception ex) { StatusMessage = $"Не удалось экспортировать профиль: {ex.Message}"; LogUiException("Экспорт профиля", ex); }
    }

    [RelayCommand(CanExecute = nameof(CanEditGraph))]
    private async Task ShowProfileDependencies()
    {
        if (Avalonia.Application.Current?.ApplicationLifetime is
            Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop && desktop.MainWindow is { } owner)
        {
            try
            {
                var text = ProfileDependencies.Describe(RootGraph, EquipmentCatalog.Load(ProfilesFolder));
                await new Views.ProfileDependenciesView(text).ShowAsync(owner);
            }
            catch (Exception ex) { StatusMessage = $"Не удалось прочитать зависимости: {ex.Message}"; LogUiException("Зависимости профиля", ex); }
        }
    }

    [RelayCommand(CanExecute = nameof(CanManageProfile))]
    private async Task CopyProfile(GraphProfile? profile)
    {
        if (!CanManageProfile(profile)) return;
        if (profile != null && IsCurrentProfile(profile) && !CheckEditorInputs()) return;
        try
        {
            var source = IsCurrentProfile(profile!) && _profileLoadError.Length == 0
                ? new GraphProfile(profile!.FilePath, CurrentProfileName, RootGraph.DeviceModel, ProfileDescription, RootGraph.DeviceModelId, RootGraph.ProductKind)
                : profile!;
            var description = await PromptProfileNameAsync(source, true, SuggestedCopyName(source), name => ValidateProfileDescription(source, name, true));
            if (description == null || !CanManageProfile(profile)) return;
            description = DescriptionFromTitle(description, source.DeviceModel);
            if (ValidateProfileDescription(source, description, true) is { } error) { StatusMessage = error; return; }
            var currentPath = _currentProfilePath;
            var copyCurrent = IsCurrentProfile(profile!) && _profileLoadError.Length == 0;
            var json = copyCurrent ? GraphSerializer.Serialize(this, CurrentProfileName) : await File.ReadAllTextAsync(profile!.FilePath);
            json = ProfileCatalogLink.Attach(json, EquipmentCatalog.Load(ProfilesFolder), source);
            var copyPath = ProfileFileStorage.NewCopyPath(Path.GetDirectoryName(profile!.FilePath)!, GraphProfile.ComposeName(source.DeviceModel, description));
            await ProfileFileStorage.WriteAsync(copyPath, ProfileFileStorage.WithName(json, source, description), createNew: true);
            RevealProfileFiles(copyPath);
            var copy = _profileCatalog.FirstOrDefault(p => p.FilePath == copyPath);
            // Keep another edited document and any connected stand untouched.
            var canOpen = !IsConnected && CanManageProfile(profile) && _currentProfilePath == currentPath &&
                (copyCurrent ? MatchesCurrentProfile(json) : !HasUnsavedProfileChanges() && CheckEditorInputs());
            if (copy != null && canOpen) await SelectProfileAsync(copy, discardChangesConfirmed: copyCurrent);
            StatusMessage = canOpen ? $"Создана копия профиля: {copy?.DisplayName ?? description}" :
                $"Создана копия профиля: {copy?.DisplayName ?? description}. Выберите её в списке для редактирования.";
        }
        catch (Exception ex) { StatusMessage = $"Не удалось скопировать профиль: {ex.Message}"; LogUiException("Копирование профиля", ex); }
    }

    [RelayCommand(CanExecute = nameof(CanManageProfile))]
    private async Task RenameProfile(GraphProfile? profile)
    {
        if (!CanManageProfile(profile)) return;
        try
        {
            var description = await PromptProfileNameAsync(profile!, false, DescriptionFromTitle(profile!.ConfigurationName, profile.DeviceModel), name => ValidateProfileDescription(profile, name, false));
            if (description == null || !CanManageProfile(profile)) return;
            description = DescriptionFromTitle(description, profile.DeviceModel);
            if (ValidateProfileDescription(profile, description, false) is { } error) { StatusMessage = error; return; }
            var target = ProfileFileStorage.DisplayPath(Path.GetDirectoryName(profile.FilePath)!, GraphProfile.ComposeName(profile.DeviceModel, description));
            var moving = !string.Equals(profile.FilePath, target, StringComparison.Ordinal);
            if (!moving && description.Equals(profile.ConfigurationName, StringComparison.Ordinal)) return;
            var (json, revision) = ProfileFileStorage.Read(profile.FilePath);
            if (IsCurrentProfile(profile) && _savedProfileRevision != null && revision != _savedProfileRevision)
                ProfileFileStorage.CheckRevision(profile.FilePath, _savedProfileRevision);
            var updated = ProfileFileStorage.WithName(json, profile, description);
            var newRevision = moving ? await ProfileFileStorage.RenameAsync(profile.FilePath, target, updated, revision)
                : await ProfileFileStorage.WriteAsync(profile.FilePath, updated, createNew: false, expectedRevision: revision);
            var markWarning = moving ? await MoveCurrentProfileMarkAsync(profile.FilePath, target) : "";
            if (moving) _reportVariableHistory.Remember(target, _reportVariableHistory.Read(profile.FilePath));
            var renamed = GraphSerializer.ReadProfile(moving ? target : profile.FilePath);
            var isCurrent = IsCurrentProfile(profile);
            if (isCurrent)
            {
                _currentProfilePath = renamed.FilePath;
                SetProfileIdentity(renamed.Name, renamed.ConfigurationName);
                _savedProfileName = renamed.Name;
                RootGraph.UpdatedAt = renamed.UpdatedAt;
                _savedProfileRevision = newRevision;
                if (_savedProfileSnapshot != null)
                    _savedProfileSnapshot = GraphSerializer.UpdateSnapshotIdentity(_savedProfileSnapshot, renamed);
            }
            RevealProfileFiles(renamed.FilePath);
            if (isCurrent) SelectProfileByPath(renamed.FilePath);
            StatusMessage = $"Профиль переименован: {renamed.DisplayName}" + markWarning;
        }
        catch (Exception ex) { StatusMessage = $"Не удалось переименовать профиль: {ex.Message}"; LogUiException("Переименование профиля", ex); }
    }

    private GraphProfile? RevealProfileFiles(params string[] paths)
    {
        IsProfilesCollapsed = false;
        _profileSearch = string.Empty;
        OnPropertyChanged(nameof(ProfileSearch));
        RefreshProfiles();
        var requested = paths.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (_profileCatalog.Concat(_importDrafts).Any(p => requested.Contains(p.FilePath) && !MatchesProductFilter(p)))
            ProductFilter = "Все изделия";
        foreach (var group in EngineerProfileGroups)
            if (group.Profiles.Any(p => requested.Contains(p.FilePath)))
                group.IsExpanded = true;
        return Profiles.FirstOrDefault(p => p.FilePath.Equals(paths[0], StringComparison.OrdinalIgnoreCase));
    }

    private async Task SaveImportDraftAsync(GraphProfile draft, string folder)
    {
        if (!draft.IsInFolder(folder))
        {
            StatusMessage = "Папка профилей изменилась. Импортируйте файл в выбранную папку.";
            return;
        }
        string? Validate(string value)
        {
            var description = DescriptionFromTitle(value, DeviceName);
            if (description.Length == 0) return "Введите название проверки.";
            if (value.Any(char.IsControl)) return "Введите название без управляющих символов.";
            var title = GraphProfile.ComposeName(DeviceName, description);
            return ProfileFileStorage.FindProfileWithName(folder, title, _equipmentCatalog, SelectedImportCard) == null
                ? null : "Профиль с таким названием уже есть. Введите другое название.";
        }

        var name = ProfileDescription;
        if (Validate(name) != null)
        {
            var entered = await PromptProfileNameAsync(draft, false, name, Validate);
            if (entered == null || !CanEditGraph || SelectedProfile != draft || folder != ProfilesFolder) return;
            if (Validate(entered) is { } error) { StatusMessage = error; return; }
            ProfileDescription = entered;
        }
        var title = GraphProfile.ComposeName(DeviceName, ProfileDescription);
        await SaveGraphToPathAsync(ProfileFileStorage.DisplayPath(folder, title), createNew: true, importDraft: draft);
    }
}
