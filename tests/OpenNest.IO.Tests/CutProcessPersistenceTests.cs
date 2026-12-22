using System.IO;
using System.IO.Compression;
using OpenNest.IO;

namespace OpenNest.IO.Tests;

/// <summary>A nest's chosen post process is saved with it, and a nest without one saves as before.</summary>
public class CutProcessPersistenceTests
{
    private static byte[] Write(Nest nest)
    {
        using var stream = new MemoryStream();
        new NestWriter(nest).Write(stream);
        return stream.ToArray();
    }

    private static string Json(byte[] archive)
    {
        using var zip = new ZipArchive(new MemoryStream(archive), ZipArchiveMode.Read);
        using var reader = new StreamReader(zip.GetEntry("nest.json")!.Open());
        return reader.ReadToEnd();
    }

    [Fact]
    public void CutProcess_RoundTrips()
    {
        var bytes = Write(new Nest("N") { Thickness = 0.5, CutProcess = " 130/1.97 " });

        Assert.Equal("130/1.97", new NestReader(new MemoryStream(bytes)).Read().CutProcess);
    }

    [Fact]
    public void NoCutProcess_IsNotWrittenAndReadsBlank()
    {
        var bytes = Write(new Nest("N"));

        Assert.DoesNotContain("cutProcess", Json(bytes));
        Assert.Equal("", new NestReader(new MemoryStream(bytes)).Read().CutProcess);
    }
}
