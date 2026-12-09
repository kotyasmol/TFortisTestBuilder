using System.Text.Json;
using TestBuilder.Domain.Modbus;
using TestBuilder.Services;
using TestBuilder.Services.Modbus;
using TestBuilder.ViewModels;
using TestBuilder.ViewModels.StepVM;

namespace TestBuilder.Tests.SerializationTests;

[Collection("Graph editor UI")]
public class ProfileSaveTests
{
    private const string OriginalJson = """
        {"name":"Исходный профиль","deviceModel":"Модель А","configurationName":"Полная проверка",
         "updatedAt":"2025-01-02T03:04:05Z","nodes":[{"id":"0","type":"Delay","milliseconds":10}],"connections":[]}
        """;

    [Fact]
    public async Task SavingUnchangedLegacyProfileKeepsItsExactBytesAndDate()
    {
        using var files = new ProfileFolder();
        var path = files.Write("original.json", OriginalJson);
        var bytes = File.ReadAllBytes(path);
        File.SetLastWriteTimeUtc(path, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var date = File.GetLastWriteTimeUtc(path);
        using var bus = new ModbusService();
        using var vm = new TestViewModel(bus, new SlaveManager(bus));
        await vm.SelectProfileAsync(GraphSerializer.ReadProfile(path));

        await vm.SaveGraphCommand.ExecuteAsync(null);

        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.Equal(date, File.GetLastWriteTimeUtc(path));
    }

    [Fact]
    public async Task SavingAnEditedProfileRefusesExternalChangesAndKeepsTheEditsInMemory()
    {
        using var files = new ProfileFolder();
        var path = files.Write("original.json", OriginalJson);
        using var bus = new ModbusService();
        using var vm = new TestViewModel(bus, new SlaveManager(bus));
        await vm.SelectProfileAsync(GraphSerializer.ReadProfile(path));
        var delay = Assert.IsType<DelayNodeViewModel>(Assert.Single(vm.Nodes));
        delay.Milliseconds = 20;
        var external = OriginalJson.Replace("milliseconds\":10", "milliseconds\":30");
        File.WriteAllText(path, external);

        await vm.SaveGraphCommand.ExecuteAsync(null);

        Assert.Contains("Файл изменился на диске", vm.StatusMessage);
        Assert.Equal(external, File.ReadAllText(path));
        Assert.Equal(20, delay.Milliseconds);
        Assert.Empty(Directory.GetFiles(files.Path, "*.tmp"));
    }

    [Fact]
    public async Task ProfileSwitchAndNewDraftRespectDiscardConfirmation()
    {
        using var files = new ProfileFolder();
        var original = files.Write("original.json", OriginalJson);
        var other = files.Write("other.json", OriginalJson.Replace("Исходный профиль", "Другой профиль"));
        using var bus = new ModbusService();
        using var vm = new TestViewModel(bus, new SlaveManager(bus));
        await vm.SelectProfileAsync(GraphSerializer.ReadProfile(original));
        var delay = Assert.IsType<DelayNodeViewModel>(Assert.Single(vm.Nodes));
        delay.Milliseconds = 20;
        int prompts = 0;
        vm.ConfirmDiscardProfileAsync = () => { prompts++; return Task.FromResult(false); };

        await vm.SelectProfileAsync(GraphSerializer.ReadProfile(other));
        await vm.NewProfileCommand.ExecuteAsync(null);

        Assert.Equal(2, prompts);
        Assert.Equal(original, vm.SelectedProfile!.FilePath);
        Assert.Same(delay, Assert.Single(vm.Nodes));
        vm.ConfirmDiscardProfileAsync = () => Task.FromResult(true);
        await vm.SelectProfileAsync(GraphSerializer.ReadProfile(other));
        Assert.Equal(other, vm.SelectedProfile!.FilePath);
    }

    [Fact]
    public async Task EditedSavePreservesUnknownFieldsAndExistingNodeIds()
    {
        using var files = new ProfileFolder();
        var path = files.Write("original.json", """
            {"name":"Профиль","vendorData":{"revision":3},"nodes":[
              {"id":"remove-me","type":"Delay"},
              {"id":"serial-node","type":"Serial Console","vendorNode":{"tags":["a"]},"serialConsole":{"extension":42}},
              {"id":"end-node","type":"End"}],"connections":[
              {"sourceNodeId":"serial-node","sourceConnector":"True","targetNodeId":"end-node","targetConnector":"Вход","vendorLink":true}]}
            """);
        using var bus = new ModbusService();
        using var vm = new TestViewModel(bus, new SlaveManager(bus));
        await vm.SelectProfileAsync(GraphSerializer.ReadProfile(path));
        Assert.DoesNotContain("Ошибка", vm.StatusMessage);
        vm.Nodes.Remove(Assert.IsType<DelayNodeViewModel>(vm.Nodes[0]));
        await vm.SaveGraphCommand.ExecuteAsync(null);

        Assert.False(File.Exists(path));
        Assert.Equal("Профиль.json", Path.GetFileName(vm.SelectedProfile!.FilePath));
        using var saved = JsonDocument.Parse(File.ReadAllText(vm.SelectedProfile.FilePath));
        var root = saved.RootElement;
        Assert.Equal(3, root.GetProperty("vendorData").GetProperty("revision").GetInt32());
        var serial = root.GetProperty("nodes")[0];
        Assert.Equal("serial-node", serial.GetProperty("id").GetString());
        Assert.Equal("a", serial.GetProperty("vendorNode").GetProperty("tags")[0].GetString());
        Assert.Equal(42, serial.GetProperty("serialConsole").GetProperty("extension").GetInt32());
        Assert.True(root.GetProperty("connections")[0].GetProperty("vendorLink").GetBoolean());
    }

    [Fact]
    public async Task ImportDoesNotPublishInvalidProfilesOrOverwriteExistingFiles()
    {
        using var files = new ProfileFolder();
        var path = files.Write("Модель А · Полная проверка.json", OriginalJson);
        using var source = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(OriginalJson.Replace("\"milliseconds\":10", "\"milliseconds\":20")));
        var draft = await ProfileFileStorage.ImportAsync(source, files.Path, "existing.json");
        Assert.True(draft!.IsImportDraft);
        Assert.Equal(OriginalJson, File.ReadAllText(path));
        using var invalid = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(OriginalJson.Replace("\"type\":\"Delay\"", "\"type\":\"\"")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => ProfileFileStorage.ImportAsync(invalid, files.Path, "broken.json"));
        Assert.Single(Directory.GetFiles(files.Path));
    }

