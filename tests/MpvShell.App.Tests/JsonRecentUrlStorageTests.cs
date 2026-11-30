using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using MpvShell.App.Services;

namespace MpvShell.App.Tests;

public sealed class JsonRecentUrlStorageTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "MpvShell-history-tests", Guid.NewGuid().ToString("N"));
    private string HistoryPath => Path.Combine(_directory, "recent-urls.json");

    [Fact]
    public async Task Missing_file_and_parent_directory_should_restore_empty_history_without_creating_files()
    {
        var store = CreateStore();

        await store.InitializeAsync();

        store.Items.Should().BeEmpty();
        store.PersistenceError.Should().BeNull();
        Directory.Exists(_directory).Should().BeFalse();
    }

    [Fact]
    public async Task Restart_should_restore_order_deduplication_and_limit_with_minimal_versioned_json()
    {
        var store = CreateStore();
        for (var index = 0; index < 12; index++)
            await store.AddAsync($"https://example.com/{index}.mp4");
        await store.AddAsync("https://example.com/8.mp4");
        var restarted = CreateStore();

        await restarted.InitializeAsync();

        restarted.Items.Should().Equal(store.Items);
        restarted.Items.Should().HaveCount(10).And.OnlyHaveUniqueItems();
        restarted.Items[0].Should().Be("https://example.com/8.mp4");
        var bytes = await File.ReadAllBytesAsync(HistoryPath);
        bytes.Take(3).Should().NotEqual([0xef, 0xbb, 0xbf]);
        using var document = JsonDocument.Parse(bytes);
        document.RootElement.EnumerateObject().Select(property => property.Name).Should().BeEquivalentTo("version", "items");
        document.RootElement.GetProperty("version").GetInt32().Should().Be(1);
        Directory.GetFiles(_directory).Should().Equal(HistoryPath);
    }

    [Fact]
    public async Task Unicode_local_path_and_full_http_address_should_round_trip_without_requiring_file_existence()
    {
        var path = Path.Combine(_directory, "不存在的电影 🎞.mkv");
        var url = "https://example.com/视频.mp4?token=preserve-for-reopen#part";
        var store = CreateStore();
        await store.AddAsync(path);
        await store.AddAsync(url);
        var restarted = CreateStore();

        await restarted.InitializeAsync();

        restarted.Items.Should().Equal(url, path);
    }

    [Fact]
    public async Task History_with_progress_should_remain_readable_by_the_previous_portable_version()
    {
        Directory.CreateDirectory(_directory);
        var movie = Path.Combine(_directory, "影片 一.mkv");
        const string url = "https://example.com/movie";
        var original = JsonSerializer.Serialize(new { version = 1, items = new[] { url, movie, movie } });
        await File.WriteAllTextAsync(HistoryPath, original);
        var store = CreateStore();
        await store.InitializeAsync();
        store.Items.Should().Equal(url, movie);
        (await store.GetResumePositionAsync(movie)).Should().BeNull();
        (await File.ReadAllTextAsync(HistoryPath)).Should().Be(original);

        await store.SaveResumePositionAsync(movie, 123.25);
        var restarted = CreateStore();
        (await restarted.GetResumePositionAsync(movie)).Should().Be(123.25);
        restarted.Items.Should().Equal(url, movie);
        using var document = JsonDocument.Parse(await File.ReadAllBytesAsync(HistoryPath));
        var previousReader = document.RootElement.Deserialize<LegacyDocument>();
        previousReader!.Version.Should().Be(1);
        previousReader.Items.Should().Equal(url, movie);
        var positions = document.RootElement.GetProperty("positions");
        positions.EnumerateObject().Count().Should().Be(1);
        positions.GetProperty(movie).GetDouble().Should().Be(123.25);
        await restarted.SaveResumePositionAsync(movie, null);
        (await CreateStore().GetResumePositionAsync(movie)).Should().BeNull();
    }

    [Fact]
    public async Task Invalid_or_remote_progress_should_leave_usable_history_entries_intact()
    {
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(HistoryPath, """
            {"version":1,"items":["C:\\video\\a.mkv","C:\\video\\b.mkv","C:\\video\\c.mkv",
              "https://example.com/stream","C:\\video\\d.mkv"],"positions":{
              "C:\\video\\a.mkv":-10,"C:\\video\\b.mkv":"invalid","C:\\video\\c.mkv":1e999,
              "https://example.com/stream":30,"C:\\video\\d.mkv":55,"C:\\orphan.mkv":99}}
            """);
        var store = CreateStore();
        await store.InitializeAsync();
        store.Items.Should().HaveCount(5);
        store.PersistenceError.Should().BeNull();
        foreach (var source in store.Items.Take(4))
            (await store.GetResumePositionAsync(source)).Should().BeNull();
        (await store.GetResumePositionAsync(store.Items[4])).Should().Be(55);
        (await store.GetResumePositionAsync(@"C:\orphan.mkv")).Should().BeNull();
    }

    [Fact]
    public async Task Saving_the_same_position_should_retry_a_failed_atomic_write()
    {
        var store = CreateStore();
        var movie = Path.Combine(_directory, "movie.mkv");
        await store.AddAsync(movie);
        using (var heldFile = new FileStream(HistoryPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await store.SaveResumePositionAsync(movie, 72);
            store.PersistenceError.Should().Contain("未能保存");
            (await store.GetResumePositionAsync(movie)).Should().Be(72);
            (await CreateStore().GetResumePositionAsync(movie)).Should().BeNull();
        }
        await store.SaveResumePositionAsync(movie, 72);
        store.PersistenceError.Should().BeNull();
        (await CreateStore().GetResumePositionAsync(movie)).Should().Be(72);
    }

    [Fact]
    public async Task Ten_maximum_length_unicode_addresses_should_fit_the_file_limit_and_round_trip()
    {
        var store = CreateStore();
        for (var index = 0; index < 10; index++)
        {
            var prefix = $"https://example.com/{index}/";
            await store.AddAsync(prefix + new string('中', 32768 - prefix.Length));
        }
        var restarted = CreateStore();

        await restarted.InitializeAsync();

        restarted.Items.Should().HaveCount(10).And.Equal(store.Items);
        restarted.PersistenceError.Should().BeNull();
        new FileInfo(HistoryPath).Length.Should().BeGreaterThan(1024 * 1024).And.BeLessThan(4 * 1024 * 1024);
    }

    [Fact]
    public async Task Ten_maximum_length_local_paths_and_their_positions_should_fit_the_shared_file()
    {
        var storage = new JsonRecentUrlStorage(HistoryPath);
        var entries = Enumerable.Range(0, 10).Select(index =>
        {
            var prefix = $@"C:\{index}\";
            return new RecentMediaEntry(prefix + new string('中', 32768 - prefix.Length), index + 0.5);
        }).ToArray();

        await storage.WriteAsync(entries, CancellationToken.None);
        var store = CreateStore();
        await store.InitializeAsync();
        store.Items.Should().Equal(entries.Select(entry => entry.Source));
        foreach (var entry in entries)
            (await store.GetResumePositionAsync(entry.Source)).Should().Be(entry.PositionSeconds!.Value);
        new FileInfo(HistoryPath).Length.Should().BeLessThan(4 * 1024 * 1024);
    }

    [Fact]
    public async Task Remove_should_persist_only_the_selected_entry_removal_and_discard_its_progress()
    {
        var store = CreateStore();
        var movie = Path.Combine(_directory, "Movie.mkv");
        var other = Path.Combine(_directory, "movie.mkv");
        const string url = "https://example.com/movie.mkv";
        await store.AddAsync(other);
        await store.SaveResumePositionAsync(other, 37);
        await store.AddAsync(movie);
        await store.SaveResumePositionAsync(movie, 24);
        await store.AddAsync(url);

        var removing = CreateStore();
        await removing.RemoveAsync(movie);
        await removing.SaveResumePositionAsync(movie, 45);
        var restarted = CreateStore();
        await restarted.InitializeAsync();

        restarted.Entries.Should().Equal(new RecentMediaEntry(url), new RecentMediaEntry(other, 37));
        using var document = JsonDocument.Parse(await File.ReadAllBytesAsync(HistoryPath));
        document.RootElement.GetProperty("positions").TryGetProperty(movie, out _).Should().BeFalse();
        await restarted.AddAsync(movie);
        restarted.Entries[0].Should().Be(new RecentMediaEntry(movie));
    }

    [Fact]
    public async Task Clear_should_survive_restart_and_ignore_unrelated_old_backup()
    {
        var store = CreateStore();
        await store.AddAsync("https://example.com/old.mp4");
        File.Copy(HistoryPath, HistoryPath + ".bak");

        await store.ClearAsync();
        var restarted = CreateStore();
        await restarted.InitializeAsync();

        restarted.Items.Should().BeEmpty();
        restarted.PersistenceError.Should().BeNull();
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(HistoryPath));
        document.RootElement.GetProperty("items").GetArrayLength().Should().Be(0);
        Directory.GetFiles(_directory, "*.tmp").Should().BeEmpty();
    }

    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("{\"version\":99,\"items\":[]}")]
    [InlineData("{\"items\":[]}")]
    [InlineData("{\"version\":1}")]
    [InlineData("{\"version\":1,\"items\":null}")]
    [InlineData("{\"version\":1,\"items\":[123]}")]
    public async Task Invalid_document_should_not_prevent_startup_or_subsequent_successful_save(string json)
    {
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(HistoryPath, json, new UTF8Encoding(false));
        var store = CreateStore();

        await store.InitializeAsync();

        store.Items.Should().BeEmpty();
        store.PersistenceError.Should().Contain("无法读取");
        (await File.ReadAllTextAsync(HistoryPath)).Should().Be(json);
        await store.AddAsync("https://example.com/new.mp4");
        store.PersistenceError.Should().BeNull();
        var restarted = CreateStore();
        await restarted.InitializeAsync();
        restarted.Items.Should().Equal("https://example.com/new.mp4");
    }

    [Fact]
    public async Task Oversized_document_should_be_rejected_without_reading_it_into_history()
    {
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(HistoryPath, new string(' ', 4 * 1024 * 1024 + 1), new UTF8Encoding(false));
        var store = CreateStore();

        await store.InitializeAsync();

        store.Items.Should().BeEmpty();
        store.PersistenceError.Should().Contain("无法读取");
    }

    [Fact]
    public async Task Unwritable_destination_should_keep_session_usable_and_report_failed_save()
    {
        Directory.CreateDirectory(HistoryPath);
        var store = CreateStore();

        await store.InitializeAsync();
        await store.AddAsync("https://example.com/new.mp4");

        store.Items.Should().Equal("https://example.com/new.mp4");
        store.PersistenceError.Should().Contain("未能保存");
        Directory.GetFiles(_directory, "*.tmp").Should().BeEmpty();
    }

    [Fact]
    public async Task Failed_atomic_replacement_should_preserve_old_file_and_remove_temporary_file()
    {
        var storage = new JsonRecentUrlStorage(HistoryPath);
        await storage.WriteAsync([new("https://example.com/old.mp4")], CancellationToken.None);
        var original = await File.ReadAllBytesAsync(HistoryPath);
        using (var heldFile = new FileStream(HistoryPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var write = () => storage.WriteAsync([new("https://example.com/new.mp4")], CancellationToken.None);

            var failure = await write.Should().ThrowAsync<Exception>();
            (failure.Which is IOException or UnauthorizedAccessException).Should().BeTrue("锁定目标的替换失败应为文件访问错误");

            (await File.ReadAllBytesAsync(HistoryPath)).Should().Equal(original);
            Directory.GetFiles(_directory, "*.tmp").Should().BeEmpty();
        }

        (await storage.ReadAsync(CancellationToken.None)).Should().Equal(new RecentMediaEntry("https://example.com/old.mp4"));
        await storage.WriteAsync([], CancellationToken.None);
        (await storage.ReadAsync(CancellationToken.None)).Should().BeEmpty();
    }

    [Fact]
    public async Task Cancelled_storage_operations_should_not_create_or_replace_files()
    {
        var storage = new JsonRecentUrlStorage(HistoryPath);
        await storage.WriteAsync([new("https://example.com/old.mp4")], CancellationToken.None);
        var original = await File.ReadAllBytesAsync(HistoryPath);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await ((Func<Task>)(() => storage.ReadAsync(cancellation.Token))).Should().ThrowAsync<OperationCanceledException>();
        await ((Func<Task>)(() => storage.WriteAsync([], cancellation.Token))).Should().ThrowAsync<OperationCanceledException>();

        (await File.ReadAllBytesAsync(HistoryPath)).Should().Equal(original);
        Directory.GetFiles(_directory).Should().Equal(HistoryPath);
    }

    private RecentUrlStore CreateStore() => new(new JsonRecentUrlStorage(HistoryPath));

    private sealed record LegacyDocument(
        [property: JsonPropertyName("version")] int Version,
        [property: JsonPropertyName("items")] string?[]? Items);

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }
}
