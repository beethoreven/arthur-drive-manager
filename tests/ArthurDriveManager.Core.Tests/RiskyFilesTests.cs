using ArthurDriveManager.Core;

namespace ArthurDriveManager.Core.Tests;

[TestClass]
public sealed class RiskyFilesTests
{
    [TestMethod]
    [DataRow(@"C:\data\收件匣\setup.exe")]
    [DataRow("Invoice.PDF.lnk")]
    [DataRow("share.url")]
    [DataRow("x.library-ms")]
    [DataRow("run.Bat")]
    [DataRow("desktop.ini")]
    public void Files_that_run_or_are_read_by_explorer_are_risky(string name) =>
        Assert.IsTrue(RiskyFiles.IsRisky(name), name);

    [TestMethod]
    [DataRow("photo.jpg")]
    [DataRow("report.pdf")]
    [DataRow("notes")]
    [DataRow("exe")]
    [DataRow("archive.exe.zip")]
    public void Ordinary_files_are_not_risky(string name) =>
        Assert.IsFalse(RiskyFiles.IsRisky(name), name);
}