    [Fact]
    public async Task SameTitleImportOpensIncomingGraphAndAsksForAFreeNameOnlyOnSave()
    {
        using var folder = new ProfileFolder();
        var original = folder.Write("legacy.json", OriginalJson);
        var date = File.GetLastWriteTimeUtc(original);
        using var bus = new ModbusService();
        using var vm = new TestViewModel(bus, new SlaveManager(bus)) { IsOperatorView = false };
        var incoming = """{"name":"Новая версия","deviceModel":"Модель А","configurationName":"Полная проверка","nodes":[{"id":"end","type":"End"}],"connections":[],"revisionNote":"из импорта"}""";
        int prompts = 0;
        vm.PromptProfileNameAsync = (draft, _, _, validate) =>
        {
            prompts++;
            Assert.True(draft.IsImportDraft);
            Assert.NotNull(validate("ПОЛНАЯ ПРОВЕРКА"));
            Assert.Null(validate("Для испытаний"));
            return Task.FromResult<string?>(prompts == 1 ? null : "Для испытаний");
        };
        await vm.ImportProfileFilesAsync(folder.Path, [("другая версия.json", () => OpenJson(incoming))]);
        var draft = Assert.Single(vm.Profiles, p => p.IsImportDraft);
        Assert.Same(draft, vm.SelectedProfile);
        Assert.IsType<EndNodeViewModel>(Assert.Single(vm.Nodes));
        Assert.Single(vm.StationProfiles);
        Assert.Equal(0, prompts);
        var delay = new DelayNodeViewModel { Milliseconds = 153 };
        vm.Nodes.Add(delay);
        await vm.SaveGraphCommand.ExecuteAsync(null);
        Assert.Equal(1, prompts);
        Assert.Same(draft, vm.SelectedProfile);
        Assert.Contains(delay, vm.Nodes);
        Assert.Single(Directory.GetFiles(folder.Path));
        await vm.SaveGraphCommand.ExecuteAsync(null);
        Assert.Equal(2, prompts);
        Assert.DoesNotContain(vm.Profiles, p => p.IsImportDraft);
        var saved = vm.SelectedProfile!;
        Assert.Equal("Модель А · Для испытаний", saved.DisplayName);
        Assert.Contains(saved, vm.StationProfiles);
        using var json = JsonDocument.Parse(File.ReadAllText(saved.FilePath));
        Assert.Equal("из импорта", json.RootElement.GetProperty("revisionNote").GetString());
        Assert.Equal(153, json.RootElement.GetProperty("nodes")[1].GetProperty("milliseconds").GetInt32());
        delay.Milliseconds = 157;
        await vm.SaveGraphCommand.ExecuteAsync(null);
        Assert.Equal(2, prompts);
        Assert.Equal(saved.FilePath, vm.SelectedProfile!.FilePath);
        Assert.Equal(2, Directory.GetFiles(folder.Path).Length);
        Assert.Equal(OriginalJson, File.ReadAllText(original));
        Assert.Equal(date, File.GetLastWriteTimeUtc(original));
    }

