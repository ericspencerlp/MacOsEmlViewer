using MyEmlViewer.Core.History;
using MyEmlViewer.Core.Rendering;

namespace MyEmlViewer.Core.Tests;

public class AppStateStoreTests
{
    string _dir = null!;
    string StatePath => Path.Combine(_dir, "state.json");

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "emlviewer-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_dir, recursive: true);

    string FileIn(string folder, string name) => Path.Combine(_dir, folder, name);

    [Test]
    public void New_files_go_first_and_reopened_files_keep_their_position_and_remembers_last_folder()
    {
        var store = new AppStateStore(StatePath);
        store.RecordOpened(FileIn("a", "one.eml"), "One", "x@example.com");
        store.RecordOpened(FileIn("b", "two.eml"), "Two", null);
        store.RecordOpened(FileIn("a", "ONE.eml"), "One again", null); // same file, different case

        Assert.That(store.Recent.Select(r => r.Subject), Is.EqualTo(new[] { "Two", "One again" }));
        Assert.That(store.LastFolder, Is.EqualTo(Path.Combine(_dir, "a")));
    }

    [Test]
    public void Internal_files_do_not_change_the_last_folder()
    {
        var store = new AppStateStore(StatePath);
        store.RecordOpened(FileIn("a", "one.eml"), "One", null);
        store.RecordOpened(FileIn("internal", "dropped.eml"), "Dropped", null, updateLastFolder: false);

        Assert.That(store.LastFolder, Is.EqualTo(Path.Combine(_dir, "a")));
        Assert.That(store.Recent[0].Subject, Is.EqualTo("Dropped"));
    }

    [Test]
    public void History_is_capped()
    {
        var store = new AppStateStore(StatePath, maxRecent: 3);
        for (var i = 0; i < 5; i++)
            store.RecordOpened(FileIn("f", $"{i}.eml"), $"S{i}", null);

        Assert.That(store.Recent.Select(r => r.FileName), Is.EqualTo(new[] { "4.eml", "3.eml", "2.eml" }));
    }

    [Test]
    public void State_persists_across_instances()
    {
        var store = new AppStateStore(StatePath);
        store.RecordOpened(FileIn("a", "one.eml"), "One", null);
        store.PreferredView = BodyViewMode.Source;

        var reloaded = new AppStateStore(StatePath);
        Assert.That(reloaded.Recent.Single().Path, Is.EqualTo(FileIn("a", "one.eml")));
        Assert.That(reloaded.LastFolder, Is.EqualTo(Path.Combine(_dir, "a")));
        Assert.That(reloaded.PreferredView, Is.EqualTo(BodyViewMode.Source));
    }

    [Test]
    public void Remove_and_clear()
    {
        var store = new AppStateStore(StatePath);
        store.RecordOpened(FileIn("a", "one.eml"), null, null);
        store.RecordOpened(FileIn("a", "two.eml"), null, null);

        store.Remove(FileIn("a", "one.eml"));
        Assert.That(store.Recent.Select(r => r.FileName), Is.EqualTo(new[] { "two.eml" }));

        store.ClearRecent();
        Assert.That(new AppStateStore(StatePath).Recent, Is.Empty);
        Assert.That(store.LastFolder, Is.Not.Null, "clearing history keeps the last folder");
    }

    [Test]
    public void Corrupt_state_file_starts_empty()
    {
        File.WriteAllText(StatePath, "{ not json");
        var store = new AppStateStore(StatePath);
        Assert.That(store.Recent, Is.Empty);
        Assert.That(store.PreferredView, Is.EqualTo(BodyViewMode.Html));
    }
}
