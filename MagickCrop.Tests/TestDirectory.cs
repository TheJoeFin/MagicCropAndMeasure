using System.IO;

namespace MagickCrop.Tests;

internal sealed class TestDirectory : IDisposable
{
    public TestDirectory() => Root = Directory.CreateTempSubdirectory("MagickCrop-Test-").FullName;

    public string Root { get; }

    public string File(string name) => Path.Combine(Root, name);

    public void Dispose() => Directory.Delete(Root, recursive: true);
}