    [Fact]
    public async Task BatchKeepsEachDraftSelectableAndAcceptsANameEnteredInTheEditor()
    {
        using var folder = new ProfileFolder();
        folder.Write("original.json", OriginalJson);
        using var bus = new ModbusService();
        using var vm = new TestViewModel(bus, new SlaveManager(bus)) { IsOperatorView = false };
        await vm.ImportProfileFilesAsync(folder.Path, [
            ("one.json", () => OpenJson(OriginalJson.Replace(":10}", ":11}"))),
            ("two.json", () => OpenJson(OriginalJson.Replace(":10}", ":12}")))
        ]);
        Assert.Equal(2, vm.Profiles.Count(p => p.IsImportDraft));
        Assert.Equal(11, Assert.Single(vm.Nodes.OfType<DelayNodeViewModel>()).Milliseconds);
        await vm.SelectProfileAsync(vm.Profiles.Single(p => p.ImportSourceName == "two.json"));
        Assert.Equal(12, Assert.Single(vm.Nodes.OfType<DelayNodeViewModel>()).Milliseconds);
        vm.ProfileDescription = "Для другого стенда";
        await vm.SaveGraphCommand.ExecuteAsync(null);
        Assert.Equal("Для другого стенда", vm.SelectedProfile!.ConfigurationName);
        Assert.Single(vm.Profiles, p => p.IsImportDraft);
        Assert.Equal(2, vm.AllProfiles.Count);
    }

