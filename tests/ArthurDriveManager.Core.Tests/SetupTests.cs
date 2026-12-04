using ArthurDriveManager.Core;

namespace ArthurDriveManager.Core.Tests;

[TestClass]
public sealed class HostLocatorTests
{
    private const string Install = @"C:\Programs\ArthurDrive";
    private const string Home = @"C:\Users\me\AppData\Local\ArthurDrive";

    [TestMethod]
    public void The_bundled_service_wins_and_always_gets_the_home()
    {
        var command = HostLocator.Resolve(Install, Home, devHostDirectory: @"D:\src\host", fileExists: _ => true);

        Assert.AreEqual(@"C:\Programs\ArthurDrive\host\arthur-drive-host.exe", command.FileName);
        CollectionAssert.AreEqual(new[] { "--home", Home, "serve" }, command.Arguments.ToArray());
        Assert.AreEqual(@"C:\Programs\ArthurDrive\host", command.WorkingDirectory);
    }

    [TestMethod]
    public void Development_runs_the_source_with_its_venv()
    {
        var command = HostLocator.Resolve(Install, Home, @"D:\src\host", path => path.Contains(".venv"));

        Assert.AreEqual(@"D:\src\host\.venv\Scripts\python.exe", command.FileName);
        CollectionAssert.AreEqual(
            new[] { "-X", "utf8", "-m", "arthur_drive_host", "--home", Home, "serve" }, command.Arguments.ToArray());
        Assert.AreEqual(@"D:\src\host", command.WorkingDirectory);
    }

    [TestMethod]
    public void Missing_service_says_where_it_looked()
    {
        var error = Assert.ThrowsExactly<HostNotFoundException>(() => HostLocator.Resolve(Install, Home, null, _ => false));

        Assert.IsTrue(error.Message.Contains(@"host\arthur-drive-host.exe"), error.Message);
    }
}

[TestClass]
public sealed class AutostartTests
{
    private sealed class MemoryRunKey : IRunKey
    {
        public Dictionary<string, string> Values { get; } = new();
        public string? Get(string name) => Values.TryGetValue(name, out var value) ? value : null;
        public void Set(string name, string value) => Values[name] = value;
        public void Delete(string name) => Values.Remove(name);
    }

    private const string Exe = @"C:\Programs\ArthurDrive\ArthurDriveManager.exe";

    [TestMethod]
    public void Enable_writes_the_same_command_as_the_installer()
    {
        var key = new MemoryRunKey();
        var autostart = new Autostart(key, Exe);

        autostart.SetEnabled(true);

        // installer.iss 寫的值：「"{app}\ArthurDriveManager.exe" --background」
        Assert.AreEqual($"\"{Exe}\" --background", key.Values[Autostart.ValueName]);
        Assert.IsTrue(autostart.IsEnabled);
        autostart.SetEnabled(false);
        Assert.IsFalse(autostart.IsEnabled);
        Assert.AreEqual(0, key.Values.Count);
    }

    [TestMethod]
    public void Another_copy_is_not_this_one()
    {
        var key = new MemoryRunKey();
        key.Set(Autostart.ValueName, "\"D:\\dev\\ArthurDriveManager.exe\" --background");
        var autostart = new Autostart(key, Exe);

        Assert.IsFalse(autostart.IsEnabled);
        Assert.AreEqual(@"D:\dev\ArthurDriveManager.exe", autostart.OtherLocation);
    }

    [TestMethod]
    public void Paths_compare_without_case()
    {
        var key = new MemoryRunKey();
        key.Set(Autostart.ValueName, "\"c:\\programs\\arthurdrive\\arthurdrivemanager.EXE\" --background");

        Assert.IsTrue(new Autostart(key, Exe).IsEnabled);
    }

    [TestMethod]
    [DataRow("\"C:\\a b\\x.exe\" --background", "C:\\a b\\x.exe")]
    [DataRow("C:\\ab\\x.exe --background", "C:\\ab\\x.exe")]
    [DataRow("C:\\ab\\x.exe", "C:\\ab\\x.exe")]
    [DataRow("\"broken", null)]
    [DataRow("", null)]
    public void Executable_of_a_command(string command, string? expected)
    {
        Assert.AreEqual(expected, Autostart.ExecutableOf(command));
    }
}

[TestClass]
public sealed class RuntimeFileTests
{
    [TestMethod]
    public void Reads_what_the_service_writes()
    {
        var path = Path.Combine(Path.GetTempPath(), $"runtime-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """{"pid": 4321, "state": "running", "admin_port": 50999, "private_port": 57421, "public_port": 57422, "token": "abc", "started_at": "2026-12-04T01:00:00.000Z"}""");
        try
        {
            var file = RuntimeFile.TryRead(path);

            Assert.IsNotNull(file);
            Assert.AreEqual(4321, file.Pid);
            Assert.AreEqual(new AdminEndpoint(50999, "abc"), file.Endpoint);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void Missing_or_broken_files_are_null()
    {
        var path = Path.Combine(Path.GetTempPath(), $"runtime-{Guid.NewGuid():N}.json");
        Assert.IsNull(RuntimeFile.TryRead(path));
        File.WriteAllText(path, "{not json");
        try
        {
            Assert.IsNull(RuntimeFile.TryRead(path));
            File.WriteAllText(path, """{"pid": 1, "admin_port": 0, "token": ""}""");
            Assert.IsNull(RuntimeFile.TryRead(path), "A file without a usable port or token should not be trusted.");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void Home_paths()
    {
        var home = new HostHome(@"C:\Users\me\AppData\Local\ArthurDrive");
        Assert.AreEqual(@"C:\Users\me\AppData\Local\ArthurDrive\runtime.json", home.RuntimePath);
        Assert.AreEqual(@"C:\Users\me\AppData\Local\ArthurDrive\logs", home.LogsPath);
        Assert.IsTrue(HostHome.DefaultPath().EndsWith(@"\ArthurDrive", StringComparison.Ordinal));
    }
}
