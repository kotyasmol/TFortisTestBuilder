using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using TestBuilder.ViewModels.StepVM;

namespace TestBuilder.Services;

public sealed class SubtestTemplate
{
    internal SubtestTemplate(string json, string filePath = "", string revision = "", string? aliasPath = null)
    {
        var graph = GraphSerializer.ReadTemplate(json);
        try
        {
            Name = graph.Title;
            Description = graph.Nodes.Count == 1 ? graph.Nodes[0] switch
            {
                SubtestNodeViewModel subtest => subtest.Description,
                ForEachSlaveNodeViewModel => "Цикл с вложенным графом",
                var node => node.DisplayTitle
            } : $"Нод — {graph.Nodes.Count}, связей — {graph.Connections.Count}";
        }
        finally { graph.DisposeNodes(); }
        FilePath = filePath;
        Revision = revision;
        AliasPath = aliasPath;
        Json = json;
    }

    public string Name { get; }
    public string Description { get; }
    internal string FilePath { get; }
    internal string Revision { get; }
    internal string? AliasPath { get; }
    internal string DragId { get; } = Guid.NewGuid().ToString("N");
    internal string Json { get; }
}

public sealed record SubtestFolder(string Name, string DirectoryPath, IReadOnlyList<SubtestTemplate> Templates);

internal sealed class SubtestLibrary(string bundledFolder, string localFolder,
    params (string Name, string Path)[] previousFolders)
{
    private const string Shared = "Общие шаблоны";
    private const string Personal = "Мои шаблоны";

    internal static SubtestLibrary Default { get; } = ForWorkstation(AppContext.BaseDirectory,
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments, Environment.SpecialFolderOption.DoNotVerify),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify));

    internal static SubtestLibrary ForWorkstation(string app, string documents, string localData) => new(
        Path.Combine(app, Shared),
        Path.Combine(string.IsNullOrEmpty(documents) ? localData : documents, "TFortisTestBuilder", Personal),
        ("Общие из прежней версии", Path.Combine(app, "Общие подтесты")),
        ("Мои из прежней версии", Path.Combine(string.IsNullOrEmpty(documents) ? localData : documents, "TFortisTestBuilder", "Мои подтесты")),
        ("Общие из справочника", Path.Combine(app, "reference", "subtests")),
        ("Мои из локальной папки", Path.Combine(localData, "TFortisTestBuilder", "subtests")));

    internal IReadOnlyList<SubtestFolder> Load(out string message)
    {
        var folders = new List<SubtestFolder>();
        var errors = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        ReadFolder(Shared, bundledFolder);
        ReadFolder(Personal, localFolder);
        foreach (var (name, path) in previousFolders)
            ReadFolder(name, path, legacy: true);
        message = string.Join(Environment.NewLine, errors);
        return folders;

        void ReadFolder(string name, string folder, bool legacy = false)
        {
            var entries = new List<SubtestTemplate>();
            if (Directory.Exists(folder))
            {
                try
                {
                    foreach (var path in Directory.EnumerateFiles(folder, "*.json").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                    {
                        try
                        {
                            var (json, revision) = ProfileFileStorage.Read(path);
                            if (!seen.Add(json)) continue;
                            // Keep the installation and earlier libraries intact, including read-only shares.
                            var alias = folder == localFolder ? null : Path.Combine(localFolder, ".names", revision + ".txt");
                            if (alias != null && File.Exists(alias))
                            {
                                var title = File.ReadAllText(alias).Trim();
                                if (title.Length > 0) json = GraphSerializer.RenameTemplate(json, title);
                            }
                            entries.Add(new SubtestTemplate(json, path, revision, alias));
                        }
                        catch (Exception ex) { errors.Add($"{name} / {Path.GetFileName(path)} — {ex.Message}"); }
                    }
                }
                catch (Exception ex) { errors.Add(ex.Message); }
            }
            if (!legacy || entries.Count > 0) folders.Add(new(name, folder, entries));
        }
    }

    internal async Task RenameAsync(SubtestTemplate entry, string name)
    {
        name = name.Trim();
        if (name.Length == 0 || name.Any(char.IsControl))
            throw new InvalidOperationException("Введите название шаблона без переносов строк.");
        if (name == entry.Name) return;
        if (ProfileFileStorage.Read(entry.FilePath).Revision != entry.Revision)
            throw new IOException("Файл шаблона изменился. Обновите библиотеку и повторите переименование.");
        if (entry.AliasPath is { } alias)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(alias)!);
            await ProfileFileStorage.WriteAsync(alias, name, createNew: false);
            return;
        }
        var destination = ProfileFileStorage.DisplayPath(localFolder, name);
        if (!string.Equals(destination, entry.FilePath, StringComparison.OrdinalIgnoreCase) && File.Exists(destination))
            throw new IOException("Файл с таким названием уже есть. Выберите другое название.");
        await ProfileFileStorage.RenameAsync(entry.FilePath, destination,
            GraphSerializer.RenameTemplate(entry.Json, name), entry.Revision);
    }

    internal async Task<string> AddAsync(string json)
    {
        var entry = new SubtestTemplate(json);
        Directory.CreateDirectory(localFolder);
        var path = ProfileFileStorage.NewCopyPath(localFolder, entry.Name);
        await ProfileFileStorage.WriteAsync(path, json, createNew: true);
        return path;
    }
}