    private static Task<Stream> OpenJson(string json) =>
        Task.FromResult<Stream>(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)));

    [Fact]
    public async Task ImportUsesProfileDisplayNameInsteadOfSourceFilename()
    {
        using var files = new ProfileFolder();
        using var source = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(OriginalJson));
        await ProfileFileStorage.ImportAsync(source, files.Path, "external_name.json");
        Assert.Equal("Модель А · Полная проверка.json", Path.GetFileName(Assert.Single(Directory.GetFiles(files.Path))));
    }

    [Fact]
    public async Task RenameDoesNotReplaceAnotherProfile()
    {
        using var files = new ProfileFolder();
        var source = files.Write("old.json", OriginalJson);
        var occupied = files.Write("Новое имя.json", "another profile");
        var snapshot = ProfileFileStorage.Read(source);
        await Assert.ThrowsAsync<IOException>(() =>
            ProfileFileStorage.RenameAsync(source, occupied, snapshot.Json, snapshot.Revision));
        Assert.Equal(OriginalJson, File.ReadAllText(source));
        Assert.Equal("another profile", File.ReadAllText(occupied));
    }

    [Fact]
    public void LatestBadgeSkipsProfilesThatCannotBeOpened()
    {
        using var files = new ProfileFolder();
        var original = files.Write("original.json", OriginalJson);
        var invalid = files.Write("future.json", OriginalJson.Replace("2025-01-02", "2026-01-02").Replace("\"type\":\"Delay\"", "\"type\":\"\""));
        using var bus = new ModbusService();
        using var vm = new TestViewModel(bus, new SlaveManager(bus));

        Assert.True(vm.Profiles.Single(p => p.FilePath == original).IsLatest);
        Assert.False(vm.Profiles.Single(p => p.FilePath == invalid).IsLatest);
    }

    [Fact]
    public async Task TwoNameParts_PreserveLegacyOnOpen_AndComposeCopyWithUndo()
    {
        using var files = new ProfileFolder();
        var original = files.Write("original.json", OriginalJson);
        using var bus = new ModbusService(); using var vm = new TestViewModel(bus, new SlaveManager(bus));
        vm.SelectedProfile = GraphSerializer.ReadProfile(original);
        Assert.Equal("Исходный профиль", vm.CurrentProfileName);
        Assert.Equal("Полная проверка", vm.ProfileDescription);
        vm.ProfileDescription = "Полная проверка"; // Leaving an unchanged field must not rename a legacy file.
        Assert.Equal("Исходный профиль", vm.CurrentProfileName);
        vm.ProfileDescription = "Проверка питания";
        Assert.Equal("Модель А · Проверка питания", vm.CurrentProfileName);
        vm.SelectedEquipmentModel = vm.EquipmentModels.Single(model => model.Id == "psw-2g");
        Assert.Equal("PSW-2G · Проверка питания", vm.CurrentProfileName);
        vm.UndoCommand.Execute(null);
        Assert.Equal("Модель А · Проверка питания", vm.CurrentProfileName);
        vm.UndoCommand.Execute(null);
        Assert.Equal("Исходный профиль", vm.CurrentProfileName);
        Assert.Equal("Полная проверка", vm.ProfileDescription);
        vm.RedoCommand.Execute(null); vm.RedoCommand.Execute(null);
        await vm.SaveGraphCommand.ExecuteAsync(null);
        Assert.Equal(OriginalJson, File.ReadAllText(original));
        Assert.Equal("Проверка питания", vm.SelectedProfile!.ConfigurationName);
        var copy = vm.SelectedProfile;
        vm.SelectedProfile = GraphSerializer.ReadProfile(original); vm.SelectedProfile = copy;
        Assert.Equal("PSW-2G", vm.DeviceName);
        Assert.Equal("Проверка питания", vm.ProfileDescription);
        Assert.Equal("PSW-2G · Проверка питания", vm.CurrentProfileName);
        Assert.Equal("PSW-2G", vm.EngineerProfileGroups.Single(g => g.Profiles.Contains(copy)).Name);
    }

    [Fact]
    public async Task RenamedSave_CreatesSelectedCopy_AndSubsequentSaveUpdatesOnlyCopy()
    {
        using var files = new ProfileFolder();
        var original = files.Write("original.json", OriginalJson);
        var originalBytes = File.ReadAllBytes(original);
        var originalDate = File.GetLastWriteTimeUtc(original);
        using var bus = new ModbusService();
        using var vm = new TestViewModel(bus, new SlaveManager(bus));
        vm.SelectedProfile = GraphSerializer.ReadProfile(original);
        var delay = vm.Nodes.OfType<DelayNodeViewModel>().Single();
        delay.Milliseconds = 20;
        vm.ProfileSearch = "Исходный";
        vm.CurrentProfileName = "Проверка для завода 2";
        await vm.SaveGraphCommand.ExecuteAsync(null);

        var copy = Assert.IsType<GraphProfile>(vm.SelectedProfile);
        Assert.NotEqual(original, copy.FilePath);
        Assert.Equal(originalBytes, File.ReadAllBytes(original));
        Assert.Equal(originalDate, File.GetLastWriteTimeUtc(original));
        Assert.Equal("Модель А", copy.DeviceModel);
        Assert.Equal("Проверка для завода 2", copy.ConfigurationName);
        Assert.Equal("", vm.ProfileSearch);
        Assert.Contains(copy, vm.Profiles);
        Assert.Same(delay, vm.Nodes.Single());
        Assert.Equal(2, Directory.GetFiles(files.Path, "*.json").Length);
        Assert.InRange(copy.UpdatedAt!.Value, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow);

        delay.Milliseconds = 30;
        await vm.SaveGraphCommand.ExecuteAsync(null);
        Assert.Equal(copy.FilePath, vm.SelectedProfile!.FilePath);
        Assert.Equal(2, Directory.GetFiles(files.Path, "*.json").Length);
        Assert.Equal(originalBytes, File.ReadAllBytes(original));
        using var saved = JsonDocument.Parse(File.ReadAllText(copy.FilePath));
        Assert.Equal(30, saved.RootElement.GetProperty("nodes")[0].GetProperty("milliseconds").GetInt32());
        Assert.Equal(copy.UpdatedAt, vm.RootGraph.UpdatedAt);
    }

    [Fact]
    public async Task SameNameSave_UpdatesDateWithoutReplacingCatalogItem_AndBlankNameWritesNothing()
    {
        using var files = new ProfileFolder();
        var path = files.Write("Модель А · Полная проверка.json", OriginalJson);
        using var bus = new ModbusService();
        using var vm = new TestViewModel(bus, new SlaveManager(bus));
        vm.RefreshProfiles(); vm.SelectedProfile = Assert.Single(vm.Profiles);
        var profile = vm.SelectedProfile;
        var previousDate = profile.UpdatedAt;
        vm.CurrentProfileName = "  Исходный профиль  ";
        vm.Nodes.OfType<DelayNodeViewModel>().Single().Milliseconds = 42;
        await vm.SaveGraphCommand.ExecuteAsync(null);
        Assert.Same(profile, vm.SelectedProfile);
        Assert.True(profile.UpdatedAt > previousDate);
        Assert.Equal("Исходный профиль", vm.CurrentProfileName);
        Assert.Single(Directory.GetFiles(files.Path, "*.json"));
        var saved = File.ReadAllBytes(path);
        vm.CurrentProfileName = " ";
        await vm.SaveGraphCommand.ExecuteAsync(null);
        Assert.Equal(saved, File.ReadAllBytes(path));
        Assert.Equal("Введите название профиля.", vm.StatusMessage);
    }

    [Fact]
    public async Task NameCollisionAndLateFileCollision_DoNotOverwriteEitherProfile()
    {
        using var files = new ProfileFolder();
        var original = files.Write("original.json", OriginalJson);
        var existing = files.Write("Модель А · Копия.json", "occupied");
        using var bus = new ModbusService();
        using var vm = new TestViewModel(bus, new SlaveManager(bus));
        vm.SelectedProfile = GraphSerializer.ReadProfile(original);
        vm.CurrentProfileName = "Копия";
        await vm.SaveGraphCommand.ExecuteAsync(null);
        Assert.Equal("Модель А · Копия (2).json", System.IO.Path.GetFileName(vm.SelectedProfile!.FilePath));
        Assert.Equal("occupied", File.ReadAllText(existing));
        Assert.Equal(OriginalJson, File.ReadAllText(original));
        var selected = vm.SelectedProfile;
        var savedDate = vm.RootGraph.UpdatedAt;
        await vm.SaveGraphToPathAsync(existing, createNew: true);
        Assert.StartsWith("Ошибка сохранения:", vm.StatusMessage);
        Assert.Same(selected, vm.SelectedProfile);
        Assert.Equal(savedDate, vm.RootGraph.UpdatedAt);
        Assert.Equal("occupied", File.ReadAllText(existing));
        Assert.Empty(Directory.GetFiles(files.Path, "*.tmp"));
    }

    [Theory]
    [InlineData("../Заказ: * / ?", ".._Заказ_ _ _ _.json")]
    [InlineData("CON", "_CON.json")]
    [InlineData("   ...  ", "Профиль.json")]
    public void CopyFileNames_ArePortableAndStayInsideProfileFolder(string name, string expected)
    {
        using var files = new ProfileFolder();
        var path = ProfileFileStorage.NewCopyPath(files.Path, name);
        Assert.Equal(files.Path, System.IO.Path.GetDirectoryName(path));
        Assert.Equal(expected, System.IO.Path.GetFileName(path));
    }

    [Fact]
    public void ModificationDate_PreservesEmbeddedDateAcrossCopies_AndFallsBackForLegacyFiles()
    {
        using var files = new ProfileFolder();
        var path = files.Write("original.json", OriginalJson);
        var copied = System.IO.Path.Combine(files.Path, "copied.json");
        File.Copy(path, copied);
        File.SetLastWriteTimeUtc(copied, new DateTime(2026, 10, 14, 12, 0, 0, DateTimeKind.Utc));
        Assert.Equal(DateTimeOffset.Parse("2025-01-02T03:04:05Z"), GraphSerializer.ReadProfile(copied).UpdatedAt);
        var legacy = files.Write("legacy.json", """{"name":"Старый профиль","nodes":[],"connections":[]}""");
        var date = new DateTime(2024, 3, 2, 12, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(legacy, date);
        Assert.Equal(new DateTimeOffset(date), GraphSerializer.ReadProfile(legacy).UpdatedAt);
        using var bus = new ModbusService(); using var vm = new TestViewModel(bus, new SlaveManager(bus));
        GraphSerializer.Deserialize(OriginalJson, vm);
        using var json = JsonDocument.Parse(GraphSerializer.Serialize(vm, vm.CurrentProfileName));
        Assert.Equal(DateTimeOffset.Parse("2025-01-02T03:04:05Z"), json.RootElement.GetProperty("updatedAt").GetDateTimeOffset());
        vm.NewProfileCommand.Execute(null);
        Assert.Null(vm.RootGraph.UpdatedAt);
    }

    [Theory]
    [InlineData("01 · Одно устройство · старый", true)]
    [InlineData("02 · Несколько устройств · старый", false)]
    [InlineData("03 · Повтор до успеха · старый", true)]
    public async Task ImportedLoopExamplesOpenInTheEngineerEditor(string name, bool needsMigration)
    {
        using var folder = new ProfileFolder();
        using var bus = new ModbusService();
        using var vm = new TestViewModel(bus, new SlaveManager(bus)) { IsOperatorView = false };
        var file = Support.TestProfilePaths.Find(Path.Combine("Проверка цикла и миграции", "Старые", name + ".json"));
        var files = new[] { (Path.GetFileName(file), (Func<Task<Stream>>)(() => Task.FromResult<Stream>(File.OpenRead(file)))) };
        vm.IsProfilesCollapsed = true;
        vm.ProductFilter = "Платы";
        vm.ProfileSearch = "другой профиль";
        await vm.ImportProfileFilesAsync(folder.Path, files);
        var profile = Assert.Single(vm.Profiles);
        Assert.Same(profile, vm.SelectedProfile);
        Assert.False(vm.IsProfilesCollapsed);
        var timestamp = File.GetLastWriteTimeUtc(profile.FilePath);
        await vm.ImportProfileFilesAsync(folder.Path, files);
        Assert.Equal(timestamp, File.GetLastWriteTimeUtc(profile.FilePath));
        Assert.Single(Directory.GetFiles(folder.Path, "*.json"));
        Assert.Contains("Открыт профиль", vm.StatusMessage);
        Assert.Equal(name, vm.CurrentProfileName);
        Assert.Equal(needsMigration, Assert.Single(vm.Nodes.OfType<ForEachSlaveNodeViewModel>()).HasMigrationInBody);
        Assert.True(vm.CanReloadProfile, vm.StatusMessage);
        Assert.Contains(profile, Assert.Single(vm.EngineerProfileGroups).VisibleProfiles);
    }

    [Fact]
    public async Task BatchImportRevealsValidProfilesAndKeepsCurrentEditsIfSwitchIsDeclined()
    {
        using var folder = new ProfileFolder();
        using var bus = new ModbusService();
        using var vm = new TestViewModel(bus, new SlaveManager(bus)) { IsOperatorView = false };
        var current = folder.Write("Текущий.json", OriginalJson);
        await vm.SelectProfileAsync(GraphSerializer.ReadProfile(current));
        var delay = Assert.Single(vm.Nodes.OfType<DelayNodeViewModel>());
        delay.Milliseconds = 75;
        var prompted = false;
        vm.ConfirmDiscardProfileAsync = () => { prompted = true; return Task.FromResult(false); };

        Task<Stream> Open(string json) => Task.FromResult<Stream>(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)));
        await vm.ImportProfileFilesAsync(folder.Path, [
            ("bad.json", () => Open("{")),
            ("one.json", () => Open(OriginalJson.Replace("Модель А", "Модель Б"))),
            ("two.json", () => Open(OriginalJson.Replace("Модель А", "Модель В")))
        ]);

        Assert.True(prompted);
        Assert.Equal(current, vm.SelectedProfile!.FilePath);
        Assert.Equal(75, delay.Milliseconds);
        Assert.Contains("bad.json", vm.StatusMessage);
        Assert.Equal(3, Directory.GetFiles(folder.Path, "*.json").Length);
        Assert.All(vm.EngineerProfileGroups.Where(g => g.Name is "Модель Б" or "Модель В"),
            group => Assert.Single(group.VisibleProfiles));
    }

    private sealed class ProfileFolder : IDisposable
    {
        private readonly string _previous = AppSettings.Instance.GraphsFolder;
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "profile-save-" + Guid.NewGuid().ToString("N"));
        public ProfileFolder() { Directory.CreateDirectory(Path); AppSettings.Instance.GraphsFolder = Path; }
        public string Write(string name, string text) { var path = System.IO.Path.Combine(Path, name); File.WriteAllText(path, text); return path; }
        public void Dispose() { AppSettings.Instance.GraphsFolder = _previous; Directory.Delete(Path, true); }
    }
}
